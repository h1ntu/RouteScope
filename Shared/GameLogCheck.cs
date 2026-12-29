using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TunnelLab;

// The game log records the selected tunnel and may also record the connection.
// Only a launch record matching that session supplies an expected address.
public static class GameLogCheck
{
    public sealed record Verification(LaunchRecord? Launch,string Summary,bool Warning);
    readonly record struct EndpointObservation(string Address,DateTime At);

    static string? ReadLoggedAddress(string message,string marker)
    {
        int start=message.IndexOf(marker,StringComparison.Ordinal);
        if(start<0)return null;
        var token=message.AsSpan(start+marker.Length);
        int end=token.IndexOfAny(' ','\t');
        if(end>=0)token=token[..end];
        return RouteArgs.ValidAddress(token.ToString(),out var address)?address:null;
    }

    static bool MatchesProfile(LaunchRecord launch,string gameFolder,string platform,DateTimeOffset since)
    {
        if(launch.At<since || !string.Equals(launch.Platform,platform,StringComparison.OrdinalIgnoreCase) ||
           !Path.IsPathFullyQualified(launch.Target))return false;
        try
        {
            string expectedTarget=Path.GetFullPath(Path.Combine(gameFolder,LauncherPaths.TargetExe));
            return string.Equals(Path.GetFullPath(launch.Target),expectedTarget,StringComparison.OrdinalIgnoreCase);
        }
        catch(ArgumentException){return false;}
        catch(NotSupportedException){return false;}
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

    static Verification? Latest(string gameFolder,DateTimeOffset since,LaunchRecord? launch,string? catalogRows)
    {
        if(!Directory.Exists(gameFolder))throw new IOException("Укажи папку игры в профиле.");
        string dir=Path.Combine(gameFolder,"logs");
        if(!Directory.Exists(dir))throw new IOException("В папке игры ещё нет журналов.");
        var file=new DirectoryInfo(dir).EnumerateFiles("client-*.log")
            .Where(x=>x.LastWriteTimeUtc>=since.UtcDateTime)
            .OrderByDescending(x=>x.LastWriteTimeUtc).FirstOrDefault();
        if(file==null)return null;
        using var fs=new FileStream(file.FullName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
        bool hasSessionStart=fs.Length<=8_000_000;
        if(!hasSessionStart)fs.Seek(-8_000_000,SeekOrigin.End);
        using var sr=new StreamReader(fs);
        DateTime? first=null;
        EndpointObservation? selected=null,connected=null;
        string? attempt=null;
        string? transport=null;
        while(sr.ReadLine() is string line)
        {
            if(line.Length<22 || line[0]!='[' || !DateTime.TryParseExact(line.Substring(1,19),"yyyy-MM-dd HH:mm:ss",CultureInfo.InvariantCulture,DateTimeStyles.AssumeLocal,out var t))continue;
            first??=t;
            if(t<since.LocalDateTime)continue;
            string message=line[22..];
            if(message.StartsWith("[connect/INFO] Selected ",StringComparison.Ordinal) &&
               message.Contains("tunnel entrypoint",StringComparison.Ordinal))
            {
                var overrideAddress=ReadLoggedAddress(message,"Selected override tunnel entrypoint: ");
                selected=overrideAddress is null?null:new EndpointObservation(overrideAddress,t);
                attempt=null;
                connected=null;
                transport=null;
            }
            if(ReadLoggedAddress(message,"Connecting to backend ") is string destination)
            {
                attempt=destination;
                connected=null;
                transport=null;
            }
            string? connecting=attempt??selected?.Address;
            if(connecting==null)continue;
            bool protos=message.StartsWith("[protos-io "+connecting+"/INFO] Protos connection ",StringComparison.Ordinal);
            bool tcp=message.StartsWith("[tcp-io "+connecting+"/INFO] TCP connection ",StringComparison.Ordinal);
            if((protos || tcp) && message.Contains(" established",StringComparison.Ordinal))
            {
                connected=new EndpointObservation(connecting,t);
                transport=tcp?"TCP":"UDP (Protos)";
            }
            // Only a transport declaration from the connection logger for this attempt.
            // Exclude HTTP CONNECT, EOS, chat and mentions of fallback options.
            if(message.StartsWith("[connect/INFO] ",StringComparison.Ordinal))
            {
                var m=Regex.Match(message,@"^\[connect/INFO\] (?:Transport[:=] ?|Using )(roxy_tunnel_tcp|roxy_tunnel_udp|roxy_tunnel_protos)(?: for (\S+))?\s*$",RegexOptions.IgnoreCase);
                if(m.Success && (!m.Groups[2].Success || m.Groups[2].Value==connecting))
                    transport=m.Groups[1].Value.Equals("roxy_tunnel_tcp",StringComparison.OrdinalIgnoreCase)?"TCP":"UDP";
            }
        }

        // Recent versions can log Override without emitting the transport lines.
        // Show that selection unless a later attempt points to another address.
        var observation=connected??(attempt==null || attempt==selected?.Address?selected:null);
        if(observation is not EndpointObservation observed)return null;
        string endpoint=observed.Address;
        // Client timestamps have one-second precision. Limit correlation to the
        // start of this client log, including a bounded delay for bootstrap.
        if(launch!=null &&
           (!hasSessionStart || first==null || (new DateTimeOffset(first.Value)-launch.At).TotalSeconds is < -1 or > 120))
            launch=null;
        string? expected=null;
        if(launch is {Mode:"manual" or "auto",Source:not ("off" or "none")} &&
           RouteArgs.ValidAddress(launch.Address,out string address))expected=address;
        string? node=ResolveNodeName(endpoint,catalogRows);
        if(node==null && endpoint==expected && launch?.NodeName is string loggedName && Catalog.Label(loggedName))
            node=loggedName;
        string actual=node==null?endpoint:node+" ("+endpoint+")";
        bool mismatch=expected!=null && endpoint!=expected;
        string protocol=" · Транспорт: "+(transport??"не указан в журнале");
        bool tcpWarning=transport=="TCP";
        if(tcpWarning)protocol+=". Замеры RouteScope выполнены по UDP.";
        if(connected==null)
        {
            string comparison=expected==null?"":
                mismatch?$" Клиент выбрал другой адрес. RouteScope передал {expected}.":" Адрес совпадает с переданным RouteScope.";
            string selection=$"Клиент выбрал туннель {actual} · {observed.At:dd.MM HH:mm:ss} · Override."+
                comparison+" В журнале нет подтверждения соединения.";
            return new Verification(launch,selection+protocol,mismatch || tcpWarning);
        }

        string? launcherText=Launcher(gameFolder,first);
        string? manual=selected?.Address;
        string stages="\nЛаунчер и журнал игры — "+(string.IsNullOrEmpty(launcherText)?"нет данных":launcherText)+
            " · Переопределение клиента — "+(string.IsNullOrEmpty(manual)?"нет записи":manual);
        string summary;
        string overrideNote="";
        if(!string.IsNullOrEmpty(manual) && manual==endpoint)
            overrideNote=" В окне игры этот маршрут отображается как «Override» — это и есть выбранный узел"+(node!=null?" "+node:"")+".";
        if(string.IsNullOrEmpty(expected))
            summary=$"Последнее подключение {observed.At:dd.MM HH:mm:ss} · {actual}.{overrideNote}{stages}";
        else if(endpoint==expected)
            summary=$"Подключение к {actual} в {observed.At:dd.MM HH:mm:ss} подтверждено журналом игры.{overrideNote}{stages}";
        else
            summary=$"Маршрут отличается. В {observed.At:HH:mm:ss} игра подключилась к {actual}. Ожидался {expected}."+stages;
        return new Verification(launch,summary+protocol,mismatch || tcpWarning);
    }

    public static Verification Verify(LauncherProfile profile,string platform,LaunchRecord? latestLaunch,string? catalogRows=null)
    {
        if(string.IsNullOrWhiteSpace(profile.Game))
            return new(null,"Укажи папку игры в профиле, чтобы проверить подключение по журналу.",true);
        var from=profile.Started??DateTimeOffset.Now.AddHours(-1);
        var launch=latestLaunch!=null && MatchesProfile(latestLaunch,profile.Game,platform,from)?latestLaunch:null;
        return Latest(profile.Game,from,launch,catalogRows??profile.CatalogRows) ??
            new Verification(null,"Свежее подключение в журнале игры пока не найдено. Проверь после входа в игру.",true);
    }
}
