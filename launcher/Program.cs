using System.Diagnostics;
using TunnelLab;

namespace TunnelLabLauncher;

// Launch component invoked by the Windows IFEO Debugger entry for start_protected_game.exe.
// It only starts the game bootstrapper from its installed location when Tunnel Lab owns the
// IFEO entry; it never modifies system settings itself.
internal static class Program
{
    const string AppTitle="Tunnel Lab · запуск игры";
    const string MutexName=@"Local\TunnelLabLauncher";

    [STAThread]
    private static int Main(string[] args)
    {
        if(args.Length==0)return Fail("Компонент запуска открывается автоматически при старте игры.");
        // Retired internal diagnostic: no configuration reads, file output or network.
        if(args[0]=="--plan")return 2;
        if(!OwnsInstallation(out string error))return Fail(error);
        return Run(args);
    }

    static bool OwnsInstallation(out string error)
    {
        error="";
        try
        {
            string? path=Environment.ProcessPath;
            if(string.IsNullOrEmpty(path)){error="Не удалось определить путь компонента запуска.";return false;}
            string self=Path.GetFullPath(path);
            string expected=Path.GetFullPath(LauncherPaths.HelperPath);
            if(!string.Equals(self,expected,StringComparison.OrdinalIgnoreCase))
            {
                error="Компонент запуска должен работать из папки установки:\n"+expected;
                return false;
            }
            var info=Ifeo.Read();
            if(info.State!=IfeoState.Ours)
            {
                error=info.State==IfeoState.Foreign
                    ?"Ключ IFEO принадлежит другой программе. Запуск остановлен.\n"+info.Detail
                    :"Tunnel Lab не установлен как обработчик запуска игры.";
                return false;
            }
            return true;
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            error="Не удалось проверить установку компонента: "+e.Message;
            return false;
        }
    }

    static int Run(string[] args)
    {
        if(!Path.IsPathFullyQualified(args[0]) ||
           !string.Equals(Path.GetFileName(args[0]),Ifeo.TargetExe,StringComparison.OrdinalIgnoreCase))
            return Fail("Некорректный вызов компонента запуска: ожидается путь к "+Ifeo.TargetExe+".");
        string target=Path.GetFullPath(args[0]);
        string[] original=args.Skip(1).ToArray();
        if(!File.Exists(target))return Fail("Исполняемый файл игры не найден:\n"+target);

        var config=LauncherConfigCodec.TryLoad(LauncherPaths.ConfigPath) ?? new LauncherConfig();
        string platform=RoutePlanner.PlatformFor(config,target);
        LaunchDecision decision;
        // Serialize route resolution only; do not hold the mutex while the game is running.
        using(var mutex=new Mutex(false,MutexName))
        {
            bool owned=false;
            try
            {
                try{owned=mutex.WaitOne(TimeSpan.FromSeconds(20));}
                catch(AbandonedMutexException){owned=true;}
                if(!owned)
                    return Fail("Компонент запуска уже выполняет выбор маршрута. Повторите запуск игры через несколько секунд.");
                try
                {
                    using var cts=new CancellationTokenSource(TimeSpan.FromSeconds(25));
                    decision=RoutePlanner.Decide(config,target,original,cts.Token,null).GetAwaiter().GetResult();
                }
                catch(Exception e)
                {
                    decision=new LaunchDecision(platform,"off",null,"off",original,"Ошибка выбора маршрута: "+e.Message);
                }
            }
            finally
            {
                if(owned)try{mutex.ReleaseMutex();}catch(ApplicationException){}
            }
        }

        var record=new LaunchRecord
        {
            At=DateTimeOffset.Now,Target=target,Platform=platform,Mode=decision.Mode,
            NodeName=decision.Node?.Name,NodeGroup=decision.Node?.Group,Address=decision.Node?.Address,
            Region=config.For(platform=="EXBO").Region,Source=decision.Source,Note=decision.Note,
            Pid=Environment.ProcessId,Median=decision.Median,P90=decision.P90,Good=decision.Good,Probes=decision.Probes
        };
        LaunchLog.Append(record);

        try
        {
            int result=NativeLaunch.RunTarget(target,decision.FinalArgs,true,out uint exit);
            return result==0?(int)exit:1;
        }
        catch(Exception e)
        {
            record.Note=((record.Note??"")+" | Ошибка запуска: "+e.Message).Trim();
            LaunchLog.Append(record);
            return Fail("Не удалось запустить игру:\n"+e.Message);
        }
    }

    static int Fail(string message)
    {
        try{MessageBoxW(0,message,AppTitle,0x10);}catch(Exception e) when(e is DllNotFoundException or EntryPointNotFoundException){}
        return 1;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
    static extern int MessageBoxW(nint hWnd,string text,string caption,uint type);
}
