// Roxy public status protocol, compatible with SilentBless/stalzone-tunnel-switcher v1.1.0 (MIT).
using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;

namespace TunnelLab;
public record Sample(DateTimeOffset At, double? Client, int? Server, bool Limit, string Error)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public double? Total => Client + Server;
}
public record Route(Node Node, List<Sample> Data);
public record Run(DateTimeOffset Start, string Source, int Rounds, string Label, Route[] Routes)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public int Done => Routes.Min(r=>r.Data.Count);
    public Run First60()=>this with {Routes=Routes.Select(r=>new Route(r.Node,r.Data.Take(60).ToList())).ToArray()};
    public bool Widespread(int i)=>Routes.Length>=4 && 2*Routes.Count(r=>r.Data[i].Total==null)>=Routes.Length;
    public bool Interrupted()=>Done>=3 && Enumerable.Range(Done-3,3).All(i=>Widespread(i)||Routes.All(r=>r.Data[i].Total==null));
    public void Save(string path)
    {
        File.WriteAllBytes(path+".tmp",JsonSerializer.SerializeToUtf8Bytes(this));
        File.Move(path+".tmp",path,true);
    }
    public static Run Load(string path)
    {
        if(new FileInfo(path).Length>40_000_000) throw new InvalidDataException("Слишком большой файл.");
        var r=JsonSerializer.Deserialize<Run>(File.ReadAllBytes(path)) ?? throw new InvalidDataException();
        if (r.Rounds is <1 or >500 || r.Routes.Length is <1 or >100 || r.Done<1 ||
            r.Routes.Any(x=>x.Data.Count!=r.Done || x.Data.Count>r.Rounds ||
            !Catalog.Label(x.Node.Name) || !Catalog.Label(x.Node.Group) ||
            x.Data.Any(s=>s.Client<0 || s.Server<0 || s.Client.HasValue!=s.Server.HasValue)))
            throw new InvalidDataException("Некорректная серия измерений.");
        return r;
    }
}

public static class Engine
{
    public static bool Decode(ReadOnlySpan<byte> buf,ReadOnlySpan<byte> id,out int ms,out bool limit)
        =>ProbeCodec.Decode(buf,id,out ms,out limit);

    internal static async Task<Sample> Probe(Node node,CancellationToken cancel)
    {
        var ep=IPEndPoint.Parse(node.Address);
        ep.Port++;
        var id=RandomNumberGenerator.GetBytes(16);
        id[6]=(byte)((id[6]&15)|64);
        id[8]=(byte)((id[8]&63)|128);
        var now=DateTimeOffset.Now;
        Sample Failed(string kind)=>new(now,null,null,false,kind);
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        try
        {
            using var sock=new Socket(AddressFamily.InterNetwork,SocketType.Dgram,ProtocolType.Udp);
            sock.Connect(ep);
            var buffer=new byte[2048];
            deadline.CancelAfter(1000);
            now=DateTimeOffset.Now;
            long start=Stopwatch.GetTimestamp();
            sock.Send(id);
            while(true)
            {
                int n=await sock.ReceiveAsync(buffer.AsMemory(),SocketFlags.None,deadline.Token).ConfigureAwait(false);
                double ms=Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                if(ms>1000)return Failed("timeout");
                if(!Decode(buffer.AsSpan(0,n),id,out int reported,out bool limit))continue;
                if(reported<0)return Failed("invalid_rtt");
                return new(now,Math.Round(ms,3),reported,limit,"");
            }
        }
        catch(OperationCanceledException) when(!cancel.IsCancellationRequested){return Failed("timeout");}
        catch(SocketException e){return Failed(e.SocketErrorCode.ToString());}
    }
    public static int Period(int count)=>Math.Max(1500,count*50);
    public static async Task Measure(Run run,string path,Action<Run> update,CancellationToken stop)
    {
        if(run.Routes.Length is <1 or >100 || run.Rounds is <1 or >500)throw new ArgumentOutOfRangeException();
        var order=run.Routes.OrderBy(_=>Random.Shared.NextDouble()).ToArray();
        using var slots=new SemaphoreSlim(8);
        async Task<Sample> One(Node node)
        {
            try{return await Probe(node,stop).ConfigureAwait(false);}
            finally{slots.Release();}
        }
        var clock=Stopwatch.StartNew();
        long next=0;
        async Task Pace(long target)
        {
            long left=target-clock.ElapsedMilliseconds;
            if(left>0)await Task.Delay((int)left,stop).ConfigureAwait(false);
        }
        var jobs=new List<Task<Sample>>();
        int silent=0;
        try
        {
            for(int round=1;round<=run.Rounds;round++)
            {
                await Pace(next);
                long epoch=clock.ElapsedMilliseconds;
                next=epoch+Period(order.Length);
                jobs.Clear();
                long last=-100;
                for(int i=0;i<order.Length;i++)
                {
                    await Pace(Math.Max(epoch+50L*i,last+32));
                    await slots.WaitAsync(stop).ConfigureAwait(false);
                    last=clock.ElapsedMilliseconds;
                    jobs.Add(One(order[i].Node));
                }
                Sample[] samples=await Task.WhenAll(jobs).ConfigureAwait(false);
                for(int i=0;i<samples.Length;i++)order[i].Data.Add(samples[i]);
                if(round==1 || round%10==0)run.Save(path);
                update(run);
                silent=(run.Widespread(round-1)||samples.All(s=>s.Total==null))?silent+1:0;
                if(silent>=3)break;
            }
        }
        catch(OperationCanceledException) when(stop.IsCancellationRequested){}
        finally
        {
            // Wait for socket cancellation before disposing the semaphore.
            if(stop.IsCancellationRequested)
                await ((Task)Task.WhenAll(jobs)).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            if(run.Done>0)run.Save(path);
        }
    }
}
