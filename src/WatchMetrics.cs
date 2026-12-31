using System.IO;
using System.Text.Json;

namespace TunnelLab;

internal sealed record WatchSummary(DateTimeOffset At, double? Median, double Missing, int Count, double? P95=null, double? Jitter=null)
{
    internal static WatchSummary From(DateTimeOffset at, List<Sample> samples)
    {
        var row=new Row(new Route(new Node("","",""),samples));
        return new(at,row.Median,row.FailPct,row.Count,row.P95,row.Jitter);
    }

    static int Change(double? before,double? after,double floor,double fraction)
    {
        if(before is not double a || after is not double b)return 0;
        return Math.Abs(b-a)>=Math.Max(floor,Math.Min(a,b)*fraction)?Math.Sign(b-a):0;
    }

    internal string Compare(WatchSummary earlier, bool en)
    {
        int median=Change(earlier.Median,Median,5,.20);
        int tail=Change(earlier.P95,P95,8,.25);
        int jitter=Change(earlier.Jitter,Jitter,2,.5);
        double loss = Missing - earlier.Missing;
        int misses = Math.Abs(loss) >= 5 ? Math.Sign(loss) : 0;
        int[] changes=[median,tail,jitter,misses];
        var trend = changes.Min()<0 && changes.Max()>0 ? (en ? "Mixed changes" : "Разнонаправленные изменения")
            : changes.Max()>0 ? (en ? "Worse" : "Стало хуже")
            : changes.Min()<0 ? (en ? "Better" : "Стало лучше")
            : (en ? "Little change" : "Без заметных изменений");
        return $"{trend} · {earlier.At.LocalDateTime:dd.MM}\u00A0{earlier.At.LocalDateTime:HH:mm}\u00A0→\u00A0{At.LocalDateTime:HH:mm}\n" +
            $"RTT\u00A0{Dashboard.F(earlier.Median)}→{Dashboard.F(Median)} · " +
            $"P95\u00A0{Dashboard.F(earlier.P95)}→{Dashboard.F(P95)} · " +
            $"{(en?"jit":"дж.")}\u00A0{Dashboard.F(earlier.Jitter)}→{Dashboard.F(Jitter)}\u00A0{(en?"ms":"мс")} · " +
            $"{(en?"miss":"потерь")}\u00A0{earlier.Missing:0.#}→{Missing:0.#}%";
    }

    internal static Dictionary<Node, WatchSummary> Previous(IEnumerable<string> files, DateTimeOffset before,
        IEnumerable<Node> targets, CancellationToken token, Action<string>? skipped=null)
    {
        var need = targets.ToHashSet();
        var result = new Dictionary<Node, WatchSummary>();
        foreach (string file in files)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var old = Run.Load(file);
                if (old.Start >= before || old.Done < 30) continue;
                foreach (var route in old.Routes)
                    if (need.Remove(route.Node)) result[route.Node] = From(old.Start, route.Data);
                if (need.Count == 0) break;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or
                InvalidDataException or ArgumentException or InvalidOperationException or NullReferenceException) { skipped?.Invoke(file); }
        }
        return result;
    }
}

internal sealed class WatchWindow
{
    readonly Queue<double?> recent = new();
    readonly List<double?> warm = new();
    int total, missed;
    internal double? Baseline { get; private set; }
    internal double? Median => Row.Quantile(recent.OfType<double>());
    internal double? BaseTypicalStep {get;private set;}
    static double? MedianStep(IEnumerable<double?> values)
    {
        var steps=new List<double>();
        double? prior=null;
        foreach(var x in values){if(x.HasValue && prior.HasValue)steps.Add(Math.Abs(x.Value-prior.Value));prior=x;}
        return steps.Count>=5?Row.Quantile(steps):null;
    }
    internal double? TypicalStep => MedianStep(recent);
    internal bool Unstable => recent.Count==10 && BaseTypicalStep is double b && TypicalStep is double j && j>=Math.Max(b*1.5,b+3);
    internal bool Missing => missed >= 3;
    internal bool Slow => recent.Count == 10 && recent.OfType<double>().Count() >= 7 &&
        Baseline is double b && Median is double m && m >= Math.Max(1.35*b, b+8);
    internal bool Healthy => Baseline.HasValue && recent.Count == 10 && recent.All(x => x.HasValue) && !Slow && !Unstable;
    internal void Add(double? sample)
    {
        recent.Enqueue(sample);
        if (recent.Count > 10) recent.Dequeue();
        missed = sample.HasValue ? 0 : Math.Min(missed + 1, 3);
        if (Baseline.HasValue) return;
        total++;
        warm.Add(sample);
        if(warm.Count>30)warm.RemoveAt(0);
        if (total >= 30 && warm.Count(x=>x.HasValue) >= 20){Baseline=Row.Quantile(warm.OfType<double>()); BaseTypicalStep=MedianStep(warm);}
    }
}

internal sealed class WatchEpisode
{
    bool alerted;
    TimeSpan? healthySince;
    internal bool Notify(WatchWindow node, TimeSpan elapsed)
    {
        if (node.Missing || node.Slow || node.Unstable)
        {
            healthySince = null;
            if (alerted) return false;
            alerted = true;
            return true;
        }
        if (!node.Healthy) healthySince = null;
        else
        {
            healthySince ??= elapsed;
            if (elapsed - healthySince >= TimeSpan.FromSeconds(30)) alerted = false;
        }
        return false;
    }
}
