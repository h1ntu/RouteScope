using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Path=System.IO.Path;
using Brush=System.Windows.Media.Brush;

namespace TunnelLab;
public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        CultureInfo.CurrentCulture=CultureInfo.GetCultureInfo("ru-RU");
        try
        {
            if(args.Length>0 && args[0]=="--component-admin")return ComponentAdmin.Run(args);
            if(args.Length>0 && args[0]=="--export")
            {
                var r=Run.Load(args[1]);Files.Export(r,Path.GetDirectoryName(Path.GetFullPath(args[1]))!);
                return 0;
            }
            var app=new Application();
            bool preview=args.Length>0 && args[0]=="--preview";
            string root=preview?Path.GetFullPath(args[1]):Path.Combine(AppContext.BaseDirectory,"Замеры");
            if(!preview){
                app.ShutdownMode=ShutdownMode.OnExplicitShutdown;
                if(!Preferences.Read(Preferences.Storage) && Preferences.Dialog(null,Preferences.Storage).ShowDialog()!=true)return 0;
            }
            var ui=new Dashboard(root);
            if(preview)
            {
                if(args.Length>5&&args[5]=="route")ui.OpenSheet();
                ui.Preview(args[2],int.Parse(args[3]),int.Parse(args[4]));return 0;
            }
            app.MainWindow=ui.Win;
            if(Preferences.Current.CheckOnStartup){
                async void FirstRender(object? sender,EventArgs e){
                    ui.Win.ContentRendered-=FirstRender;
                    await Updates.Check(ui.Win,Preferences.English,startup:true);
                }
                ui.Win.ContentRendered+=FirstRender;
            }
            app.ShutdownMode=ShutdownMode.OnMainWindowClose;
            return app.Run(ui.Win);
        }
        catch(Exception ex)
        {
            // An unexpected admin error must not create a diagnostic in the caller's working directory.
            if(args.Length>0 && args[0]=="--component-admin")return 4;
            if(args.Length==0)MessageBox.Show(ex.Message,"RouteScope");
            else File.WriteAllText("lab-error.txt",ex.ToString());
            return 1;
        }
    }
}
public record Entry(int Rank,Row Value,Style TipStyle)
{
    ToolTip[]? cellTips;
    public ToolTip[] CellTips=>cellTips??=new[]{
        (Preferences.T("Место в рейтинге"),"rank"),(Preferences.T("Узел"),"Name"),(Preferences.T("Медиана · мс"),"Median"),(Preferences.T("P95 · мс"),"P95"),
        (Preferences.T("P99 · мс"),"P99"),(Preferences.T("Джиттер · мс"),"Jitter"),(Preferences.T("Неудачные пробы"),"FailPct"),(Preferences.T("Балл · меньше лучше"),"Score")
    }.Select(t=>new ToolTip{Style=TipStyle,Tag=t.Item1,Content=t.Item2=="Score"?Help.Cost(Value):Help.Tips[t.Item2]}).ToArray();
    public string Number=>Value.Eligible?Rank.ToString():"—";
    public string Mid=>Dashboard.F(Value.Median);
    public string High=>Dashboard.F(Value.P95);
    public string Tail=>Dashboard.F(Value.P99);
    public string Diff=>Dashboard.F(Value.Jitter,"0.00");
    public string Loss=>Value.FailPct.ToString("0.##")+"%";
    public Brush LossBrush=>Value.Failed>0?Dashboard.Amber:Dashboard.Muted;
    public string Cost=>Dashboard.F(Value.Score);
    public string Hint=>(Preferences.English ? $"{Value.Group} / {Value.Name}   ·   {Value.Good} of {Value.Count}   {Value.Status}" : $"{Value.Group} / {Value.Name}   ·   {Value.Good} из {Value.Count}   {Value.Status}");
}
public sealed partial class Dashboard
{
    public readonly Window Win=(Window)XamlReader.Parse(Preferences.View());
    static readonly Dictionary<string,Brush> Palette=new();
    public static Brush ColorOf(string code)
    {
        string key=Artwork.Theme(code);
        if(Palette.TryGetValue(key,out var brush))return brush;
        var b=(SolidColorBrush)new BrushConverter().ConvertFromString(key)!;
        b.Freeze();
        return Palette[key]=b;
    }
    public static Brush Muted=>ColorOf("#AFAFAF");
    public static Brush Amber=>ColorOf("#FFFFFF");
    public static Brush Mint=>ColorOf("#F3F3F3");
    readonly string root;
    T Get<T>(string id) where T:FrameworkElement=>(T)Win.FindName(id);
    Button B(string id)=>Get<Button>(id);
    TextBlock T(string id)=>Get<TextBlock>(id);
    ListBox Table=>Get<ListBox>("Table");
    Canvas Chart=>Get<Canvas>("Graph");
    Entry? Current=>Table.SelectedItem as Entry;
    Entry? best;
    string? activeDir;
    Run? run;
    CancellationTokenSource? cts;
    bool busy=>cts!=null;
    bool omit=true,automatic=true,up=true,redrawing,close;
    string sort="Score",filter="",scope="RU",oneName="",oneGroup="";
    int rounds=60;
    bool slice;
    double progress;
    readonly Dictionary<string,string> headings=new();
    public static string F(double? n,string fmt="0.0")=>n?.ToString(fmt)??"—";
    static bool IsSecond(string group)=>group=="MSK2"||group=="MSK2X";
    void Fill(double pct)
    {
        progress=pct;
        Get<Border>("Fill").Width=Math.Max(0,Get<Border>("Bar").ActualWidth*pct);
    }
    void Notify(string s){T("Status").Text=s;T("Status").ToolTip=s;}
    void Alert(Exception e)=>MessageBox.Show(Win,Preferences.TranslateStatus(e.Message),"RouteScope",MessageBoxButton.OK,MessageBoxImage.Warning);
    // Entry point used by secondary dialogs (e.g. exit prompt during install).
    public Dashboard(string folder):this(folder,Path.Combine(Path.Combine(LauncherPaths.BaseDir),"route.json"),RouteAdmin.LoadOrDefault,AdminRunner.Run){}
    public Dashboard(string folder,string configPath,Func<string,LauncherConfig> loadConfig,Func<string,Task<(int Code,string Output)>> orAdmin)
        :this(folder,configPath,loadConfig,orAdmin,ReadRouteComponent)
    {
    }

    internal Dashboard(string folder,string configPath,Func<string,LauncherConfig> loadConfig,Func<string,Task<(int Code,string Output)>> orAdmin,
        Func<RouteComponentState> readRouteComponent)
    {
        root=folder;
        this.configPath=configPath;this.loadConfig=loadConfig;this.runAdmin=orAdmin;
        this.readRouteComponent=readRouteComponent;
        saveConfig=cfg=>{
            RouteAdmin.Save(this.configPath,cfg);
            if(watchedRoute is {} active){
                var saved=cfg.For(active.Steam);
                if(saved.Mode!="manual" || ConfigNode(saved)?.ToNode()!=active.Node)StopWatch();
            }
        };
        WindowBounds.Attach(Win);
        var background=new AsciiField(Win,Get<DockPanel>("Hero"));
        Get<Grid>("Stage").Children.Insert(0,background);
        var glyphs=new GlyphTrail(Win,Get<Grid>("Stage"),Get<Grid>("Sheet"));
        B("Settings").Click+=(_,_)=>{
            if(busy || switching)return;
            var previous=Preferences.Current;
            if(Preferences.Dialog(Win,Preferences.Storage).ShowDialog()!=true)return;
            if(previous.ArtworkId==Preferences.Current.ArtworkId && previous.Language==Preferences.Current.Language){background.SetMotion(Preferences.Current.Animation);glyphs.Clear();glyphs.Enabled=Preferences.Current.Animation;return;}
            Help.Reload();
            var next=new Dashboard(folder,this.configPath,this.loadConfig,this.runAdmin,this.readRouteComponent);
            next.Win.WindowStartupLocation=WindowStartupLocation.Manual;
            next.Win.Left=Win.RestoreBounds.Left;next.Win.Top=Win.RestoreBounds.Top;
            next.Win.Width=Win.RestoreBounds.Width;next.Win.Height=Win.RestoreBounds.Height;
            next.Win.WindowState=Win.WindowState;
            next.Get<TextBox>("LabelBox").Text=Get<TextBox>("LabelBox").Text;
            if(run!=null){next.activeDir=activeDir;next.Set(run);next.omit=omit;next.filter=filter;next.slice=slice;next.sort=sort;next.up=up;next.Render();next.Status();}
            next.oneName=oneName; next.oneGroup=oneGroup; next.rounds=rounds;
            next.Scope(scope,scope switch{
                "SKIP"=>Preferences.T("Без MSK2 и MSK2X"),"MSK1"=>Preferences.T("Только MSK1"),
                "DUEL"=>Preferences.T("MSK1 и MSK2-6"),"ONE"=>oneName,"GROUP"=>Preferences.T("Группа ")+oneGroup,
                _=>Preferences.T("Весь каталог")});
            string mode=Preferences.T(rounds switch{30=>"быстрый",100=>"расширенный",200=>"подробный",500=>"долгий",_=>"обычный"});
            next.B("Mode").Content=$"{rounds}   ·   {mode}   ▾";
            if(Current!=null){
                var row=next.Table.Items.OfType<Entry>().FirstOrDefault(r=>r.Value.Name==Current.Value.Name);
                if(row!=null){next.Table.SelectedItem=row;next.Table.ScrollIntoView(row);next.automatic=automatic;}
            }
            Application.Current.MainWindow=next.Win;
            next.Win.Show();Win.Close();
        };
        Win.Width=Math.Min(Win.Width,SystemParameters.WorkArea.Width-12);
        Win.Height=Math.Min(Win.Height,SystemParameters.WorkArea.Height-12);
        B("WinMin").Click+=(_,_)=>Win.WindowState=WindowState.Minimized;
        B("WinMax").Click+=(_,_)=>Win.WindowState=Win.WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized;
        B("WinClose").Click+=(_,_)=>Win.Close();
        Win.StateChanged+=(_,_)=>B("WinMax").Content=Win.WindowState==WindowState.Maximized?"":"";
        Win.Closing+=(_,e)=>{if(busy){close=true;e.Cancel=true;cts?.Cancel();}};
        Get<Border>("Bar").SizeChanged+=(_,_)=>Fill(progress);
        Chart.SizeChanged+=(_,_)=>Plot();
        Table.SelectionChanged+=(_,_)=>{if(!redrawing){automatic=false;Detail();}};
        B("Start").Click+=async(_,_)=>{if(busy){cts!.Cancel();B("Start").IsEnabled=false;}else await Start();};
        B("Omit").Click+=(_,_)=>{omit=!omit;filter="";automatic=true;Render();};
        B("Slice").Click+=(_,_)=>{slice=!slice;automatic=true;Render();};
        B("Filter").Click+=(_,_)=>{
            var opts=new List<(string,Action)>{(Preferences.T("Все группы"),()=>Pick(""))};
            if(run!=null)foreach(var g in run.Routes.Select(x=>x.Node.Group).Distinct().Order())opts.Add((g,()=>Pick(g)));
            Menu("Filter",opts);
        };
        B("Scope").Click+=(_,_)=>{
            var options=new List<(string,Action)>{
                (Preferences.T("Весь каталог"),()=>Scope("RU",Preferences.T("Весь каталог"))),
                (Preferences.T("Без MSK2 и MSK2X"),()=>Scope("SKIP",Preferences.T("Без MSK2 и MSK2X"))),
                (Preferences.T("Только MSK1"),()=>Scope("MSK1",Preferences.T("Только MSK1"))),
                (Preferences.T("MSK1 и MSK2-6"),()=>Scope("DUEL",Preferences.T("MSK1 и MSK2-6")))};
            if(Current is Entry x)
            {
                options.Add((Preferences.T("Только группа ")+x.Value.Group,()=>{oneGroup=x.Value.Group;Scope("GROUP",Preferences.T("Группа ")+oneGroup);}));
                options.Add((Preferences.T("Только ")+x.Value.Name,()=>{oneName=x.Value.Name;oneGroup=x.Value.Group;Scope("ONE",oneName);}));
            }
            Menu("Scope",options);
        };
        B("Mode").Click+=(_,_)=>{
            var options=new List<(string,Action)>();
            foreach(var (n,t) in new[]{(30,Preferences.T("быстрый")),(60,Preferences.T("обычный")),(100,Preferences.T("расширенный")),(200,Preferences.T("подробный")),(500,Preferences.T("долгий"))})
                options.Add(($"{n}   ·   {t}",()=>{rounds=n;B("Mode").Content=$"{n}   ·   {t}   ▾";Estimate();}));
            Menu("Mode",options);
        };
        B("History").Click+=(_,_)=>{
            try{
                var list=History().Take(24).Select(p=>(TitleOf(p),(Action)(()=>Open(p)))).ToList();
                if(list.Count==0){Notify(Preferences.T("История пока пуста."));return;}
                Menu("History",list);
            }catch(Exception ex){Alert(ex);}
        };
        B("Report").Click+=(_,_)=>Launch(true);
        B("Folder").Click+=(_,_)=>Launch(false);
        B("Copy").Click+=async(_,_)=>{
            if(Current==null)return;
            try{Clipboard.SetText(Current.Value.Name);B("Copy").Content=Preferences.T("Скопировано");await Task.Delay(1400);B("Copy").Content=Preferences.T("Копировать");}
            catch(Exception ex){Alert(ex);}
        };
        B("Leader").Click+=(_,_)=>{automatic=true;Render();if(Current!=null)Table.ScrollIntoView(Current);};
        foreach(string key in new[]{"Rank","NameCol","Median","P95","P99","Jitter","FailPct","Score"})
        {
            headings[key]=B(key).Content.ToString()!.Replace(" ↑","");
            B(key).Click+=(_,_)=>{up=sort!=key||!up;sort=key;Render();if(Table.Items.Count>0)Table.ScrollIntoView(Table.Items[0]);};
        }
        Notify(Preferences.T("Готов к замеру. Каталог узлов обновится при запуске."));
        InitRouting();
        InitWatch();
        Render();Estimate();

        try{
            foreach(var path in History().Take(24))
            {
                try{Load(path);break;}catch{Notify(Preferences.T("Не удалось прочитать последнюю запись. Можно начать новый замер."));}
            }
        }catch(Exception ex){Notify(Preferences.TranslateStatus(ex.Message));}

    }
    void Pick(string g){if(IsSecond(g))omit=false;filter=g;automatic=true;Render();}
    void Scope(string id,string text){scope=id;B("Scope").Content=text+"   ▾";Estimate();}
    Node[] Targets(IEnumerable<Node> nodes)=>nodes.Where(n=>scope switch{
        "SKIP"=>!IsSecond(n.Group),"MSK1"=>n.Group=="MSK1","DUEL"=>n.Group=="MSK1"||n.Name=="MSK2-6",
        "ONE"=>n.Name==oneName&&n.Group==oneGroup,"GROUP"=>n.Group==oneGroup,_=>true}).ToArray();
    void Estimate(int? actual=null)
    {
        int count=actual??(scope switch{"RU"=>54,"SKIP"=>35,"MSK1"=>5,"DUEL"=>6,"ONE"=>1,_=>run?.Routes.Count(x=>x.Node.Group==oneGroup)??1});
        int seconds=Engine.Period(count)*rounds/1000;
        T("Eta").Text=(Preferences.English ? $"≈ {seconds/60}:{seconds%60:00}   ·   {count} nodes" : $"≈ {seconds/60}:{seconds%60:00}   ·   {count} узл.");
        T("Eta").ToolTip=Preferences.T("Ориентир до загрузки каталога. При тайм-аутах замер займёт больше времени.");
    }
    ContextMenu Flyout(string id)
    {
        var menu=new ContextMenu{PlacementTarget=B(id),Placement=PlacementMode.Bottom,MaxHeight=456,Style=(Style)Win.Resources["flyout"]};
        menu.Resources[typeof(ScrollBar)]=Win.Resources[typeof(ScrollBar)];
        return menu;
    }
    void Menu(string id,IEnumerable<(string Text,Action Run)> options)
    {
        var m=Flyout(id);
        foreach(var (label,action) in options){var item=new MenuItem{Style=(Style)Win.Resources["flyItem"],Header=label,Padding=new Thickness(9,5,12,5)};item.Click+=(_,_)=>action();m.Items.Add(item);}
        m.IsOpen=true;
    }
    IEnumerable<string> History()=>Directory.Exists(root)?Directory.EnumerateDirectories(root).OrderByDescending(p=>p,StringComparer.Ordinal).Select(p=>Path.Combine(p,"run.json")).Where(File.Exists):Array.Empty<string>();
    static string TitleOf(string path)=>Path.GetFileName(Path.GetDirectoryName(path))!.Replace("_"," ");
    void Open(string path){try{Load(path);}catch(Exception ex){Alert(ex);}}
    void Load(string path)
    {
        var x=Run.Load(path);
        activeDir=Path.GetDirectoryName(path);
        Set(x);Render();Status();
    }
    void Set(Run x)
    {
        run=x;Win.Dispatcher.InvokeAsync(()=>{if(run?.Start==x.Start)LoadComparisons(x);});filter="";automatic=true;sort="Score";up=true;slice=false;
        if(run.Routes.All(r=>IsSecond(r.Node.Group)))omit=false;
    }
    void Launch(bool report)
    {
        try{
            if(activeDir==null || run==null || busy)return;
            string dir=activeDir;
            string name=Preferences.English?"Report.html":"Отчёт.html";
            string file=Path.Combine(dir,name);
            if(File.Exists(file) && !File.ReadLines(file).Take(4).Any(line=>line.Contains("routescope-score-v2")))
            {
                dir=Path.Combine(dir,"Score-v2");
                file=Path.Combine(dir,name);
            }
            if(!File.Exists(file) || !File.Exists(Path.Combine(dir,Preferences.English?"Probes.csv":"Пробы.csv")))Files.Export(run,dir);
            Process.Start(new ProcessStartInfo(report?file:dir){UseShellExecute=true});
        }catch(Exception ex){Alert(ex);}
    }
    void Status()
    {
        if(run==null)return;
        int n=run.Done;
        var errors=Enumerable.Range(0,n).Count(run.Widespread);
        var desc=busy?Preferences.T("Измерение"):n==run.Rounds?Preferences.T("Готово"):run.Interrupted()?Preferences.T("Остановлено из-за сбоев"):Preferences.T("Неполная серия");
        string tag=string.IsNullOrWhiteSpace(run.Label)?"":run.Label+"   ·   ";
        string alert=errors>0?(Preferences.English ? $"   ·   Rounds with ≥ 50% failures: {errors}" : $"   ·   Раунды с ≥ 50% неудач: {errors}"):"";
        if(n<30)alert+=Preferences.T("   ·   Предварительно");
        if(n>=3 && run.Routes.All(x=>x.Data.TakeLast(3).All(s=>s.Total==null)))alert=Preferences.T("   ·   Три раунда без ответов. Проверьте сеть.");
        T("Status").Foreground=errors>0?Amber:Muted;
        Notify((Preferences.English ? $"{desc}   ·   {run.Start:dd MMM HH:mm}   ·   {tag}{run.Routes.Length} nodes{alert}" : $"{desc}   ·   {run.Start:dd.MM HH:mm}   ·   {tag}{run.Routes.Length} узл.{alert}"));
        double sec=n>0?(DateTimeOffset.Now-run.Start).TotalSeconds/n:0;
        T("Counter").Text=(busy?$"≈ {TimeSpan.FromSeconds(Math.Max(0,sec*(run.Rounds-n))):mm\\:ss}   ·   ":"")+(Preferences.English ? $"{n} / {run.Rounds} rounds" : $"{n} / {run.Rounds} раундов");
        Fill((double)n/run.Rounds);
    }
    async Task Start()
    {
        cts=new CancellationTokenSource();var token=cts.Token;
        var prev=run;var prevDir=activeDir;
        string label=Get<TextBox>("LabelBox").Text.Trim();
        foreach(var id in new[]{"Settings","Scope","Mode","History","Folder","Report","RouteButton"})B(id).IsEnabled=false;
        Get<TextBox>("LabelBox").IsEnabled=false;
        B("Start").Content=Preferences.T("Остановить");B("Start").Background=Amber;
        Notify(Preferences.T("Получаю список туннелей…"));Fill(0);T("Counter").Text="";
        string? failure=null;
        try{
            var (src,nodes)=await Catalog.Get(token);
            var targets=Targets(nodes);
            if(targets.Length==0)throw new InvalidDataException(Preferences.T("Этих узлов больше нет в каталоге."));
            Estimate(targets.Length);
            var x=new Run(DateTimeOffset.Now,src,rounds,label,targets.Select(n=>new Route(n,new())).ToArray());
            string tag=new string(label.Where(c=>char.IsLetterOrDigit(c)||c=='-'||c==' ').Take(32).ToArray()).Trim();
            string dir=Path.Combine(root,x.Start.ToString("yyyy-MM-dd_HH-mm-ss-fff")+(tag==""?"":"_"+tag));
            Directory.CreateDirectory(dir);
            activeDir=dir;Set(x with {Routes=x.Routes.Select(a=>new Route(a.Node,new())).ToArray()});
            Render();Notify(Preferences.T("Первый раунд   ·   ")+targets.Length+Preferences.T(" узл."));
            // Keep UI and data snapshots on the dispatcher. Only the worker mutates the live series.
            await Task.Run(()=>Engine.Measure(x,Path.Combine(dir,"run.json"),r=>{
                var snapshot=r with {Routes=r.Routes.Select(a=>new Route(a.Node,new List<Sample>(a.Data))).ToArray()};
                Win.Dispatcher.Invoke(()=>{run=snapshot;Render();Status();});
            },token));
            if(x.Done>0){run=x;await Task.Run(()=>Files.Export(x,dir));}
            else{run=prev;activeDir=prevDir;failure=Preferences.T("Замер отменён до завершения первого раунда.");}
        }
        catch(OperationCanceledException){run=prev;activeDir=prevDir;failure=Preferences.T("Измерение отменено.");}
        catch(Exception ex){
            if(run==null||run.Done==0){run=prev;activeDir=prevDir;}
            failure=Preferences.TranslateStatus(ex.Message);if(!close)Alert(ex);
        }
        finally
        {
            cts.Dispose();cts=null;
            foreach(var id in new[]{"Settings","Scope","Mode","Start","RouteButton"})B(id).IsEnabled=true;
            Get<TextBox>("LabelBox").IsEnabled=true;
            B("Start").Content=Preferences.T("Начать замер");B("Start").Background=Mint;
            if(run!=null && run==prev)LoadComparisons(run);
            Render();Status();if(failure!=null)Notify(failure);
            if(close)Win.Close();
        }
    }
    void Render()
    {
        var old=Current?.Value.Name;
        B("Omit").Background=ColorOf(omit?"#494949":"#202020");
        B("Omit").Foreground=omit?Mint:Muted;
        B("Omit").Content=omit?Preferences.T("✓  Без MSK2 и MSK2X"):Preferences.T("Без MSK2 и MSK2X");
        B("Filter").Content=(filter==""?Preferences.T("Все группы"):filter)+"   ▾";
        B("History").IsEnabled=!busy;
        B("Report").IsEnabled=B("Folder").IsEnabled=!busy&&run!=null&&run.Done>0;
        foreach(var p in headings)B(p.Key).Content=p.Value+(p.Key==sort?(up?" ↑":" ↓"):"");
        B("Slice").Visibility=run?.Done>60?Visibility.Visible:Visibility.Collapsed;
        B("Slice").Background=ColorOf(slice?"#494949":"#202020");
        B("Slice").Foreground=slice?Mint:Muted;
        B("Slice").Content=slice?Preferences.T("✓  Первые 60"):Preferences.T("Первые 60");
        var allRows=(run==null||run.Done==0?Array.Empty<Row>():Row.Rank(slice?run.First60():run));
        var warning=T("SeriesWarning");
        warning.Text=Row.SeriesWarning(allRows,Preferences.English);
        var warnVis=warning.Text.Length>0?Visibility.Visible:Visibility.Collapsed;
        warning.Visibility=warnVis;
        Get<Border>("SeriesWarningBox").Visibility=warnVis;
        var list=allRows.Where(r=>(!omit||!IsSecond(r.Group))&&(filter==""||filter==r.Group))
            .Select((r,i)=>new Entry(i+1,r,(Style)Win.Resources["explain"])).ToArray();
        best=list.FirstOrDefault(x=>x.Value.Eligible);
        object? Key(Entry e)=>sort switch{"Rank"=>e.Rank,"NameCol"=>e.Value.Name,"Median"=>e.Value.Median,"P95"=>e.Value.P95,"P99"=>e.Value.P99,"Jitter"=>e.Value.Jitter,"FailPct"=>e.Value.FailPct,_=>e.Value.Score};
        var primary=list.OrderByDescending(x=>x.Value.Eligible).ThenBy(x=>Key(x)==null);
        var sorted=(up?primary.ThenBy(Key):primary.ThenByDescending(Key)).ToArray();
        T("Title").Text=Preferences.T("Рейтинг")+(list.Length>0?"   ·   "+list.Length:"");
        T("Empty").Visibility=list.Length>0?Visibility.Collapsed:Visibility.Visible;
        T("Empty").Text=run==null?Preferences.T("Запустите замер, чтобы сравнить узлы."):run.Done==0?Preferences.T("Ожидаю ответы первого раунда…"):Preferences.T("Нет узлов. Проверьте фильтры.");
        redrawing=true;
        Table.ItemsSource=sorted;
        Table.SelectedItem=(!automatic?list.FirstOrDefault(x=>x.Value.Name==old):null)??best??list.FirstOrDefault();
        redrawing=false;
        Detail();
    }
    void Detail()
    {
        Row? r=Current?.Value;
        bool showLeader=best!=null && Current!=best;
        B("Leader").IsEnabled=showLeader;
        B("Leader").Visibility=showLeader?Visibility.Visible:Visibility.Collapsed;
        B("Copy").IsEnabled=r!=null;
        UpdateComparison(r);
        T("NodeName").Text=r?.Name??"—";
        T("Role").Text=r==null?Preferences.T("ВЫБРАННЫЙ УЗЕЛ"):Current==best?(r.Count<30?Preferences.T("ПРЕДВАРИТЕЛЬНО"):Preferences.T("ЛИДЕР ВЫБОРКИ")):best==null?Preferences.T("НЕТ РЕКОМЕНДАЦИИ"):Preferences.T("ВЫБРАННЫЙ УЗЕЛ");
        T("Info").Text=r==null?Preferences.T("Суммарный RTT, мс"):(Preferences.English ? $"RTT, ms   ·   {r.Good}/{r.Count}" : $"RTT, мс   ·   {r.Good}/{r.Count}")+(r.Status==""?"":"   ·   "+r.Status);
        T("Info").ToolTip=Preferences.T("Для рекомендации требуется ≥ 95% ответов и отсутствие лимита в последней пробе.");
        T("Client").Text=F(r?.Local);T("Server").Text=F(r?.Remote);T("Peak").Text=F(r?.Peak);
        T("Chain").Text=r?.Chain.ToString()??"—";
        T("Extra").Text=r==null?Preferences.T("Лимиты и скачки RTT"):(Preferences.English ? $"Limits: {r.Limits}   ·   Spikes > 10 ms: {r.Spikes}" : $"Лимит: {r.Limits}   ·   Скачки > 10 мс: {r.Spikes}");
        Plot();
    }
    void Plot()
    {
        var c=Chart;c.Children.Clear();double w=c.ActualWidth,h=c.ActualHeight;
        var r=Current?.Value;
        if(w<80||h<24||r==null||r.Good==0)return;
        var d=r.Route.Data;
        double lo=Math.Max(0,Math.Floor(d.Min(a=>a.Total)!.Value)-1),hi=Math.Max(lo+4,Math.Ceiling(r.Peak!.Value)+1);
        double Y(double n)=>8+(h-16)*(hi-n)/(hi-lo);
        double X(int i)=>38+(w-42)*i/Math.Max(1,d.Count-1);
        for(int i=0;i<=(h<86?1:2);i++)
        {
            double n=lo+(hi-lo)*i/(h<86?1:2);double y=Y(n);
            c.Children.Add(new Line{X1=38,X2=w,Y1=y,Y2=y,Stroke=ColorOf("#424242")});
            var t=new TextBlock{Text=n.ToString("0.#"),FontSize=11,Foreground=Muted};
            Canvas.SetTop(t,y-8);c.Children.Add(t);
        }
        c.Children.Add(new Line{X1=38,X2=w,Y1=Y(r.Median!.Value),Y2=Y(r.Median.Value),Stroke=ColorOf("#ABABAB"),StrokeDashArray=new DoubleCollection{4,4}});
        Polyline? line=null;
        for(int i=0;i<d.Count;i++)
        {
            double x=X(i);
            if(d[i].Total is double value)
            {
                if(line==null){line=new Polyline{Stroke=Mint,StrokeThickness=1.5,StrokeLineJoin=PenLineJoin.Round};c.Children.Add(line);}
                line.Points.Add(new Point(x,Y(value)));
                if(d.Count<20||((i==0||!d[i-1].Total.HasValue)&&(i==d.Count-1||!d[i+1].Total.HasValue))){
                    var dot=new Ellipse{Width=4,Height=4,Fill=Mint};Canvas.SetLeft(dot,x-2);Canvas.SetTop(dot,Y(value)-2);c.Children.Add(dot);}
            }
            else{line=null;c.Children.Add(new Line{X1=x,X2=x,Y1=h-16,Y2=h-8,Stroke=Amber,StrokeThickness=2});}
        }
        c.ToolTip=Preferences.T("По горизонтали — раунды. Пунктир — медиана RTT. Метки внизу — неудачные пробы. Подробности есть в отчёте.");
    }
    public void Preview(string path,int w,int h)
    {
        var grid=(FrameworkElement)Win.Content;
        Win.Width=w;Win.Height=h;
        grid.Measure(new Size(w,h));grid.Arrange(new Rect(0,0,w,h));grid.UpdateLayout();
        var bitmap=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
        var background=new DrawingVisual();
        using(var dc=background.RenderOpen())dc.DrawRectangle(Win.Background,null,new Rect(0,0,w,h));
        bitmap.Render(background);bitmap.Render(grid);
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var os=File.Create(path);encoder.Save(os);
    }
}
