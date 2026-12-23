using System.IO;
using System.Text;
using System.Text.Json;

namespace TunnelLab;

public sealed class RouteCandidate
{
    public string Group {get;set;}="";
    public string Name {get;set;}="";
    public string Address {get;set;}="";
    public RouteCandidate(){}
    public RouteCandidate(string group,string name,string address){Group=group;Name=name;Address=address;}
    public static RouteCandidate? From(Node? n)=>n==null?null:LauncherConfigCodec.Normalize(new RouteCandidate(n.Group,n.Name,n.Address));
    public Node ToNode()=>new(Group,Name,Address);
    public override string ToString()=>Name+" ("+Address+")";
}

public sealed class LauncherProfile
{
    public string? Game {get;set;}
    public string Mode {get;set;}="manual"; // off | manual | auto
    public string Region {get;set;}="ru";
    public RouteCandidate? Node {get;set;}
    public List<RouteCandidate> Pool {get;set;}=new();
    public List<string> ExcludedGroups {get;set;}=new();
    public DateTimeOffset? Started {get;set;}
    public string? Expected {get;set;}
    public string? CatalogRows {get;set;}

    public LauncherProfile Clone()=>new()
    {
        Game=Game,Mode=Mode,Region=Region,Node=Node==null?null:new RouteCandidate(Node.Group,Node.Name,Node.Address),
        Pool=new(Pool),ExcludedGroups=new List<string>(ExcludedGroups),Started=Started,Expected=Expected,CatalogRows=CatalogRows
    };
}

public sealed class LauncherConfig
{
    public int Version {get;set;}=1;
    public DateTimeOffset? MeasuredAt {get;set;}
    public string? RunLabel {get;set;}
    // Best-first list of nodes from the last full Tunnel Lab measurement.
    public List<RouteCandidate> Measured {get;set;}=new();
    public LauncherProfile Steam {get;set;}=new();
    public LauncherProfile Exbo {get;set;}=new();
    public LauncherProfile For(bool steam)=>steam?Steam:Exbo;
}

public static class LauncherPaths
{
    public static string BaseDir
    {
        get
        {
            string? appData=Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if(string.IsNullOrEmpty(appData))appData=Environment.GetEnvironmentVariable("APPDATA")??"";
            return Path.Combine(appData??"","TunnelLab");
        }
    }
    public static string ConfigPath=>Path.Combine(BaseDir,"route.json");
    public static string LogPath=>Path.Combine(BaseDir,"launch-log.jsonl");
    public static string InstallDir=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"Tunnel Lab");
    public static string HelperPath=>Path.Combine(InstallDir,"TunnelLabLauncher.exe");
    public const string TargetExe="start_protected_game.exe";
}

public static class LauncherConfigCodec
{
    static readonly string[] Modes={"off","manual","auto"};
    const int MaxBytes=4_000_000;

    public static string Serialize(LauncherConfig c)
    {
        using var ms=new MemoryStream();
        using(var w=new Utf8JsonWriter(ms,new JsonWriterOptions{Indented=true}))
        {
            w.WriteStartObject();
            w.WriteNumber("version",1);
            if(c.MeasuredAt.HasValue)w.WriteString("measuredAt",c.MeasuredAt.Value.ToString("O")); else w.WriteNull("measuredAt");
            if(c.RunLabel!=null)w.WriteString("runLabel",c.RunLabel); else w.WriteNull("runLabel");
            w.WriteStartArray("measured");
            foreach(var n in c.Measured??new())
            {
                var norm=Normalize(n);
                if(norm!=null)WriteCandidate(w,norm);
            }
            w.WriteEndArray();
            w.WritePropertyName("steam");WriteProfile(w,c.Steam??new());
            w.WritePropertyName("exbo");WriteProfile(w,c.Exbo??new());
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    static void WriteProfile(Utf8JsonWriter w,LauncherProfile p)
    {
        w.WriteStartObject();
        if(!string.IsNullOrEmpty(p.Game))w.WriteString("game",p.Game); else w.WriteNull("game");
        w.WriteString("mode",Modes.Contains(p.Mode)?p.Mode:"off");
        w.WriteString("region",RouteArgs.ValidRegion(p.Region)?p.Region:"ru");
        var node=Normalize(p.Node);
        if(node!=null){w.WritePropertyName("node");WriteCandidate(w,node);} else w.WriteNull("node");
        w.WriteStartArray("pool");
        foreach(var n in p.Pool)WriteCandidate(w,n);
        w.WriteEndArray();
        w.WriteStartArray("excludedGroups");
        foreach(var g in (p.ExcludedGroups??new()).Where(Catalog.Label).Distinct(StringComparer.OrdinalIgnoreCase))w.WriteStringValue(g);
        w.WriteEndArray();
        if(p.Started.HasValue)w.WriteString("started",p.Started.Value.ToString("O")); else w.WriteNull("started");
        if(p.Expected!=null)w.WriteString("expected",p.Expected); else w.WriteNull("expected");
        if(p.CatalogRows!=null)w.WriteString("catalogRows",p.CatalogRows); else w.WriteNull("catalogRows");
        w.WriteEndObject();
    }

    static void WriteCandidate(Utf8JsonWriter w,RouteCandidate n)
    {
        w.WriteStartObject();
        w.WriteString("group",n.Group);
        w.WriteString("name",n.Name);
        w.WriteString("address",n.Address);
        w.WriteEndObject();
    }

    public static RouteCandidate? Normalize(RouteCandidate? c)
    {
        if(c==null)return null;
        if(!Catalog.Label(c.Group??"") || !Catalog.Label(c.Name??""))return null;
        if(!RouteArgs.ValidAddress(c.Address,out var canonical))return null;
        return new RouteCandidate(c.Group!,c.Name!,canonical);
    }

    public static LauncherConfig? TryParse(string? json)
    {
        if(string.IsNullOrWhiteSpace(json) || json.Length>MaxBytes)return null;
        try
        {
            using var doc=JsonDocument.Parse(json);
            var root=doc.RootElement;
            if(root.ValueKind!=JsonValueKind.Object)return null;
            if(!root.TryGetProperty("version",out var ver) || ver.ValueKind!=JsonValueKind.Number || ver.GetInt32()!=1)return null;
            var c=new LauncherConfig{Version=1};
            if(root.TryGetProperty("measuredAt",out var ma) && ma.ValueKind==JsonValueKind.String &&
               DateTimeOffset.TryParse(ma.GetString(),null,System.Globalization.DateTimeStyles.RoundtripKind,out var when))c.MeasuredAt=when;
            if(root.TryGetProperty("runLabel",out var rl) && rl.ValueKind==JsonValueKind.String)c.RunLabel=rl.GetString();
            if(root.TryGetProperty("measured",out var ca) && ca.ValueKind==JsonValueKind.Array)
            {
                int i=0;
                foreach(var el in ca.EnumerateArray())
                {
                    if(++i>150)break;
                    var n=ParseCandidate(el);
                    if(n!=null)c.Measured.Add(n);
                }
            }
            if(root.TryGetProperty("steam",out var sm))c.Steam=ParseProfile(sm);
            if(root.TryGetProperty("exbo",out var ex))c.Exbo=ParseProfile(ex);
            return c;
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    static LauncherProfile ParseProfile(JsonElement el)
    {
        var p=new LauncherProfile{Mode="off"};
        if(el.ValueKind!=JsonValueKind.Object)return p;
        if(el.TryGetProperty("game",out var g) && g.ValueKind==JsonValueKind.String)p.Game=g.GetString();
        if(el.TryGetProperty("mode",out var m) && m.ValueKind==JsonValueKind.String && Modes.Contains(m.GetString()))p.Mode=m.GetString()!;
        if(el.TryGetProperty("region",out var rg) && rg.ValueKind==JsonValueKind.String && RouteArgs.ValidRegion(rg.GetString()))p.Region=rg.GetString()!;
        if(el.TryGetProperty("node",out var nd) && nd.ValueKind==JsonValueKind.Object)p.Node=ParseCandidate(nd);
        if(el.TryGetProperty("pool",out var pool) && pool.ValueKind==JsonValueKind.Array)
        {
            foreach(var item in pool.EnumerateArray().Take(RoutePlanner.AutoCandidateLimit))
                if(item.ValueKind==JsonValueKind.Object && ParseCandidate(item) is {} n && !p.Pool.Any(x=>x.Address==n.Address))p.Pool.Add(n);
            if(pool.GetArrayLength()>0 && p.Pool.Count==0 && p.Mode=="auto")p.Mode="off";
        }
        if(el.TryGetProperty("excludedGroups",out var eg) && eg.ValueKind==JsonValueKind.Array)
        {
            int i=0;
            foreach(var x in eg.EnumerateArray())
            {
                if(++i>100)break;
                if(x.ValueKind==JsonValueKind.String && Catalog.Label(x.GetString()??""))p.ExcludedGroups.Add(x.GetString()!);
            }
        }
        if(el.TryGetProperty("started",out var st) && st.ValueKind==JsonValueKind.String &&
           DateTimeOffset.TryParse(st.GetString(),null,System.Globalization.DateTimeStyles.RoundtripKind,out var started))p.Started=started;
        if(el.TryGetProperty("expected",out var exp) && exp.ValueKind==JsonValueKind.String)p.Expected=exp.GetString();
        if(el.TryGetProperty("catalogRows",out var cr) && cr.ValueKind==JsonValueKind.String && (cr.GetString()?.Length??0)<=2_000_000)p.CatalogRows=cr.GetString();
        return p;
    }

    static RouteCandidate? ParseCandidate(JsonElement el)
    {
        if(el.ValueKind!=JsonValueKind.Object)return null;
        if(!el.TryGetProperty("group",out var g) || g.ValueKind!=JsonValueKind.String)return null;
        if(!el.TryGetProperty("name",out var n) || n.ValueKind!=JsonValueKind.String)return null;
        if(!el.TryGetProperty("address",out var a) || a.ValueKind!=JsonValueKind.String)return null;
        return Normalize(new RouteCandidate(g.GetString()??"",n.GetString()??"",a.GetString()??""));
    }

    public static LauncherConfig Load(string path)
    {
        if(!File.Exists(path))return new();
        if(new FileInfo(path).Length>MaxBytes)throw new InvalidDataException("Слишком большой файл маршрута.");
        var c=TryParse(File.ReadAllText(path,Encoding.UTF8));
        return c??throw new InvalidDataException("Файл маршрута повреждён. Проверьте route.json.");
    }

    public static LauncherConfig? TryLoad(string path)
    {
        try
        {
            if(!File.Exists(path))return null;
            if(new FileInfo(path).Length>MaxBytes)return null;
            return TryParse(File.ReadAllText(path,Encoding.UTF8));
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException){return null;}
    }

    public static void Save(string path,LauncherConfig cfg)
    {
        string? dir=Path.GetDirectoryName(path);
        if(!string.IsNullOrEmpty(dir))Directory.CreateDirectory(dir);
        string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            File.WriteAllText(tmp,Serialize(cfg),new UTF8Encoding(false));
            File.Move(tmp,path,true);
        }
        finally
        {
            if(File.Exists(tmp))try{File.Delete(tmp);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }
}
