using System.Diagnostics;
using System.IO;
using System.Media;
using System.Windows;

namespace TunnelLab;

public sealed partial class Dashboard
{
    WatchTray? tray;
    CancellationTokenSource? watching, historyRead;
    Dictionary<Node,WatchSummary> previous = new();
    string watchStatus="", watchReadings="";
    (Node Node, bool Steam)? watchedRoute;
    static string W(string ru,string en) => Preferences.English ? en : ru;

    void InitWatch()
    {
        UpdateWatchButton();
        B("Watch").Click+=(_,_)=>WatchMenu();
        Win.Closed+=(_,_)=>{StopWatch();historyRead?.Cancel();};
    }

    void UpdateWatchButton()
    {
        var button=B("Watch");
        button.Content=watchedRoute==null ? W("Наблюдение ▾","Monitor ▾")
            : tray==null ? W("Подключение…","Connecting…") : W("● Наблюдение ▾","● Monitoring ▾");
        button.ToolTip=watchedRoute is {} r ? $"{(r.Steam?"Steam":"EXBO")} · {r.Node.Name}" :
            W("Наблюдение за ручным туннелем","Monitor a manual tunnel");
    }

    void WatchMenu()
    {
        var items=new List<(string,Action)>();
        if(watching==null)
        {
            var cfg=loadConfig(configPath);
            foreach(bool isSteam in new[]{true,false})
            {
                var profile=cfg.For(isSteam);
                if(profile.Mode!="manual" || ConfigNode(profile) is not {} saved)continue;
                string platformName=isSteam?"Steam":"EXBO";
                items.Add(($"{platformName} · {saved.Name} · "+W("следить в трее","monitor in tray"),
                    ()=>BeginWatch(saved.ToNode(),platformName)));
            }
            if(items.Count==0)
                items.Add((W("Выбрать ручной туннель…","Select a manual tunnel…"),()=>B("RouteButton").RaiseEvent(
                    new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent))));
        }
        else
        {
            if(watchReadings.Length>0)items.Add((watchReadings,()=>MessageBox.Show(Win,watchReadings,"RouteScope")));
            items.Add((watchStatus,()=>MessageBox.Show(Win,watchStatus,"RouteScope")));
            if(tray!=null)items.Add((W("Свернуть в трей","Hide to tray"),Win.Hide));
            items.Add((W("Остановить наблюдение","Stop monitoring"),StopWatch));
        }
        items.Add((W("Прослушать сигнал","Preview sound"),async ()=>await PreviewWatchSound()));
        Menu("Watch",items);
    }

    async Task PreviewWatchSound()
    {
        try
        {
            await Task.Run(() =>
            {
                using var sound=typeof(Dashboard).Assembly.GetManifestResourceStream("watch-preview.wav");
                if(sound==null)throw new IOException(W("Звук недоступен.","Sound unavailable."));
                using var player=new SoundPlayer(sound);
                player.PlaySync();
            });
        }
        catch(Exception ex){Alert(ex);}
    }

    internal void StopWatch()
    {
        var old=watching;
        watching=null;watchedRoute=null;UpdateWatchButton();
        old?.Cancel();
        tray?.Dispose();tray=null;
        if(old!=null)Notify(W("Наблюдение остановлено.","Monitoring stopped."));
    }

    async void BeginWatch(Node selected,string platformName)
        => await MonitorAsync(selected,platformName, async ct=>(await Catalog.Get(ct)).Nodes,
            Engine.Probe,TimeSpan.FromSeconds(2));

    internal async Task MonitorAsync(Node selected,string platformName,
        Func<CancellationToken,Task<Node[]>> catalog, Func<Node,CancellationToken,Task<Sample>> probe, TimeSpan interval)
    {
        if(watching!=null || busy || switching)return;
        using var lifetime=new CancellationTokenSource();
        watching=lifetime;
        watchedRoute=(selected,platformName=="Steam");UpdateWatchButton();watchReadings="";
        var token=lifetime.Token;
        try
        {
            watchStatus=W("Выбираю контрольный узел…","Selecting a control…");Notify(watchStatus);
            var nodes=await catalog(token);
            token.ThrowIfCancellationRequested();
            if(!nodes.Contains(selected))throw new IOException(W("Ручной узел отсутствует в текущем каталоге.","Manual node is absent from the current catalog."));
            var ranked=run?.Done>0 ? Row.Rank(run).Where(r=>r.Eligible).Select(r=>r.Route.Node) : Enumerable.Empty<Node>();
            var candidates=ranked.Concat(nodes).Where(n=>n.Address!=selected.Address && nodes.Contains(n));
            var control=candidates.FirstOrDefault(n=>n.Group!=selected.Group)??candidates.FirstOrDefault()
                ??throw new IOException(W("Нет второго узла для сравнения.","No second node for comparison."));
            var watchRoot=Path.Combine(root,"Monitor");
            var start=DateTimeOffset.Now;
            int skipped=0;
            var old=await Task.Run(()=>WatchSummary.Previous(WatchFiles(watchRoot),start,[selected],token,_=>skipped++),token);
            token.ThrowIfCancellationRequested();
            if(skipped>0)ShowHistoryWarning(skipped.ToString());
            tray=new WatchTray(Win,"RouteScope · "+platformName+" · "+selected.Name,Preferences.English,StopWatch);
            UpdateWatchButton();
            var target=new WatchWindow();var reference=new WatchWindow();var episode=new WatchEpisode();
            var samples=new List<Sample>();
            var clock=Stopwatch.StartNew();
            using var timer=new PeriodicTimer(interval);
            watchStatus=$"{selected.Name} / {control.Name} · "+W("набираю минуту проб","collecting a minute of samples");
            Notify(watchStatus);Win.Hide();
            do
            {
                var pair=await Task.WhenAll(probe(selected,token),probe(control,token));
                token.ThrowIfCancellationRequested();
                target.Add(pair[0].Total);reference.Add(pair[1].Total);
                watchReadings=$"{selected.Name}  {F(pair[0].Total)}   /   {control.Name}  {F(pair[1].Total)} "+W("мс","ms");
                if(samples.Count<30)
                {
                    samples.Add(pair[0]);
                    if(samples.Count==30)
                    {
                        var folder=Directory.CreateDirectory(Path.Combine(watchRoot,start.ToString("yyyy-MM-dd_HH-mm-ss-fff")+"_"+Guid.NewGuid().ToString("N")[..8]));
                        new Run(start,"monitor",30,platformName,[new Route(selected,samples)]).Save(Path.Combine(folder.FullName,"run.json"));
                        if(old.TryGetValue(selected,out var baseline))
                        {
                            watchStatus=selected.Name+" · "+WatchSummary.From(start,samples).Compare(baseline,Preferences.English);
                            tray!.Balloon(watchStatus);Notify(watchStatus);
                        }
                        else {watchStatus=$"{selected.Name} / {control.Name} · "+W("первая серия записана","first series recorded");Notify(watchStatus);}
                    }
                }
                if(episode.Notify(target,clock.Elapsed))
                {
                    string reason=target.Missing?W("3 пробы подряд без ответа","3 consecutive probes missed"):
                        target.Unstable && !target.Slow ? W("Типичный шаг RTT","Typical RTT step")+$" {F(target.BaseTypicalStep)} → {F(target.TypicalStep)} "+W("мс","ms"):
                        $"RTT {F(target.Baseline)} → {F(target.Median)} "+W("мс","ms");
                    string other=reference.Missing||reference.Slow||reference.Unstable?W("тоже ухудшился","also degraded"):
                        reference.Healthy?W("стабилен","stable"):W("мало данных для вывода","insufficient evidence");
                    watchStatus=$"{selected.Name}: {reason}. {control.Name}: {other}.";
                    if(Preferences.Current.WatchSound)_=PreviewWatchSound();
                    tray!.Balloon(watchStatus);Notify(watchStatus);
                }
            }while(await timer.WaitForNextTickAsync(token));
        }
        catch(OperationCanceledException) when(token.IsCancellationRequested){}
        catch(Exception ex){if(!token.IsCancellationRequested){tray?.Restore();Alert(ex);}}
        finally{if(watching==lifetime){tray?.Dispose();tray=null;watching=null;watchedRoute=null;UpdateWatchButton();}}
    }

    IEnumerable<string> WatchFiles(string watchRoot)
    {
        var snapshots=Directory.Exists(watchRoot)?Directory.EnumerateDirectories(watchRoot)
            .Select(d=>Path.Combine(d,"run.json")).Where(File.Exists):Enumerable.Empty<string>();
        return History().Concat(snapshots).OrderByDescending(f=>Path.GetFileName(Path.GetDirectoryName(f)),StringComparer.Ordinal);
    }

    void ShowHistoryWarning(string detail)
    {
        var label=T("HistoryWarning");
        label.Text=W("Не удалось прочитать историю: ","History read error: ")+detail;
        label.Visibility=Visibility.Visible;
    }

    async void LoadComparisons(Run current)
    {
        historyRead?.Cancel();
        using var lifetime=new CancellationTokenSource();
        historyRead=lifetime;
        previous=new();
        int skipped=0;
        T("HistoryWarning").Visibility=Visibility.Collapsed;
        try
        {
            var data=await Task.Run(()=>WatchSummary.Previous(WatchFiles(Path.Combine(root,"Monitor")),current.Start,current.Routes.Select(r=>r.Node),lifetime.Token,_=>skipped++));
            if(!lifetime.IsCancellationRequested && run?.Start==current.Start){previous=data;UpdateComparison(Current?.Value);if(skipped>0)ShowHistoryWarning(skipped.ToString());}
        }
        catch(OperationCanceledException){}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException){if(!lifetime.IsCancellationRequested)ShowHistoryWarning(e.Message);}
        finally{if(historyRead==lifetime)historyRead=null;}
    }

    void UpdateComparison(Row? row)
    {
        var t=T("Previous");
        string text="";
        if(run!=null && row?.Count>=30 && previous.TryGetValue(row.Route.Node,out var older))
            text=WatchSummary.From(run.Start,row.Route.Data).Compare(older,Preferences.English);
        var vis=text.Length>0?Visibility.Visible:Visibility.Collapsed;
        t.Text=text;t.ToolTip=text;t.Visibility=vis;
        Get<System.Windows.Controls.Border>("PreviousBox").Visibility=vis;
    }
}
