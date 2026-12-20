using System.Globalization;
using System.IO;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TunnelLab;

// Verification of the actual game connection from the game's own client logs.
// Independent from the launch helper: compares logs against the selected route.
public static class GameLogCheck
{
    public sealed record Result(DateTimeOffset ConnectedAt,string Endpoint,string? NodeName,string? ManualOverride,string? LauncherOverride,string Summary);

    public static string ExpectedEndpoint(LauncherProfile profile)
    {
        if(!string.IsNullOrEmpty(profile.Expected) && RouteArgs.ValidAddress(profile.Expected,out var canonical))return canonical;
        var node=LauncherConfigCodec.Normalize(profile.Node);
        return node?.Address??"";
    }

    public static string? ResolveNodeName(string endpoint,string? catalogRows)
    {
        if(catalogRows!=null && catalogRows.Length<=2_000_000)
        {
            try
            {
                using var doc=JsonDocument.Parse(catalogRows);
                if(doc.RootElement.ValueKind==JsonValueKind.Array)
                {
                    foreach(var el in doc.RootElement.EnumerateArray())
                    {
                        if(el.ValueKind!=JsonValueKind.Object)continue;
                        if(el.TryGetProperty("Address",out var a) && a.ValueKind==JsonValueKind.String && a.GetString()==endpoint &&
                           el.TryGetProperty("Name",out var n) && n.ValueKind==JsonValueKind.String)
                            return n.GetString();
                        if(el.TryGetProperty("address",out var a2) && a2.ValueKind==JsonValueKind.String && a2.GetString()==endpoint &&
                           el.TryGetProperty("name",out var n2) && n2.ValueKind==JsonValueKind.String)
                            return n2.GetString();
                    }
                }
            }
            catch(JsonException){}
        }
        return null;
    }

    static string Launcher(string root,DateTime? first)
    {
        if(first==null)return "нет данных";
        try
        {
            string path=Path.Combine(root,"sclauncher.log");
            if(!File.Exists(path))return "нет данных";
            using var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
            if(f.Length>2_000_000)f.Seek(-2_000_000,SeekOrigin.End);
            using var reader=new StreamReader(f);
            string? found=null;
            while(reader.ReadLine() is string line)
            {
                var match=Regex.Match(line,@"^\[([^\]]+)\] INFO: Launching native game via Easy Anti-Cheat bootstrapper:");
                if(!match.Success || !DateTimeOffset.TryParse(match.Groups[1].Value,CultureInfo.InvariantCulture,DateTimeStyles.None,out var when))continue;
                double seconds=(first.Value-when.LocalDateTime).TotalSeconds;
                if(seconds<-1 || seconds>15)continue;
                if(found!=null)return "несколько запусков";
                var args=Regex.Matches(line,@"(?:^|[\s\x22])-Droxy_address_override\.ru=(\d+(?:\.\d+){3}:\d+)(?=[\s\x22]|$)");
                found=args.Count switch{0=>"ключ не виден",1=>args[0].Groups[1].Value,_=>"несколько ключей"};
            }
            return found??"нет данных";
        }
        catch(IOException){return "нет данных";}
        catch(UnauthorizedAccessException){return "нет доступа";}
    }

    public static Result? Latest(string gameFolder,DateTimeOffset since,string? expected=null,string? catalogRows=null)
    {
        if(!Directory.Exists(gameFolder))throw new IOException("Укажи папку игры в профиле.");
        string dir=Path.Combine(gameFolder,"logs");
        if(!Directory.Exists(dir))throw new IOException("В папке игры ещё нет журналов.");
        var file=new DirectoryInfo(dir).EnumerateFiles("client-*.log")
            .Where(x=>x.LastWriteTimeUtc>=since.UtcDateTime)
            .OrderByDescending(x=>x.LastWriteTimeUtc).FirstOrDefault();
        if(file==null)return null;
        using var fs=new FileStream(file.FullName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
        if(fs.Length>8_000_000)fs.Seek(-8_000_000,SeekOrigin.End);
        using var sr=new StreamReader(fs);
        DateTime? first=null,connectedAt=null;
        string? endpoint=null,manual=null;
        while(sr.ReadLine() is string line)
        {
            if(line.Length<22 || line[0]!='[' || !DateTime.TryParseExact(line.Substring(1,19),"yyyy-MM-dd HH:mm:ss",CultureInfo.InvariantCulture,DateTimeStyles.AssumeLocal,out var t))continue;
            first??=t;
            if(t<since.LocalDateTime)continue;
            if(line.Contains("Connecting to backend "))
            {
                endpoint=Regex.Match(line,@"Connecting to backend ([\d.]+:\d+)").Groups[1].Value;
                connectedAt=null;
            }
            if(line.Contains("Selected ") && line.Contains("tunnel entrypoint"))
            {
                manual=Regex.Match(line,@"Selected override tunnel entrypoint: ([\d.]+:\d+)").Groups[1].Value;
                endpoint=null;connectedAt=null;
            }
            if(endpoint!=null && line.Contains("[protos-io "+endpoint+"/") && line.Contains(" established"))connectedAt=t;
        }
        if(string.IsNullOrEmpty(endpoint) || connectedAt==null)return null;
        string? node=ResolveNodeName(endpoint,catalogRows);
        string actual=node==null?endpoint:node+" ("+endpoint+")";
        string? launcherText=Launcher(gameFolder,first);
        string stages="\nЛаунчер и журнал игры — "+(string.IsNullOrEmpty(launcherText)?"нет данных":launcherText)+
            " · Переопределение клиента — "+(string.IsNullOrEmpty(manual)?"нет записи":manual);
        string summary;
        string overrideNote="";
        if(!string.IsNullOrEmpty(manual) && manual==endpoint)
            overrideNote=" В окне игры этот маршрут отображается как «Override» — это и есть выбранный узел"+(node!=null?" "+node:"")+".";
        if(string.IsNullOrEmpty(expected))
            summary=$"Последнее подключение {connectedAt:dd.MM HH:mm:ss} · {actual}.{overrideNote}{stages}";
        else if(endpoint==expected)
            summary=$"Подключение к {actual} в {connectedAt:dd.MM HH:mm:ss} подтверждено журналом игры.{overrideNote}{stages}";
        else
            summary=$"Маршрут отличается. В {connectedAt:HH:mm:ss} игра подключилась к {actual}. Ожидался {expected}."+stages;
        return new Result(new DateTimeOffset(connectedAt.Value),endpoint,node,manual,launcherText,summary);
    }

    public static string Verify(LauncherProfile profile,DateTimeOffset? since=null)
    {
        if(string.IsNullOrWhiteSpace(profile.Game))return "Укажи папку игры в профиле, чтобы проверить подключение по журналу.";
        var from=since??profile.Started??DateTimeOffset.Now.AddMinutes(-30);
        string expected=ExpectedEndpoint(profile);
        var result=Latest(profile.Game!,from,expected,profile.CatalogRows);
        if(result==null)return "Свежее подключение в журнале игры пока не найдено. Проверь после входа в игру.";
        return result.Summary;
    }
}
