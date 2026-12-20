using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace TunnelLab;

public record ProbeReply(double TotalMs,int ServerMs,bool Limit,DateTimeOffset At);

public record ProbeStat(int Total,int Good,double? Median,double? P90,double? Max,double FailRate)
{
    public double Jitter {get;init;}
    public int Limits {get;init;}
    public bool LastLimited {get;init;}
    public static ProbeStat From(IReadOnlyList<ProbeReply> samples,int total)
    {
        var values=samples.Select(s=>s.TotalMs).Order().ToArray();
        double? med=null;
        if(values.Length>0)
        {
            int middle=values.Length/2;
            med=values[middle];
            if(values.Length%2==0)
            {
                double lower=values[middle-1];
                med=lower+(med-lower)/2;
            }
        }
        double? p90=values.Length>0?values[(int)Math.Ceiling(values.Length*0.9)-1]:null;
        double rate=total<=0?1:1d*(total-values.Length)/total;
        return new ProbeStat(total,values.Length,med,p90,values.Length>0?values[^1]:null,rate){
            Jitter=samples.Zip(samples.Skip(1),(a,b)=>Math.Abs(a.TotalMs-b.TotalMs)).DefaultIfEmpty().Average(),
            Limits=samples.Count(x=>x.Limit),LastLimited=samples.LastOrDefault()?.Limit==true
        };
    }
}

public static class QuickProbe
{
    public const int DefaultCount=10;
    public const double TimeoutMs=1000;

    // The stopwatch measures the UDP exchange with the tunnel. As in Sample.Total,
    // we treat reported as a separate tunnel-to-backend RTT in ms and add it once.
    // This estimates route cost, not elapsed probe time. Only clientMs affects the timeout.
    internal static ProbeReply FromMeasurement(double clientMs,int reported,bool limit,DateTimeOffset at)
        => new(Math.Round(clientMs,3)+reported,reported,limit,at);

    public static async Task<ProbeReply?> One(Node node,TimeSpan timeout,CancellationToken cancel)
    {
        if(!IPEndPoint.TryParse(node.Address,out var ep))return null;
        ep=new IPEndPoint(ep.Address,ep.Port+1);
        var id=RandomNumberGenerator.GetBytes(16);
        id[6]=(byte)((id[6]&15)|64);
        id[8]=(byte)((id[8]&63)|128);
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        deadline.CancelAfter(timeout);
        try
        {
            using var sock=new Socket(AddressFamily.InterNetwork,SocketType.Dgram,ProtocolType.Udp);
            sock.Connect(ep);
            var buffer=new byte[2048];
            long start=Stopwatch.GetTimestamp();
            await sock.SendAsync(id,SocketFlags.None,deadline.Token).ConfigureAwait(false);
            var at=DateTimeOffset.Now;
            while(true)
            {
                int n=await sock.ReceiveAsync(buffer.AsMemory(),SocketFlags.None,deadline.Token).ConfigureAwait(false);
                double ms=Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                if(ms>TimeoutMs)return null;
                if(!ProbeCodec.Decode(buffer.AsSpan(0,n),id,out int reported,out bool limit))continue;
                if(reported<0)return null;
                return FromMeasurement(ms,reported,limit,at);
            }
        }
        catch(OperationCanceledException){return null;}
        catch(SocketException){return null;}
    }

    public static async Task<ProbeStat> Measure(Node node,int count,CancellationToken cancel,Action<ProbeReply>? onReply=null)
    {
        count=Math.Clamp(count,1,10);
        var replies=new List<ProbeReply>();
        for(int i=0;i<count;i++)
        {
            if(cancel.IsCancellationRequested)break;
            var r=await One(node,TimeSpan.FromMilliseconds(TimeoutMs),cancel).ConfigureAwait(false);
            if(r!=null){replies.Add(r);onReply?.Invoke(r);}
            if(i+1<count)await Task.Delay(100,cancel).ConfigureAwait(false);
        }
        return ProbeStat.From(replies,count);
    }
}

public static class AutoRoute
{
    public const int MinimumReplies=3;

    public static double Score(ProbeStat s)
    {
        if(s==null || s.Good<MinimumReplies || s.P90==null || s.Median==null || s.LastLimited || s.FailRate>0.1)return double.PositiveInfinity;
        // Compare in milliseconds. Prefer a narrow tail and consistent replies at similar RTT.
        return s.P90.Value + 0.5*(s.P90.Value-s.Median.Value) + s.Jitter
            + s.FailRate*QuickProbe.TimeoutMs + 100d*s.Limits/s.Total;
    }

    // Probe every candidate in parallel rounds; each round sends one probe to every node.
    // The winner is the node with the lowest stability cost; ties keep catalog order.
    public static async Task<(RouteCandidate? Best,ProbeStat? Stat,string Report)> Pick(Node[] targets,int probes,TimeSpan budget,CancellationToken cancel,Action<string>? progress=null)
    {
        if(targets.Length==0)return (null,null,"Нет узлов для опроса.");
        var since=Stopwatch.StartNew();
        var buffers=targets.Select(_=>new List<ProbeReply>()).ToArray();
        var totals=new int[targets.Length];
        probes=Math.Clamp(probes,1,10);
        int rounds=0;
        for(int round=0;round<probes;round++)
        {
            if(cancel.IsCancellationRequested)break;
            var tasks=new Task[targets.Length];
            for(int i=0;i<targets.Length;i++)
            {
                int idx=i;
                tasks[idx]=Task.Run(async()=>{
                    var r=await QuickProbe.One(targets[idx],TimeSpan.FromMilliseconds(QuickProbe.TimeoutMs),cancel).ConfigureAwait(false);
                    if(r!=null)lock(buffers[idx])buffers[idx].Add(r);
                },cancel);
            }
            try{await Task.WhenAll(tasks).ConfigureAwait(false);}
            catch(OperationCanceledException){}
            if(cancel.IsCancellationRequested)break;
            for(int i=0;i<targets.Length;i++)totals[i]=round+1;
            rounds=round+1;
            if(round+1<probes && since.Elapsed<budget)
            {
                try{await Task.Delay(100,cancel).ConfigureAwait(false);}catch(OperationCanceledException){break;}
            }
            else if(since.Elapsed>=budget)break;
        }
        if(cancel.IsCancellationRequested)return (null,null,"Проверка прервана.");
        RouteCandidate? best=null;
        ProbeStat? bestStat=null;
        double bestScore=double.PositiveInfinity;
        for(int i=0;i<targets.Length;i++)
        {
            var stat=ProbeStat.From(buffers[i],Math.Max(1,totals[i]));
            double score=Score(stat);
            if(score<bestScore)
            {
                bestScore=score;
                best=new RouteCandidate(targets[i].Group,targets[i].Name,targets[i].Address);
                bestStat=stat;
            }
        }
        if(best==null || bestStat==null)return (null,null,$"За {rounds} раундов нет подходящих узлов.");
        string report=$"{best.Name}: медиана {bestStat.Median:0.0} мс, P90 {bestStat.P90:0.0} мс, джиттер {bestStat.Jitter:0.0} мс, лимиты {bestStat.Limits}, ответов {bestStat.Good}/{bestStat.Total}";
        progress?.Invoke(report);
        return (best,bestStat,report);
    }
}
