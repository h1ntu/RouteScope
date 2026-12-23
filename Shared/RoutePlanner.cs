using System.IO;
namespace TunnelLab;

public sealed record LaunchDecision(
    string Platform,
    string Mode,
    RouteCandidate? Node,
    string Source, // manual | auto-measured | auto-live | off
    string[] FinalArgs,
    string Note,
    double? Median=null,
    double? P90=null,
    int Good=0,
    int Probes=0);

public static class RoutePlanner
{
    internal const int AutoCandidateLimit=12;

    internal static HashSet<string> ExcludedGroups(LauncherProfile profile) =>
        new(profile.ExcludedGroups??[],StringComparer.OrdinalIgnoreCase);

    internal static RouteCandidate[] AutoCandidates(LauncherConfig config,LauncherProfile profile)
    {
        var excluded=ExcludedGroups(profile);
        var candidates=profile.Pool.Count>0?profile.Pool:config.Measured??[];
        return candidates.Select(LauncherConfigCodec.Normalize).OfType<RouteCandidate>()
            .Where(node=>!excluded.Contains(node.Group)).Take(AutoCandidateLimit).ToArray();
    }

    public static string PlatformFor(LauncherConfig cfg,string targetExe)
    {
        string full=Path.GetFullPath(targetExe);
        bool Matches(LauncherProfile? p)=>
            p!=null && !string.IsNullOrWhiteSpace(p.Game) &&
            string.Equals(Path.GetFullPath(Path.Combine(p.Game!,Ifeo.TargetExe)),full,StringComparison.OrdinalIgnoreCase);
        bool steam=Matches(cfg.Steam),exbo=Matches(cfg.Exbo);
        if(steam==exbo)return "generic"; // neither or both: no single configured owner
        return steam?"Steam":"EXBO";
    }

    // A profile is never inferred from which modes happen to be enabled.
    public static LauncherProfile? ProfileFor(LauncherConfig cfg,string platform)=>platform switch
    {
        "Steam"=>cfg.Steam,
        "EXBO"=>cfg.Exbo,
        _=>null
    };

    // Probes candidate nodes for the current launch and returns the best responding one.
    public static Func<Node[],int,TimeSpan,CancellationToken,Task<(RouteCandidate? Best,ProbeStat? Stat,string Report)>> LiveProbe
        = (nodes,probes,budget,ct)=>AutoRoute.Pick(nodes,probes,budget,ct,null);

    public static Func<CancellationToken,Task<Node[]>> CatalogFetch
        = async ct=>{ var r=await Catalog.Get(ct).ConfigureAwait(false); return r.Nodes; };

    public static async Task<LaunchDecision> Decide(LauncherConfig cfg,string targetExe,string[] originalArgs,CancellationToken cancel,Action<string>? progress=null)
    {
        string platform=PlatformFor(cfg,targetExe);
        var profile=ProfileFor(cfg,platform);
        if(profile==null)
            return new(platform,"off",null,"off",originalArgs,"Нет однозначного совпадения с папкой профиля. Исходные параметры сохранены.");
        string mode=profile.Mode??"off";
        string region=RouteArgs.ValidRegion(profile.Region)?profile.Region:"ru";
        if(mode=="off" || !RouteArgs.ValidRegion(region))
            return new(platform,"off",null,"off",originalArgs,"Маршрут Tunnel Lab выключен: игра запущена без переопределения.");

        if(mode=="manual")
        {
            var node=LauncherConfigCodec.Normalize(profile.Node);
            if(node==null)
                return new(platform,mode,null,"off",originalArgs,"Ручной узел не выбран или повреждён: запуск без переопределения.");
            var args=RouteArgs.Apply(originalArgs,region,node.Address);
            return new(platform,mode,node,"manual",args,$"Ручной выбор: {node.Name} ({node.Address}).");
        }

        var custom=profile.Pool.Count>0;
        var candidates=AutoCandidates(cfg,profile);
        if(candidates.Length>0)
        {
            var subset=candidates.Select(n=>n.ToNode()).ToArray();
            progress?.Invoke(custom?$"Проверяю свой список ({subset.Length} узл.)…":$"Проверяю {subset.Length} лучших узлов из замера…");
            using var budget=new CancellationTokenSource(TimeSpan.FromSeconds(15));
            using var linked=CancellationTokenSource.CreateLinkedTokenSource(cancel,budget.Token);
            var (best,stat,report)=await LiveProbe(subset,QuickProbe.DefaultCount,TimeSpan.FromSeconds(15),linked.Token).ConfigureAwait(false);
            if(best!=null)
            {
                var args=RouteArgs.Apply(originalArgs,region,best.Address);
                return new(platform,mode,best,custom?"auto-pool":"auto-measured",args,$"Автовыбор ({report}).",stat?.Median,stat?.P90,stat?.Good??0,stat?.Total??0);
            }
            if(!custom)progress?.Invoke("Нет подходящих узлов. Опрашиваю каталог…");
        }

        if(custom || cancel.IsCancellationRequested)
            return new(platform,mode,null,"off",originalArgs,"Нет подходящего узла в списке. Выбор оставлен игре.");

        // Fall back to probing the live catalog, excluding configured groups.
        Node[] live=[];
        try{
            using var cts=new CancellationTokenSource(TimeSpan.FromSeconds(7));
            using var linked=CancellationTokenSource.CreateLinkedTokenSource(cancel,cts.Token);
            live=await CatalogFetch(linked.Token).ConfigureAwait(false) ?? Array.Empty<Node>();
        }catch(Exception e) when(e is IOException or OperationCanceledException or TaskCanceledException){}
        var excluded=ExcludedGroups(profile);
        var targets=live.Where(n=>!excluded.Contains(n.Group)).ToArray();
        if(targets.Length>0)
        {
            progress?.Invoke($"Опрашиваю каталог: {targets.Length} узлов…");
            using var budget=new CancellationTokenSource(TimeSpan.FromSeconds(15));
            using var linked=CancellationTokenSource.CreateLinkedTokenSource(cancel,budget.Token);
            var (best,stat,report)=await LiveProbe(targets,QuickProbe.DefaultCount,TimeSpan.FromSeconds(15),linked.Token).ConfigureAwait(false);
            if(best!=null)
            {
                var args=RouteArgs.Apply(originalArgs,region,best.Address);
                return new(platform,mode,best,"auto-live",args,$"Автовыбор по каталогу ({report}).",stat?.Median,stat?.P90,stat?.Good??0,stat?.Total??0);
            }
        }

        return new(platform,mode,null,"off",originalArgs,"Не удалось выбрать узел: запуск без переопределения.");
    }
}
