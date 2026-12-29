using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using TunnelLab;

internal static partial class Checks
{
    static void TraySmoke(string temp)
    {
        var target=new Node("TEST","TEST-A","192.0.2.1:29450");
        var control=new Node("TEST2","TEST-B","192.0.2.2:29450");
        var day=DateTimeOffset.Now.AddHours(-6);
        var dir=Directory.CreateDirectory(Path.Combine(temp,day.ToString("yyyy-MM-dd_HH-mm-ss-fff")));
        new Run(day,"fixture",30,"",[new Route(target,Enumerable.Range(0,30)
            .Select(_=>new Sample(day,5,5,false,"")).ToList())]).Save(Path.Combine(dir.FullName,"run.json"));
        var dashboard=new Dashboard(temp,Path.Combine(temp,"route.json"),_=>new LauncherConfig(),
            _=>throw new Exception("Unexpected elevated action"),()=>new RouteComponentState(
            new IfeoInfo(IfeoState.NotInstalled,null,null,false),new ComponentStatus(false,false,"Fixture"),0));
        var window=dashboard.Win;
        var frame=new DispatcherFrame();
        Exception? error=null;
        window.ShowActivated=false;window.ShowInTaskbar=false;
        window.Dispatcher.InvokeAsync(async ()=>{
            try
            {
                window.Show();
                int round=0;
                bool hidden=false,compared=false,alerted=false,activeLabel=false;
                Task<Sample> Probe(Node node,CancellationToken ct)
                {
                    if(node==target)
                    {
                        round++;
                        activeLabel|=FindControl<Button>(window,"Watch").Content.ToString()!.Contains("●");
                        hidden|=!window.IsVisible;
                        var status=FindControl<TextBlock>(window,"Status").Text;
                        compared|=status.Contains("Стало хуже");
                        alerted|=status.Contains("TEST-B: стабилен");
                        if(round==43)window.Dispatcher.InvokeAsync(window.Close);
                    }
                    double ms=node==target && round>30?70:25;
                    return Task.FromResult(new Sample(DateTimeOffset.Now,ms,0,false,""));
                }
                var pending=new TaskCompletionSource<Node[]>(TaskCreationOptions.RunContinuationsAsynchronously);
                var stale=dashboard.MonitorAsync(target,"Steam",_=>pending.Task,Probe,TimeSpan.FromMilliseconds(10));
                dashboard.StopWatch();
                var active=dashboard.MonitorAsync(target,"Steam",_=>Task.FromResult(new[]{target,control}),Probe,TimeSpan.FromMilliseconds(10));
                pending.SetResult([target,control]);
                await stale;
                await active;
                Check(round>=43,"immediate restart survives stale session cleanup");
                Check(activeLabel && !FindControl<Button>(window,"Watch").Content.ToString()!.Contains("●"),"watch button reflects monitoring and stop");
                Check(hidden,"monitor hides window after registering tray icon");
                Check(compared,"evening warm-up compared to earlier measurement");
                Check(alerted,"live alert reports healthy control during degradation");
                Check(Directory.GetFiles(Path.Combine(temp,"Monitor"),"run.json",SearchOption.AllDirectories).Length==1,
                    "one baseline persisted and watch cancelled on close");
            }
            catch(Exception e){error=e;}
            finally{frame.Continue=false;}
        });
        Dispatcher.PushFrame(frame);
        if(error!=null)throw error;
    }
}
