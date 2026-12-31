using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.IO;
using System.Diagnostics;
using Microsoft.Win32;

namespace TunnelLab;

public static class RouteAdmin
{
    public static LauncherConfig LoadOrDefault(string path)
    {
        try{return LauncherConfigCodec.Load(path);}
        catch(Exception e) when(e is IOException or InvalidDataException or UnauthorizedAccessException){return new();}
    }
    public static void Save(string path,LauncherConfig cfg)=>LauncherConfigCodec.Save(path,cfg);
}

internal sealed record RouteComponentState(IfeoInfo Registration,ComponentStatus Status,int LegacyRuleCount);

public sealed partial class Dashboard
{
    bool steam=true;
    LauncherConfig config=new();
    string configPath="";
    Func<string,LauncherConfig> loadConfig=RouteAdmin.LoadOrDefault;
    Action<LauncherConfig> saveConfig=cfg=>{};
    Func<string,Task<(int Code,string Output)>> runAdmin=AdminRunner.Run;
    readonly Func<RouteComponentState> readRouteComponent;
    string pendingMode="manual";
    RouteCandidate? pendingNode;
    bool switching,applying,closeAfterApply;
    Grid Sheet=>Get<Grid>("Sheet");

    static RouteComponentState ReadRouteComponent() =>
        new(Ifeo.Read(),ComponentInstaller.Status(null,null,HelperSource.TryReadEmbedded()),
            ComponentInstaller.CountLegacyFirewallRules());

    Row? PendingMetrics => pendingNode==null?null:run?.Routes.FirstOrDefault(r=>SameNode(r.Node,pendingNode)) is Route route
        ?new Row(slice?new Route(route.Node,route.Data.Take(60).ToList()):route):null;
    static bool SameNode(Node a,RouteCandidate b)=>a.Name==b.Name&&a.Group==b.Group&&a.Address==b.Address;

    void Explain(FrameworkElement el,string heading,string body)
    {
        el.ToolTip=new ToolTip{Style=(Style)Win.Resources["explain"],Tag=heading,Content=body};
        ToolTipService.SetInitialShowDelay(el,240);
        ToolTipService.SetShowDuration(el,30000);
        ToolTipService.SetShowOnDisabled(el,true);
    }

    void InitRouting()
    {
        foreach(var (id,title) in new Dictionary<string,string>{
            ["Rank"]=Preferences.T("Место в рейтинге"),["NameCol"]=Preferences.T("Узел"),["Median"]=Preferences.T("Медиана · мс"),["P95"]=Preferences.T("P95 · мс"),
            ["P99"]=Preferences.T("P99 · мс"),["Jitter"]=Preferences.T("Джиттер · мс"),["FailPct"]=Preferences.T("Неудачные пробы"),["Score"]=Preferences.T("Балл · меньше лучше"),
            ["Extra"]=Preferences.T("Лимиты и скачки"),["Scope"]=Preferences.T("Что проверять"),["Mode"]=Preferences.T("Количество проб"),["Omit"]=Preferences.T("Исключение групп"),
            ["Slice"]=Preferences.T("Первые 60 раундов"),["Filter"]=Preferences.T("Фильтр по группе"),["History"]=Preferences.T("История"),["Leader"]=Preferences.T("К лидеру"),
            ["RouteButton"]=Preferences.T("Выбор маршрута"),["Copy"]=Preferences.T("Копирование"),["NodeName"]=Preferences.T("Выбранный узел"),["Start"]=Preferences.T("Замер"),["Counter"]=Preferences.T("Ход измерения"),
            ["Client"]=Preferences.T("ПК → туннель · мс"),["Server"]=Preferences.T("До backend · мс"),["Peak"]=Preferences.T("Максимум · мс"),["Chain"]=Preferences.T("Неудач подряд")})
        {
            var el=Get<FrameworkElement>(id);
            if(id is "Client" or "Server" or "Peak" or "Chain")el=(FrameworkElement)el.Parent;
            Explain(el,title,Help.Tips[id switch{"NameCol"=>"Name","Rank"=>"rank",_=>id}]);
        }
        B("RouteButton").Click+=(_,_)=>OpenSheet();
        B("SheetClose").Click+=(_,_)=>CloseSheet();
        B("Steam").Click+=(_,_)=>{SwitchPlatform(true);};
        B("Exbo").Click+=(_,_)=>{SwitchPlatform(false);};
        B("AutoPool").Click+=async(_,_)=>await ShowCatalog(true);
        B("ChooseNode").Click+=async(_,_)=>await ShowCatalog();
        B("PickGame").Click+=(_,_)=>PickFolder();
        B("Verify").Click+=(_,_)=>VerifyConnection();
        B("InstallComponent").Click+=async(_,_)=>await InstallComponent();
        B("RemoveComponent").Click+=async(_,_)=>await RemoveComponent();
        B("ApplyRoute").Click+=async(_,_)=>await ActivateRoute();
        B("ModeManual").Click+=(_,_)=>{pendingMode="manual";SyncDraft();dirty=true;RefreshRoute();};
        B("ModeAuto").Click+=(_,_)=>{pendingMode="auto";SyncDraft();dirty=true;RefreshRoute();};
        B("ModeOff").Click+=(_,_)=>{pendingMode="off";SyncDraft();dirty=true;RefreshRoute();};
        B("UseMeasurement").Click+=(_,_)=>UseOpenMeasurement();
        B("ExcludeSecond").Click+=(_,_)=>{
            var p=ActivePending();
            var groups=RoutePlanner.ExcludedGroups(p);
            if(groups.Contains("MSK2") && groups.Contains("MSK2X"))
            {
                groups.Remove("MSK2");
                groups.Remove("MSK2X");
            }
            else
            {
                groups.Add("MSK2");
                groups.Add("MSK2X");
            }
            p.ExcludedGroups=groups.ToList();
            dirty=true;RefreshRoute();
        };

        Win.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape&&Sheet.Visibility==Visibility.Visible){CloseSheet();e.Handled=true;}};
        Win.Closing+=(_,e)=>{
            if(!switching)return;
            e.Cancel=true;
            if(applying){closeAfterApply=true;SheetText(Preferences.T("Завершаю применение. Окно закроется после сохранения."));}
        };
        Win.Activated+=(_,_)=>{if(!switching&&(Sheet.Visibility!=Visibility.Visible)&&!dirty)RefreshRoute();};
    }
    bool dirty;

    void LoadDraft(bool platform)
    {
        var profile=config.For(platform)??new LauncherProfile();
        pendingMode=profile.Mode;
        pendingNode=ConfigNode(profile);
        if(pendingNode==null && Current!=null && pendingMode!="off")
            pendingNode=LauncherConfigCodec.Normalize(new RouteCandidate(Current.Value.Group,Current.Value.Name,Current.Value.Route.Node.Address));
    }

    void SyncDraft()
    {
        var p=ActivePending();
        p.Mode=pendingMode;
        p.Node=pendingNode==null?null:new RouteCandidate(pendingNode.Group,pendingNode.Name,pendingNode.Address);
        p.Expected=pendingMode=="manual"?pendingNode?.Address:null;
    }

    void SwitchPlatform(bool next)
    {
        if(steam==next)return;
        SyncDraft();
        steam=next;
        LoadDraft(steam);
        AutoFillGame();
        RefreshRoute();
    }

    public void OpenSheet()
    {
        if(busy)return;
        dirty=false;
        config=loadConfig(configPath) ?? new();
        LoadDraft(steam);
        AutoFillGame();
        Get<Grid>("MainGrid").IsEnabled=false;
        Sheet.Visibility=Visibility.Visible;
        RefreshRoute();
        B("SheetClose").Focus();
    }

    void AutoFillGame()
    {
        try
        {
            var p=ActivePending();
            if(string.IsNullOrWhiteSpace(p.Game) || !File.Exists(Path.Combine(p.Game,Ifeo.TargetExe)))
            {
                var found=GameLocator.Detect(steam);
                if(found!=null && !string.IsNullOrWhiteSpace(found)){p.Game=found;dirty=true;}
            }
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException){}
    }

    void CloseSheet()
    {
        if(switching)return;
        Sheet.Visibility=Visibility.Collapsed;
        Get<Grid>("MainGrid").IsEnabled=true;
        dirty=false;
        config=loadConfig(configPath) ?? config;
        LoadDraft(steam);
        RefreshRoute();
        B("RouteButton").Focus();
    }

    void SheetText(string message,bool warn=false)
    {
        message=Preferences.TranslateStatus(message);
        T("SheetMessage").Text=message;
        T("SheetMessage").ToolTip=message;
        T("SheetMessage").Foreground=warn?Amber:Muted;
    }

    async Task ShowCatalog(bool poolMode=false)
    {
        if(switching)return;
        switching=true;Sheet.IsEnabled=false;
        SheetText(Preferences.T("Получаю список узлов…"));
        try
        {
            var (_,nodes)=await Catalog.Get();
            Sheet.IsEnabled=true;
            var menu=Flyout(poolMode?"AutoPool":"ChooseNode");
            var profile=ActivePending();
            var pool=profile.Pool;
            void UpdatePool()
            {
                pendingMode="auto";SyncDraft();dirty=true;RefreshRoute();
                SheetText(pool.Count==0?(Preferences.English?"Automatic shortlist restored.":"Список снова формируется автоматически."):
                    (Preferences.English?"Selected: ":"Выбрано: ")+string.Join(", ",pool.Select(x=>x.Name)));
            }
            if(poolMode)
            {
                var clear=new MenuItem{Style=(Style)Win.Resources["flyItem"],Header=Preferences.English?"Reset to automatic":"Сбросить список"};
                clear.Click+=(_,_)=>{pool.Clear();UpdatePool();};
                menu.Items.Add(clear);
            }
            foreach(var group in nodes.GroupBy(x=>x.Group))
            {
                var parent=new MenuItem{Style=(Style)Win.Resources["flyItem"],IsChecked=poolMode?pool.Any(x=>x.Group==group.Key):group.Key==pendingNode?.Group,Header=group.Key+"   ·   "+group.Count()};
                foreach(var node in group)
                {
                    var candidate=RouteCandidate.From(node)!;
                    var item=new MenuItem{Style=(Style)Win.Resources["flyItem"],Header=node.Name,IsChecked=LauncherConfigCodec.Normalize(pendingNode)==candidate};
                    Explain(item,node.Name,node.Address);
                    if(poolMode)
                    {
                        item.IsChecked=pool.Any(x=>x.Address==node.Address);
                        item.StaysOpenOnClick=true;
                        item.IsEnabled=item.IsChecked || !profile.ExcludedGroups.Contains(group.Key,StringComparer.OrdinalIgnoreCase);
                        item.Click+=(_,_)=>{
                            if(pool.RemoveAll(x=>x.Address==node.Address)==0)
                            {
                                if(pool.Count>=RoutePlanner.AutoCandidateLimit){SheetText(Preferences.English?"Select up to 12 nodes.":"Можно выбрать до 12 узлов.",true);return;}
                                pool.Add(candidate);
                            }
                            item.IsChecked=pool.Any(x=>x.Address==node.Address);
                            parent.IsChecked=pool.Any(x=>x.Group==group.Key);
                            item.IsEnabled=item.IsChecked || !profile.ExcludedGroups.Contains(group.Key,StringComparer.OrdinalIgnoreCase);
                            UpdatePool();
                        };
                    }
                    else item.Click+=(_,_)=>{pendingNode=candidate;SyncDraft();dirty=true;RefreshRoute();};
                    parent.Items.Add(item);
                }
                menu.Items.Add(parent);
            }
            menu.IsOpen=true;
            if(poolMode)SheetText(Preferences.English?"Select up to 12 nodes, then click Apply route.":"Отметь до 12 узлов и нажми «Применить маршрут».");
            else SheetText(Preferences.T("Выбери узел. Затем нажми «Сохранить и применить»."));
        }
        catch(Exception ex){SheetText(ex.Message,true);}
        finally{switching=false;Sheet.IsEnabled=true;}
    }

    string Platform=>steam?"Steam":"EXBO";

    static RouteCandidate? ConfigNode(LauncherProfile p)=>LauncherConfigCodec.Normalize(p.Node);

    LauncherProfile ActivePending()
    {
        var p=config.For(steam);
        if(p==null){p=new();if(steam)config.Steam=p;else config.Exbo=p;}
        return p;
    }

    void PickFolder()
    {
        try
        {
            var p=ActivePending();
            var dlg=new OpenFolderDialog{Title=Preferences.T("Папка с start_protected_game.exe и logs")};
            if(string.IsNullOrWhiteSpace(p.Game) && Directory.Exists(@"D:\stalcraft") && !steam) dlg.InitialDirectory=@"D:\stalcraft";
            if(dlg.ShowDialog(Win)!=true)return;
            if(!File.Exists(Path.Combine(dlg.FolderName,"start_protected_game.exe")))
            {
                SheetText(Preferences.T("В выбранной папке нет start_protected_game.exe."),true);
                return;
            }
            p.Game=Path.GetFullPath(dlg.FolderName);
            dirty=true;RefreshRoute();
            SheetText(Preferences.T("Папка игры выбрана для профиля ")+Platform+Preferences.T(". Не забудь сохранить."));
        }
        catch(Exception e){SheetText(e.Message,true);}
    }

    void VerifyConnection()
    {
        try
        {
            var p=ActivePending();
            string? rows=p.CatalogRows;
            if(string.IsNullOrWhiteSpace(rows) && config.Measured.Count>0)
                rows=System.Text.Json.JsonSerializer.Serialize(config.Measured.Select(x=>new Node(x.Group,x.Name,x.Address)).ToArray());
            var verification=GameLogCheck.Verify(p,Platform,LaunchLog.Last(Platform),rows);
            string prefix="";
            if(verification.Launch is LaunchRecord log)
            {
                string node=log.NodeName??Preferences.T("(без узла)");
                prefix=(Preferences.English ? $"Launch: {log.At:dd MMM HH:mm:ss}   ·   {log.Platform}   ·   {node}   ·   " : $"Запуск через компонент: {log.At:dd.MM HH:mm:ss}   ·   {log.Platform}   ·   {node}   ·   ")+
                    (log.Mode=="off"?Preferences.T("выключен"):log.Mode=="auto"?Preferences.T("автовыбор"):Preferences.T("ручной"))+"   ·   "+log.Source+
                    (log.Median.HasValue?(Preferences.English ? $"   ·   median {log.Median:0.0} ms, P90 {log.P90:0.0} ms" : $"   ·   медиана {log.Median:0.0} мс, P90 {log.P90:0.0} мс"):$"   ·   {log.Note}")+"\n";
            }
            SheetText(verification.Summary+(prefix.Length>0?"\n"+prefix.TrimEnd():""),verification.Warning);
        }
        catch(Exception e){SheetText(e.Message,true);}
    }

    async Task InstallComponent()
    {
        if(switching)return;
        switching=true;applying=true;closeAfterApply=false;Sheet.IsEnabled=false;
        try
        {
            SavePending(silent:true);
            SheetText(Preferences.T("Установка компонента запуска. Подтверди запрос прав администратора…"));
            var (code,output)=await runAdmin("install");
            if(code==3){SheetText(output);return;}
            if(code!=0){SheetText(Preferences.T("Ошибка установки: ")+output,true);return;}
            RefreshRoute();
            SheetText((output.Length>0?output+"\n":"")+Preferences.T("Теперь выбери узел или автовыбор, нажми «Сохранить и применить» и запускай игру обычным способом."));
        }
        catch(Exception e){SheetText(e.Message,true);}
        finally
        {
            bool close=applying&&closeAfterApply;
            switching=false;applying=false;closeAfterApply=false;Sheet.IsEnabled=true;
            if(close)Win.Close();
        }
    }

    async Task RemoveComponent()
    {
        if(switching)return;
        switching=true;Sheet.IsEnabled=false;
        try
        {
            var answer=MessageBox.Show(Win,Preferences.T("Удалить компонент запуска RouteScope? Игра перестанет получать выбранный маршрут при старте."),
                "RouteScope",MessageBoxButton.YesNo,MessageBoxImage.Question);
            if(answer!=MessageBoxResult.Yes)return;
            SheetText(Preferences.T("Удаление компонента запуска…"));
            var (code,output)=await runAdmin("uninstall");
            if(code==3){SheetText(output);return;}
            if(code!=0){SheetText(Preferences.T("Ошибка удаления: ")+output,true);return;}
            RefreshRoute();
            SheetText(output.Length>0?output:Preferences.T("Компонент удалён. Игра запускается без переопределения."));
        }
        catch(Exception e){SheetText(e.Message,true);}
        finally{switching=false;Sheet.IsEnabled=true;}
    }

    void SavePending(bool silent=false)
    {
        SyncDraft();
        var p=ActivePending();
        if(run!=null && run.Done>0) p.CatalogRows=System.Text.Json.JsonSerializer.Serialize(run.Routes.Select(r=>r.Node).ToArray());
        p.Started=DateTimeOffset.Now;
        if(string.IsNullOrEmpty(p.Region))p.Region="ru";
        saveConfig(config);
        config=loadConfig(configPath) ?? config;
        LoadDraft(steam);
        dirty=false;
        RefreshRoute();
        if(!silent && pendingMode=="off")SheetText(Preferences.T("Режим «Выкл»: игра запустится без переопределения RouteScope."));
        else if(!silent && pendingMode=="manual" && (pendingNode==null))
            SheetText(Preferences.T("Режим «Ручной узел» без узла: при запуске игра выберет туннель сама."),true);
        else if(!silent)SheetText(Preferences.T("Сохранено для ")+Platform+Preferences.T(". Маршрут применится при следующем запуске игры."));
    }

    void UseOpenMeasurement()
    {
        if(run==null || run.Done==0)return;
        var rows=Row.Rank(run);
        var eligible=rows.Where(r=>r.Eligible).ToArray();
        var list=eligible.Length>0?eligible:rows.Where(r=>r.Good>0);
        var candidates=list.Select(r=>RouteCandidate.From(r.Route.Node)).OfType<RouteCandidate>().ToList();
        if(candidates.Count==0)
        {
            SheetText(Preferences.English?"This measurement has no usable nodes.":"В этом замере нет узлов с ответами.",true);
            return;
        }
        config.Measured=candidates;
        config.MeasuredAt=run.Start;
        config.RunLabel=run.Label;
        dirty=true;
        RefreshRoute();
        SheetText(Preferences.English?
            "Measurement selected for both profiles. Click Apply route to confirm.":
            "Замер выбран для обоих профилей. Нажми «Применить маршрут».");
    }

    async Task ActivateRoute()
    {
        if(switching)return;
        switching=true;applying=true;closeAfterApply=false;Sheet.IsEnabled=false;
        try
        {
            SavePending(silent:true);
            var component=readRouteComponent();
            if(component.Registration.State==IfeoState.Foreign)
            {
                SheetText(Preferences.T("Компонент не установлен: ")+(component.Registration.Detail??Preferences.T("ключ IFEO занят другой программой."))+
                    Preferences.T(" Удали сторонний переключатель (например, Stalzone Tunnel Switcher: cli.exe → Удалить) и повтори."),true);
                return;
            }
            if(!component.Status.Installed)
            {
                SheetText(Preferences.T("Установка компонента запуска. Подтверди запрос прав администратора…"));
                var (code,output)=await runAdmin("install");
                if(code==3){SheetText(output);return;}
                if(code!=0){SheetText(Preferences.T("Ошибка установки: ")+output,true);return;}
            }
            RefreshRoute();
            SheetText(Preferences.T("Готово. Закрой RouteScope и запускай игру обычным способом из ")+Platform+Preferences.T(". После входа нажми «Проверить подключение»."));
        }
        catch(Exception e){SheetText(e.Message,true);}
        finally
        {
            bool close=applying&&closeAfterApply;
            switching=false;applying=false;closeAfterApply=false;Sheet.IsEnabled=true;
            if(close)Win.Close();
        }
    }

    void RefreshRoute()
    {
        try
        {
            // Keep the draft edits while the route sheet is open; reload only when not editing.
            if(Sheet.Visibility!=Visibility.Visible)
            {
                config=loadConfig(configPath) ?? new();
                LoadDraft(steam);
            }
            var style=(string id,bool active)=>{
                B(id).Foreground=active?Mint:Muted;
                B(id).Background=ColorOf(active?"#494949":"#202020");
            };
            B("Steam").Foreground=steam?Mint:Muted;B("Exbo").Foreground=steam?Muted:Mint;
            B("Steam").Background=ColorOf(steam?"#494949":"#202020");B("Exbo").Background=ColorOf(!steam?"#494949":"#202020");
            style("ModeManual",pendingMode=="manual");style("ModeAuto",pendingMode=="auto");style("ModeOff",pendingMode=="off");
            var profile=ActivePending();
            B("AutoPool").Content=(Preferences.English?"My nodes":"Мои узлы")+(profile.Pool.Count>0?" · "+profile.Pool.Count:"")+" ▾";
            B("AutoPool").ToolTip=profile.Pool.Count>0?string.Join(", ",profile.Pool.Select(x=>x.Name)):
                (Preferences.English?"Limit auto selection to specific nodes":"Ограничить автовыбор конкретными узлами");
            var excludedGroups=RoutePlanner.ExcludedGroups(profile);
            bool excluded=excludedGroups.Contains("MSK2") && excludedGroups.Contains("MSK2X");
            B("ExcludeSecond").Foreground=excluded?Mint:Muted;
            B("ExcludeSecond").Background=ColorOf(excluded?"#494949":"#202020");
            B("ExcludeSecond").Content=(excluded?"✓  ":"")+Preferences.T("Без MSK2 и MSK2X в авто");
            string Short(LauncherProfile p)=>p.Mode=="off"?Preferences.T("выкл"):p.Mode=="auto"?(Preferences.T("авто")+(p.ExcludedGroups.Count>0?" (−"+string.Join(",",p.ExcludedGroups)+")":"")):(Preferences.T("ручной: ")+(p.Node?.Name??"—"));
            var component=readRouteComponent();
            string compShort=component.Status.Installed
                ?Preferences.T("компонент установлен")
                :component.Registration.State==IfeoState.Ours
                    ?Preferences.T("требуется переустановка")
                    :Preferences.T("компонент не установлен");
            T("RouteStatus").Text=Preferences.T("Маршрут    ·    Steam / ")+Short(config.Steam)+"     ·     EXBO / "+Short(config.Exbo)+"     ·     "+compShort;

            T("RouteChosen").Text=pendingNode==null?Preferences.T("Выбери узел"):pendingNode.Name+"    ·    "+pendingNode.Address;
            var r=PendingMetrics;
            T("RouteNote").Text=r==null?Preferences.T("Выбор из каталога"):(Preferences.English ? $"{r.Good}/{r.Count} replies   ·   Median {F(r.Median)} ms   ·   P95 {F(r.P95)} ms" : $"{r.Good}/{r.Count} ответов   ·   Медиана {F(r.Median)} мс   ·   P95 {F(r.P95)} мс");
            Get<DockPanel>("ManualNode").Visibility=pendingMode=="manual"?Visibility.Visible:Visibility.Collapsed;
            T("RouteNote").Visibility=Get<DockPanel>("ManualNode").Visibility;
            RenderAutoPreview(profile,excludedGroups);
            var profileGame=profile.Game;
            string modeText=pendingMode=="manual"?Preferences.T("Ручной: ")+(pendingNode?.Name??"—"):pendingMode=="auto"?Preferences.T("Автовыбор"):Preferences.T("Выключен");
            T("RouteSaved").Text=Platform+"   /   "+(string.IsNullOrEmpty(profileGame)?Preferences.T("папка игры не указана"):profileGame)+"   /   "+modeText;
            var status=component.Status;
            T("ComponentStatus").Text=Preferences.TranslateStatus(status.Text);
            T("ComponentStatus").Foreground=status.Installed?Mint:Amber;
            B("InstallComponent").Content=component.Registration.State==IfeoState.Ours && !status.Installed
                ?Preferences.T("Переустановить компонент")
                :Preferences.T("Установить компонент");
            B("InstallComponent").Visibility=status.Installed?Visibility.Collapsed:Visibility.Visible;
            B("RemoveComponent").IsEnabled=status.Installed || component.Registration.State==IfeoState.Ours;

            bool ambiguous=PlatformForcedGeneric(profile);
            T("HelperTitle").Text=Preferences.T("Как это работает");
            T("HelperTitle").Foreground=ambiguous?Amber:Mint;
            T("HelperInfo").Text=ambiguous
                ?(Preferences.English?"Select the game folder for this profile. Unmatched games keep their original arguments.":"Укажи папку игры для этого профиля. При несовпадении пути параметры запуска останутся без изменений.")
                :(Preferences.English?"Manual pins one node. My nodes limits auto selection to up to 12 tunnels. Clear the list to use measurements and the catalog. Changes apply at the next launch.":"Ручной режим закрепляет один узел. В «Мои узлы» отметь до 12 туннелей для автовыбора. Очисти список, чтобы использовать замер и каталог. Настройки применятся при следующем запуске.");
            B("Verify").ToolTip=Preferences.English?"Show the actual connection and the route applied to that launch.":
                "Показать фактическое подключение и маршрут, применённый при этом запуске.";
            B("ApplyRoute").IsEnabled=true;
            int legacy=component.LegacyRuleCount;
            string legacyText=legacy>0?(Preferences.English ? $" Legacy Tunnel Lab filter rules: {legacy}. These are removed during installation." : $" Найдено старых правил фильтра Tunnel Lab: {legacy}. Они удаляются при установке компонента."):"";
            SheetText((ambiguous
                ?(string.IsNullOrEmpty(profileGame)?(Preferences.English?"Game folder required.":"Укажи папку игры.")
                    :Preferences.T("Указанная папка не найдена. Проверь путь или выбери её заново."))
                :Preferences.T("Профиль ")+Platform+": "+profileGame)+legacyText);
        }
        catch(Exception e){SheetText(e.Message,true);}
    }

    void RenderAutoPreview(LauncherProfile profile,HashSet<string> excluded)
    {
        Get<StackPanel>("AutoPreview").Visibility=pendingMode=="auto"?Visibility.Visible:Visibility.Collapsed;
        if(pendingMode!="auto")return;

        bool en=Preferences.English;
        bool custom=profile.Pool.Count>0;
        var nodes=RoutePlanner.AutoCandidates(config,profile);
        var source=config.MeasuredAt?.ToLocalTime().ToString(en?"yyyy-MM-dd HH:mm":"dd.MM.yyyy HH:mm");
        string measurement=config.Measured.Count==0?(en?"No measurement selected":"Замер не выбран"):
            (en?"Measurement":"Замер")+(source is null?"":$" · {source}");
        if(config.Measured.Count>0 && !string.IsNullOrWhiteSpace(config.RunLabel))
            measurement+=" · "+config.RunLabel;
        T("AutoSource").Text=(custom?(en?"My nodes":"Мои узлы"):measurement)
            +(dirty?(en?" · Unapplied":" · Черновик"):"");
        T("AutoSource").ToolTip=T("AutoSource").Text;
        T("AutoCandidates").Text=nodes.Length>0
            ?string.Join(", ",nodes.Select(n=>n.Name))+(custom?"":(en?" · Catalog if none qualify":" · Каталог, если все не пройдут проверку"))
            :custom?(en?"All selected nodes are excluded. The game will choose.":"Все выбранные узлы исключены. Маршрут выберет игра.")
            :(en?"The catalog is fetched at launch.":"Каталог загрузится при запуске.");
        string exclusions=excluded.Count==0?(en?"none":"нет"):string.Join(", ",excluded.Order(StringComparer.OrdinalIgnoreCase));
        T("AutoExcluded").Text=(en?"Excluded groups: ":"Исключённые группы: ")+exclusions;
        B("UseMeasurement").Content=en?"Use open measurement":"Использовать открытый замер";
        B("UseMeasurement").ToolTip=en?"Use the full measurement for both profiles after saving. Custom lists take priority.":
            "После сохранения полный замер будет доступен обоим профилям. «Мои узлы» имеют приоритет.";
        B("UseMeasurement").IsEnabled=run?.Routes.Any(r=>r.Data.Any(s=>s.Total.HasValue))==true;
    }

    static bool PlatformForcedGeneric(LauncherProfile profile)=>string.IsNullOrWhiteSpace(profile.Game);
}
