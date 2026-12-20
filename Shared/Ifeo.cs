using System.IO;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace TunnelLab;

public enum IfeoState { NotInstalled, Ours, Foreign }

public record IfeoInfo(IfeoState State,string? Debugger,string? Detail,bool HasFilter);

public static class Ifeo
{
    public const string TargetExe="start_protected_game.exe";
    public const string SubKey=@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options\"+TargetExe;

    public static string HelperDir=>Path.GetDirectoryName(LauncherPaths.HelperPath)!;
    public static string DebuggerValue=>"\""+LauncherPaths.HelperPath+"\"";

    public static IfeoInfo Read(string subKey=SubKey)
    {
        try
        {
            using var baseKey=RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,RegistryView.Registry64);
            using var key=baseKey.OpenSubKey(subKey,false);
            if(key==null)return new(IfeoState.NotInstalled,null,null,false);
            object? filter=key.GetValue("UseFilter");
            bool hasFilter=false;
            if(filter!=null)
            {
                try{hasFilter=Convert.ToInt32(filter)!=0;}
                catch(Exception ex) when(ex is FormatException or InvalidCastException or OverflowException){hasFilter=true;}
            }
            string? debugger=key.GetValue("Debugger") as string;
            if(hasFilter)return new(IfeoState.Foreign,debugger,"В ключе IFEO задан UseFilter.",true);
            if(string.IsNullOrEmpty(debugger))return new(IfeoState.NotInstalled,null,null,false);
            if(string.Equals(debugger.Trim(),DebuggerValue,StringComparison.OrdinalIgnoreCase))
                return new(IfeoState.Ours,debugger,null,false);
            return new(IfeoState.Foreign,debugger,DescribeForeign(debugger),false);
        }
        catch(Exception e) when(e is UnauthorizedAccessException or System.Security.SecurityException or IOException or InvalidCastException or FormatException)
        {
            return new(IfeoState.Foreign,null,"Не удалось прочитать реестр: "+e.Message,false);
        }
    }

    static string DescribeForeign(string debugger)
    {
        string lower=debugger.ToLowerInvariant();
        if(lower.Contains("stalzone tunnel switcher")||lower.Contains("stalone")||
           (lower.Contains("service.exe")&&lower.Contains("stal")))
            return "Найден Debugger сторонней программы (Stalzone Tunnel Switcher).";
        return "В ключе IFEO уже прописан другой Debugger.";
    }
}

public sealed class LaunchRecord
{
    public DateTimeOffset At {get;set;}
    public string Target {get;set;}="";
    public string Platform {get;set;}="";
    public string Mode {get;set;}="off";
    public string? NodeName {get;set;}
    public string? NodeGroup {get;set;}
    public string? Address {get;set;}
    public string? Region {get;set;}
    public string Source {get;set;}="none"; // manual | auto | none
    public string? Note {get;set;}
    public int Pid {get;set;}
    public double? Median {get;set;}
    public double? P90 {get;set;}
    public int Good {get;set;}
    public int Probes {get;set;}
}

public static class LaunchLog
{
    const int MaxBytes=256*1024;
    const int KeepLines=120;

    public static void Append(LaunchRecord r,string? path=null)
    {
        try
        {
            path??=LauncherPaths.LogPath;
            string? dir=Path.GetDirectoryName(path);
            if(!string.IsNullOrEmpty(dir))Directory.CreateDirectory(dir);
            using var ms=new MemoryStream();
            using(var w=new Utf8JsonWriter(ms))
            {
                w.WriteStartObject();
                w.WriteString("at",r.At.ToString("O"));
                w.WriteString("target",r.Target);
                w.WriteString("platform",r.Platform);
                w.WriteString("mode",r.Mode);
                if(r.NodeName!=null)w.WriteString("nodeName",r.NodeName); else w.WriteNull("nodeName");
                if(r.NodeGroup!=null)w.WriteString("nodeGroup",r.NodeGroup); else w.WriteNull("nodeGroup");
                if(r.Address!=null)w.WriteString("address",r.Address); else w.WriteNull("address");
                if(r.Region!=null)w.WriteString("region",r.Region); else w.WriteNull("region");
                w.WriteString("source",r.Source);
                if(r.Note!=null)w.WriteString("note",r.Note); else w.WriteNull("note");
                w.WriteNumber("pid",r.Pid);
                if(r.Median.HasValue)w.WriteNumber("median",r.Median.Value); else w.WriteNull("median");
                if(r.P90.HasValue)w.WriteNumber("p90",r.P90.Value); else w.WriteNull("p90");
                w.WriteNumber("good",r.Good);
                w.WriteNumber("probes",r.Probes);
                w.WriteEndObject();
            }
            ms.WriteByte((byte)'\n');
            using var fs=new FileStream(path,FileMode.Append,FileAccess.Write,FileShare.ReadWrite);
            var bytes=ms.ToArray();
            fs.Write(bytes,0,bytes.Length);
            fs.Flush();
            if(fs.Length>MaxBytes)Trim(path);
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException){}
    }

    static void Trim(string path)
    {
        try
        {
            var lines=File.ReadAllLines(path,Encoding.UTF8);
            if(lines.Length<=KeepLines)return;
            File.WriteAllLines(path,lines[^KeepLines..],new UTF8Encoding(false));
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException){}
    }

    public static LaunchRecord? Last(string? platform=null,string? path=null)
    {
        try
        {
            path??=LauncherPaths.LogPath;
            if(!File.Exists(path))return null;
            string[] lines=File.ReadAllLines(path,Encoding.UTF8);
            for(int i=lines.Length-1;i>=0;i--)
            {
                if(lines[i].Length==0)continue;
                var rec=TryParse(lines[i]);
                if(rec!=null && (platform==null || string.Equals(rec.Platform,platform,StringComparison.OrdinalIgnoreCase)))
                    return rec;
            }
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException){}
        return null;
    }

    static LaunchRecord? TryParse(string line)
    {
        try
        {
            using var doc=JsonDocument.Parse(line);
            var el=doc.RootElement;
            if(el.ValueKind!=JsonValueKind.Object)return null;
            string? S(string name)=>el.TryGetProperty(name,out var v)&&v.ValueKind==JsonValueKind.String?v.GetString():null;
            double? D(string name)=>el.TryGetProperty(name,out var v)&&v.ValueKind==JsonValueKind.Number?v.GetDouble():null;
            int I(string name)=>el.TryGetProperty(name,out var v)&&v.ValueKind==JsonValueKind.Number?v.GetInt32():0;
            var rec=new LaunchRecord
            {
                At=DateTimeOffset.TryParse(S("at"),null,System.Globalization.DateTimeStyles.RoundtripKind,out var at)?at:DateTimeOffset.MinValue,
                Target=S("target")??"",Platform=S("platform")??"",Mode=S("mode")??"off",
                NodeName=S("nodeName"),NodeGroup=S("nodeGroup"),Address=S("address"),Region=S("region"),
                Source=S("source")??"none",Note=S("note"),Pid=I("pid"),
                Median=D("median"),P90=D("p90"),Good=I("good"),Probes=I("probes")
            };
            return rec;
        }
        catch(JsonException){return null;}
    }
}
