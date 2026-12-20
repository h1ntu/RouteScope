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
    public static string PlatformFor(LauncherConfig cfg,string targetExe)
    {
        string full=Path.GetFullPath(targetExe);
        bool Matches(LauncherProfile? p)=>
            p!=null && !string.IsNullOrWhiteSpace(p.Game) &&
            string.Equals(Path.GetFullPath(Path.Combine(p.Game!,Ifeo.TargetExe)),full,StringComparison.OrdinalIgnoreCase);
        bool steam=Matches(cfg.Steam),exbo=Matches(cfg.Exbo);
        if(steam)return "Steam";
        if(exbo)return "EXBO";
        return "generic";
    }

    // For an unrecognized game path only an unambiguous single active profile is used.
    public static LauncherProfile? ProfileFor(LauncherConfig cfg,string platform)=>platform switch
    {
        "Steam"=>cfg.Steam,
        "EXBO"=>cfg.Exbo,
        _=>AmbiguousGeneric(cfg)?null:(cfg.Steam.Mode!="off"?cfg.Steam:cfg.Exbo.Mode!="off"?cfg.Exbo:cfg.Steam)
    };

    public static bool AmbiguousGeneric(LauncherConfig cfg)=>
        cfg.Steam.Mode!="off" && cfg.Exbo.Mode!="off";

    // Probes candidate nodes for the current launch and returns the best responding one.
    public static Func<Node[],int,TimeSpan,CancellationToken,Task<(RouteCandidate? Best,ProbeStat? Stat,string Report)>> LiveProbe
        = (nodes,probes,budget,ct)=>AutoRoute.Pick(nodes,probes,budget,ct,null);

    public static Func<CancellationToken,Task<Node[]>> CatalogFetch
        = async ct=>{ var r=await Catalog.Get(ct).ConfigureAwait(false); return r.Nodes; };

    public static async Task<LaunchDecision> Decide(LauncherConfig cfg,string targetExe,string[] originalArgs,CancellationToken cancel,Action<string>? progress=null)
    {
        string platform=PlatformFor(cfg,targetExe);
        if(platform=="generic" && AmbiguousGeneric(cfg))
            return new(platform,"off",null,"off",originalArgs,"Папка игры не распознана, а активны оба профиля (Steam и EXBO). Укажите папку игры в Tunnel Lab. Запуск без переопределения.");
        var profile=ProfileFor(cfg,platform)??new LauncherProfile();
        string mode=profile.Mode??"off";
        string region=RouteArgs.ValidRegion(profile.Region)?profile.Region:"ru";
        if(mode=="off" || !RouteArgs.ValidRegion(region))
            return new(platform,"off",null,"off",originalArgs,"Маршрут Tunnel Lab выключен: игра запущена без переопределения.");

        var excluded=new HashSet<string>(profile.ExcludedGroups??new(),StringComparer.OrdinalIgnoreCase);
        if(mode=="manual")
        {
            var node=LauncherConfigCodec.Normalize(profile.Node);
            if(node==null)
                return new(platform,mode,null,"off",originalArgs,"Ручной узел не выбран или повреждён: запуск без переопределения.");
            var args=RouteArgs.Apply(originalArgs,region,node.Address);
            return new(platform,mode,node,"manual",args,$"Ручной выбор: {node.Name} ({node.Address}).");
        }

        // auto: first try the measured list (already ordered best-first by Tunnel Lab).
        var measured=(cfg.Measured??new()).Select(LauncherConfigCodec.Normalize).Where(n=>n!=null)
            .Where(n=>!excluded.Contains(n!.Group)).Select(n=>n!).ToList();
        if(measured.Count>0)
        {
            int take=Math.Min(measured.Count,12);
            var subset=measured.Take(take).Select(n=>n.ToNode()).ToArray();
            progress?.Invoke($"Проверяю {subset.Length} лучших узлов из замера…");
            using var budget=new CancellationTokenSource(TimeSpan.FromSeconds(15));
            using var linked=CancellationTokenSource.CreateLinkedTokenSource(cancel,budget.Token);
            var (best,stat,report)=await LiveProbe(subset,QuickProbe.DefaultCount,TimeSpan.FromSeconds(15),linked.Token).ConfigureAwait(false);
            if(best!=null)
            {
                var args=RouteArgs.Apply(originalArgs,region,best.Address);
                return new(platform,mode,best,"auto-measured",args,$"Автовыбор из замера ({report}).",stat?.Median,stat?.P90,stat?.Good??0,stat?.Total??0);
            }
            progress?.Invoke("Измеренные узлы не ответили. Опрашиваю каталог…");
        }

        // Fall back to probing the live catalog, excluding configured groups.
        Node[] live=[];
        try{
            using var cts=new CancellationTokenSource(TimeSpan.FromSeconds(7));
            using var linked=CancellationTokenSource.CreateLinkedTokenSource(cancel,cts.Token);
            live=await CatalogFetch(linked.Token).ConfigureAwait(false) ?? Array.Empty<Node>();
        }catch(Exception e) when(e is IOException or OperationCanceledException or TaskCanceledException){}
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

        // Nothing responded: keep the last valid measured node if hard timeout didn't cancel us.
        if(measured.Count>0 && !cancel.IsCancellationRequested)
        {
            var node=measured[0];
            var args=RouteArgs.Apply(originalArgs,region,node.Address);
            return new(platform,mode,node,"auto-fallback",args,$"Узлы не ответили на проверку: использую первый из замера {node.Name} ({node.Address}).");
        }
        return new(platform,mode,null,"off",originalArgs,"Не удалось выбрать узел: запуск без переопределения.");
    }
}
