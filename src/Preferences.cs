using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;

namespace TunnelLab;

public sealed record Preferences(string Language, bool Animation,string? ArtworkId=null,bool CheckOnStartup=false,bool WatchSound=false)
{
    public static Preferences Current {get;private set;}=new("ru",true);
    public static bool English=>Current.Language=="en";
    public static string Storage=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"RouteScope","ui.json");

    static void Use(Preferences value){
        Artwork.Restore(value.ArtworkId);
        Current=value;
        CultureInfo.CurrentCulture=CultureInfo.GetCultureInfo(English?"en-US":"ru-RU");
    }
    public static bool Read(string path){
        try{
            if(!File.Exists(path)||new FileInfo(path).Length>2048)return false;
            var p=JsonSerializer.Deserialize<Preferences>(File.ReadAllBytes(path));
            if(p?.Language is not ("ru" or "en"))return false;
            Use(p);return true;
        }catch(Exception ex) when(ex is JsonException or IOException or UnauthorizedAccessException){return false;}
    }
    public static void Save(string path,Preferences next){
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            File.WriteAllBytes(temp,JsonSerializer.SerializeToUtf8Bytes(next));
            File.Move(temp,path,true);
        }finally{if(File.Exists(temp))File.Delete(temp);}
        Use(next);
    }
    public static string T(string source)=>English && dictionary.Value.TryGetValue(source,out var text)?text:source;
    static readonly Lazy<Dictionary<string,string>> dictionary=new(()=>JsonSerializer.Deserialize<Dictionary<string,string>>(Files.Text("English.json"))!);
    public static string TranslateStatus(string message){
        if(!English)return message;
        var result=T(message);
        foreach(var (key,value) in new (string,string)[]{
            ("Каталог недоступен. Проверьте подключение и повторите попытку.","Catalog unavailable. Check your connection and try again."),
            ("Некорректная серия измерений.","Invalid measurement series."),("Слишком большой файл.","File too large."),
            ("Неизвестный тип туннеля.","Unknown tunnel type."),("Неизвестный формат адреса узла.","Unknown node address format."),
            ("Неверный адрес узла.","Invalid node address."),("Неверный размер каталога.","Invalid catalog size."),
            ("Неизвестный параметр туннеля.","Unknown tunnel parameter."),("Некорректный адрес туннеля.","Invalid tunnel address."),
            ("Ключ IFEO принадлежит другой программе.","Another application owns this IFEO entry."),
            ("Конфликт: ","Conflict: "),("Ключ IFEO занят другой программой.","Another application already uses this IFEO entry."),
            ("Найден Debugger сторонней программы","A third-party debugger is registered"),
            ("Лаунчер и журнал игры","Launcher and game log"),("Переопределение клиента","Client override"),
            ("Замеры RouteScope выполнены по UDP.","RouteScope measurements use UDP."),("Транспорт: ","Transport: "),("не указан в журнале","not recorded"),("нет данных","no data"),("нет записи","no entry"),("нет доступа","access denied"),
            ("ключ не виден","option not visible"),("несколько запусков","multiple launches"),
            ("несколько ключей","multiple options"),("Последнее подключение","Last connection"),
            ("Маршрут отличается. В ","Route mismatch. At "),("игра подключилась к","the game connected to"),
            ("Ожидался","Expected"),("Подключение к","Connected to"),("подтверждено журналом игры","confirmed by the game log"),
            ("Клиент выбрал туннель","Client selected tunnel"),
            ("Клиент выбрал другой адрес. RouteScope передал","The client selected a different address. RouteScope supplied"),
            ("Адрес совпадает с переданным RouteScope.","The address matches the one supplied by RouteScope."),
            ("В журнале нет подтверждения соединения.","The log has no connection confirmation."),
            ("В окне игры этот маршрут отображается как «Override» — это и есть выбранный узел","The game shows this route as Override, the selected node"),
            ("Компонент запуска установлен.","Launch component installed."),("Компонент запуска не установлен.","Launch component not installed."),
            ("Не удалось очистить прежнюю запись IFEO перед переустановкой.","Failed to clear the previous IFEO entry before reinstalling."),
            ("Проверка компонента после установки не пройдена: ","Component verification failed after installation: "),
            ("Не удалось удалить запись IFEO.","Failed to remove the IFEO entry.")
        })result=result.Replace(key,value);
        return result;
    }
    public static string View(){
        var source=Artwork.Theme(Files.Text("View.xaml"));
        if(!English)return source;
        return System.Text.RegularExpressions.Regex.Replace(source,@"(Content|Text|ToolTip)=""([^""]*)""",m=>
            m.Groups[1].Value+"=\""+System.Security.SecurityElement.Escape(T(System.Net.WebUtility.HtmlDecode(m.Groups[2].Value)))+"\"");
    }
    public static Window Dialog(Window? parent,string path){
        var win=(Window)XamlReader.Parse(Artwork.Theme(Files.Text("Preferences.xaml")));
        if(parent!=null){win.Owner=parent;win.WindowStartupLocation=WindowStartupLocation.CenterOwner;}
        bool en=English, motion=Current.Animation;
        var art=Artwork.Current;
        bool check=Current.CheckOnStartup, sound=Current.WatchSound;
        B("WatchSound").Click+=(_,_)=>{sound=!sound;Refresh();};
        if(parent==null)((StackPanel)win.FindName("UpdatesPanel")).Visibility=Visibility.Collapsed;
        B("AutoUpdate").Click+=(_,_)=>{check=!check;Refresh();};
        B("CheckUpdate").Click+=async(_,_)=>{
            B("CheckUpdate").IsEnabled=false;
            B("CheckUpdate").Content=en?"Checking…":"Проверка…";
            try{await Updates.Check(win,en);}
            finally{B("CheckUpdate").IsEnabled=true;Refresh();}
        };
        string? pending=null;
        B("Browse").Click+=(_,_)=>{
            var dlg=new Microsoft.Win32.OpenFileDialog{Filter="GIF|*.gif",CheckFileExists=true};
            if(dlg.ShowDialog(win)!=true)return;
            try{
                var candidate=Artwork.Read(dlg.FileName);
                art=candidate;pending=dlg.FileName;Refresh();
            }catch(Exception){MessageBox.Show(win,en?"Cannot load GIF. Choose a smaller or valid GIF (up to 24 MB).":"Не удалось открыть GIF. Выберите исправный файл меньшего размера (до 24 МБ).","RouteScope");}
        };
        B("Reset").Click+=(_,_)=>{pending=null;art=null;Refresh();};
        Button B(string name)=>(Button)win.FindName(name);
        void Style(string name,bool active){
            B(name).Background=Dashboard.ColorOf(active?"#F3F3F3":"#202020");
            B(name).Foreground=Dashboard.ColorOf(active?"#080808":"#F3F3F3");
        }
        void Refresh(){
            ((TextBlock)win.FindName("UpdateTitle")).Text=(en?"Updates":"Обновления")+" · GitHub · "+Updates.BuildLabel;
            B("AutoUpdate").Content=en?(check?"Startup check: on":"Startup check: off"):(check?"При запуске: вкл":"При запуске: выкл");
            Style("AutoUpdate",check);
            B("WatchSound").Content=en?(sound?"Monitor alert sound: on":"Monitor alert sound: off"):(sound?"Звук предупреждений: вкл":"Звук предупреждений: выкл");
            Style("WatchSound",sound);
            if(B("CheckUpdate").IsEnabled)B("CheckUpdate").Content=en?"Check now":"Проверить сейчас";
            B("Browse").Content=en?"Choose GIF…":"Выбрать GIF…";
            B("Reset").Content=en?"Restore ASCII":"Вернуть ASCII";
            B("Reset").IsEnabled=art!=null;
            B("Reset").Opacity=art==null?.45:1;
            var thumb=(Image)win.FindName("Thumb");
            thumb.Source=art?.Frame(0);
            thumb.Visibility=art==null?Visibility.Collapsed:Visibility.Visible;
            ((TextBlock)win.FindName("ArtLabel")).Text=art==null?(en?"ASCII tunnel":"ASCII-туннель"):(en?"GIF · automatic palette":"GIF · автопалитра");
            Style("Ru",!en);Style("En",en);Style("On",motion);Style("Off",!motion);
            ((TextBlock)win.FindName("TitleText")).Text=parent==null?(en?"Welcome":"Добро пожаловать"):(en?"Settings":"Настройки");
            ((TextBlock)win.FindName("Info")).Text=en?"These preferences can be changed later in Settings.":"Позже выбор можно изменить в настройках.";
            ((TextBlock)win.FindName("Motion")).Text=en?"Background animation":"Анимация фона";
            ((TextBlock)win.FindName("Description")).Text=motion?(en?"Moving ASCII tunnel with cursor distortion.":"Движущийся ASCII-туннель с реакцией на курсор."):(en?"Static background. No cursor effects.":"Статичный фон без реакции на курсор.");
            if(art!=null)((TextBlock)win.FindName("Description")).Text=motion?(en?"Animated GIF without ASCII.":"Анимация GIF без ASCII."):(en?"Still image using the first frame.":"Статичный первый кадр.");
            B("On").Content=en?"On":"Вкл";B("Off").Content=en?"Off":"Выкл";
            B("Cancel").Content=parent==null?(en?"Exit":"Выйти"):(en?"Cancel":"Отмена");
            B("Save").Content=parent==null?(en?"Continue →":"Продолжить →"):(en?"Save":"Сохранить");
        }
        B("Ru").Click+=(_,_)=>{en=false;Refresh();};
        B("En").Click+=(_,_)=>{en=true;Refresh();};
        B("On").Click+=(_,_)=>{motion=true;Refresh();};
        B("Off").Click+=(_,_)=>{motion=false;Refresh();};
        B("Cancel").Click+=(_,_)=>win.DialogResult=false;
        B("Save").Click+=(_,_)=>{
            try{
                if(pending!=null&&art!=null){
                    Directory.CreateDirectory(Path.GetDirectoryName(Storage)!);
                    var bytes=File.ReadAllBytes(pending);
                    if(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes))!=art.Id)throw new IOException("GIF changed");
                    File.WriteAllBytes(Artwork.Local(art.Id),bytes);
                }
                Save(path,new(en?"en":"ru",motion,art?.Id,check,sound));win.DialogResult=true;
            }
            catch(Exception e){MessageBox.Show(win,e.Message,"RouteScope");}
        };
        Refresh();return win;
    }
}
