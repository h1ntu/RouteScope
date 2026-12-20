using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TunnelLab;

// Shared types and helpers used by both the WPF application and the launch component.
// No UI, no registry mutation and no dependency on the third-party switcher.

public record Node(string Group,string Name,string Address);

public static class Catalog
{
    public const string Login="EXBO-Community";
    public static readonly string[] RuHosts={"backend.stalzone.net","backend.stalzone.com","backend.stalcraftx.ru"};

    public static bool Label(string s)=>Regex.IsMatch(s,@"\A[A-Za-z0-9][A-Za-z0-9_.-]{0,62}\z");

    public static bool IsPublicIPv4(System.Net.IPAddress address)
    {
        var a=address.GetAddressBytes();
        return !(a[0] is 0 or 10 or 127 or >=224 || (a[0]==169 && a[1]==254) ||
            (a[0]==172 && a[1] is >=16 and <=31) || (a[0]==192 && a[1]==168) ||
            (a[0]==100 && a[1] is >=64 and <=127));
    }

    public static Node[] Parse(byte[] bytes)
    {
        using var doc=JsonDocument.Parse(bytes);
        var root=doc.RootElement;
        if(root.GetProperty("mode").GetString()!="roxy") throw new InvalidDataException("Неизвестный тип туннеля.");
        // Sample.Total and QuickProbe.FromMeasurement use a fixed client RTT
        // weight of 1, ignoring the catalog's clientToTunnelRttWeight.
        var result=new List<Node>();
        var seen=new HashSet<System.Net.IPEndPoint>();
        foreach(var pool in root.GetProperty("pools").EnumerateArray())
        {
            string group=pool.GetProperty("name").GetString()!;
            foreach(var t in pool.GetProperty("tunnels").EnumerateArray())
            {
                string name=t.GetProperty("name").GetString()!;
                string addr=t.GetProperty("address").GetString()!;
                if(!Label(name) || !Label(group) || !System.Net.IPEndPoint.TryParse(addr,out var ep) ||
                   ep.AddressFamily!=System.Net.Sockets.AddressFamily.InterNetwork || ep.Port is <1024 or >65534)
                    throw new InvalidDataException("Неизвестный формат адреса узла.");
                if(!IsPublicIPv4(ep.Address)) throw new InvalidDataException("Неверный адрес узла.");
                if(seen.Add(ep))result.Add(new Node(group,name,ep.ToString()));
            }
        }
        if(result.Count is 0 or >100) throw new InvalidDataException("Неверный размер каталога.");
        return result.ToArray();
    }

    public static async Task<(string Source,Node[] Nodes)> Get(CancellationToken ct=default)
    {
        using var http=new System.Net.Http.HttpClient(new System.Net.Http.HttpClientHandler{AllowAutoRedirect=false})
            {Timeout=TimeSpan.FromSeconds(5),MaxResponseContentBufferSize=1048576};
        http.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        var errors=new List<string>();
        foreach(var host in RuHosts)
        {
            try
            {
                var bytes=await http.GetByteArrayAsync("https://"+host+"/address_list?login="+Login,ct).ConfigureAwait(false);
                return(host,Parse(bytes));
            }
            catch(Exception e) when(!ct.IsCancellationRequested){errors.Add(host+" — "+e.Message);}
        }
        throw new IOException("Каталог недоступен. Проверьте подключение и повторите попытку.\n"+string.Join("\n",errors));
    }
}

public static class ProbeCodec
{
    public static bool Decode(ReadOnlySpan<byte> buf,ReadOnlySpan<byte> id,out int ms,out bool limit)
    {
        ms=0;limit=false;
        if(buf.Length!=21 || !buf[..16].SequenceEqual(id))return false;
        ms=System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(buf[16..20]);
        limit=buf[20]!=0;
        return true;
    }
}

// The game accepts a per-region override argument in its own launch options.
public static class RouteArgs
{
    public const string Prefix="-Droxy_address_override.";
    static readonly string[] Regions={"ru","eu","na","sea","nea"};

    public static bool ValidRegion(string? region)=>region!=null && Regions.Contains(region);

    public static bool ValidAddress(string? address,out string canonical)
    {
        canonical="";
        if(string.IsNullOrEmpty(address) || !System.Net.IPEndPoint.TryParse(address,out var ep))return false;
        if(ep.AddressFamily!=System.Net.Sockets.AddressFamily.InterNetwork || ep.Port is <1024 or >=65535)return false;
        canonical=ep.ToString();
        return string.Equals(canonical,address,StringComparison.Ordinal) && Catalog.IsPublicIPv4(ep.Address);
    }

    public static string[] Apply(string[] original,string region,string address)
    {
        if(!ValidRegion(region))throw new ArgumentException("Неизвестный параметр туннеля.",nameof(region));
        if(!ValidAddress(address,out var canonical))throw new ArgumentException("Некорректный адрес туннеля.",nameof(address));
        string key=Prefix+region;
        var result=new List<string>(original.Length+1);
        foreach(var arg in original)
        {
            int eq=arg.IndexOf('=');
            if(eq>0 && string.Equals(arg[..eq],key,StringComparison.Ordinal))continue;
            result.Add(arg);
        }
        result.Add(key+"="+canonical);
        return result.ToArray();
    }
}

public static class CommandLineJoin
{
    public static string Join(IEnumerable<string> args)=>string.Join(" ",args.Select(Quote));

    public static string Quote(string arg)
    {
        if(arg.Length>0 && arg.IndexOfAny(new[]{' ','\t','"'})<0)return arg;
        var sb=new StringBuilder();
        sb.Append('"');
        int backslashes=0;
        foreach(char c in arg)
        {
            if(c=='\\'){backslashes++;continue;}
            if(c=='"')
            {
                sb.Append('\\',backslashes*2+1);
                backslashes=0;
                sb.Append('"');
                continue;
            }
            if(backslashes>0){sb.Append('\\',backslashes);backslashes=0;}
            sb.Append(c);
        }
        sb.Append('\\',backslashes*2);
        sb.Append('"');
        return sb.ToString();
    }
}
