using TunnelLab;

internal static partial class Checks
{
    static async Task EarlyProbeChecks()
    {
        var silent=new Node("Test","Silent","127.0.0.1:29450");
        var first=new Node("Test","First","127.0.0.1:29451");
        var second=new Node("Test","Second","127.0.0.1:29452");
        var limited=new Node("Test","Limited","127.0.0.1:29453");
        var nodes=new[]{silent,first,second,limited};
        var counts=new int[nodes.Length];
        var budget=TimeSpan.FromSeconds(15);

        Task<ProbeReply?> Reply(Node node,CancellationToken cancel)
        {
            int index=Array.IndexOf(nodes,node);
            int attempt=Interlocked.Increment(ref counts[index]);
            ProbeReply? reply=node==silent || (node!=limited && attempt==1)
                ? null
                : new ProbeReply(node==limited?1:20,5,node==limited || attempt==2,DateTimeOffset.UnixEpoch);
            return Task.FromResult(reply);
        }

        var (best,stat,_)=await AutoRoute.Pick(nodes,10,budget,CancellationToken.None,Reply,null);
        Check(counts.SequenceEqual(new[]{2,10,10,10}),
            "auto stops probing a silent node after two misses and completes ten rounds for viable nodes");
        Check(best?.Name==first.Name && stat is {Total:10,Good:9,Limits:1,LastLimited:false},
            "auto accepts exactly one miss, lets a limit clear and keeps the original order in a tie");

        Array.Clear(counts);
        var noWinner=await AutoRoute.Pick(new[]{silent},10,budget,CancellationToken.None,Reply,null);
        Check(noWinner.Best==null && counts[0]==2,
            "auto ends after two rounds when all candidates are ineligible");

        Array.Clear(counts);
        var shortRun=await AutoRoute.Pick(new[]{silent},9,budget,CancellationToken.None,Reply,null);
        Check(shortRun.Best==null && counts[0]==1,
            "one missed reply cannot qualify with fewer than ten planned probes");

        using var cancel=new CancellationTokenSource();
        var cancelled=await AutoRoute.Pick(new[]{first},10,budget,cancel.Token,(node,ct)=>{
            cancel.Cancel();
            return Task.FromResult<ProbeReply?>(new ProbeReply(20,5,false,DateTimeOffset.UnixEpoch));
        },null);
        Check(cancelled.Best==null && cancelled.Stat==null,
            "auto cancellation discards incomplete results");
    }
}
