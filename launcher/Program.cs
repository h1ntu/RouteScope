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
        if(args[0]=="--plan")
        {
            // Diagnostic mode for tests: compute the launch variables without starting anything.
            return Plan(args);
        }
        if(!OwnsInstallation(out string error))return Fail(error);
        return Run(args);
    }

    static int Plan(string[] args)
    {
        string? outPath=Environment.GetEnvironmentVariable("TUNNEL_LAB_PLAN_OUT");
        try
        {
            var cfgPath=Environment.GetEnvironmentVariable("TUNNEL_LAB_CONFIG") ?? LauncherPaths.ConfigPath;
            var config=LauncherConfigCodec.TryLoad(cfgPath) ?? new LauncherConfig();
            string target=args.Length>1?args[1]:"";
            string[] original=args.Skip(2).ToArray();
            using var cts=new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var decision=RoutePlanner.Decide(config,target,original,cts.Token,null).GetAwaiter().GetResult();
            var sb=new System.Text.StringBuilder();
            sb.Append('{');
            Append(sb,"platform",Json.Str(decision.Platform));
            Append(sb,"mode",Json.Str(decision.Mode));
            Append(sb,"source",Json.Str(decision.Source));
            Append(sb,"node",decision.Node==null?"null":Json.Str(decision.Node.Name));
            Append(sb,"address",decision.Node==null?"null":Json.Str(decision.Node.Address));
            Append(sb,"note",Json.Str(decision.Note));
            sb.Append("\"args\":[");
            for(int i=0;i<decision.FinalArgs.Length;i++)
            {
                if(i>0)sb.Append(',');
                sb.Append(Json.Str(decision.FinalArgs[i]));
            }
            sb.Append("]}");
            string output=sb.ToString();
            if(outPath!=null)File.WriteAllText(outPath,output); else Console.WriteLine(output);
            return 0;
        }
        catch(Exception e)
        {
            if(outPath!=null)
            {
                try{File.WriteAllText(outPath,"{\"error\":"+Json.Str(e.Message+" | "+e.GetType().Name)+"}");}
                catch(IOException){}
            }
            return 7;
        }
    }

    static class Json
    {
        public static string Str(string? value)
        {
            if(value==null)return "null";
            var sb=new System.Text.StringBuilder(value.Length+2);
            sb.Append('"');
            foreach(char c in value)
            {
                switch(c)
                {
                    case '"':sb.Append("\\\"");break;
                    case '\\':sb.Append("\\\\");break;
                    case '\n':sb.Append("\\n");break;
                    case '\r':sb.Append("\\r");break;
                    case '\t':sb.Append("\\t");break;
                    default:
                        if(c<0x20)sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
            return sb.ToString();
        }
    }

    static void Append(System.Text.StringBuilder sb,string key,string jsonValue)
        =>sb.Append('"').Append(key).Append("\":").Append(jsonValue).Append(',');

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
