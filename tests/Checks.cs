using System.Windows;
using System.Windows.Controls;
using TunnelLab;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

internal static class Checks
{
    static int passed;
    static void Check(bool good,string title)
    {
        if(!good)throw new Exception(title);
        Console.WriteLine("OK "+title);passed++;
    }

    static async Task UpdateChecks(string temp)
    {
        byte[] content=Encoding.UTF8.GetBytes("test archive");
        string digest=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(content));
        string name="RouteScope-v3.3.0-win-x64.zip";
        var asset=new { name, size=content.Length,digest="sha256:"+digest,
            browser_download_url="https://github.com/h1ntu/RouteScope/releases/download/v3.3.0/"+name };
        string json=JsonSerializer.Serialize(new{draft=false,prerelease=false,tag_name="v3.3.0",assets=new[]{asset}});
        var release=Updates.Parse(json,new Version(3,2,1))!;
        Check(release.Name==name && Updates.Parse(json,new Version(3,3,0))==null,"stable update only");
        Check(Updates.Parse(json.Replace("false","true"),new Version(1,0))==null,"ignore draft");
        foreach(var bad in new[]{json.Replace("github.com","example.org"),json.Replace("sha256:","md5:")}){
            try{Updates.Parse(bad,new Version(1,0));throw new Exception("accepted wrong release");}
            catch(InvalidDataException){Check(true,"invalid release rejected");}
        }
        var file=Path.Combine(temp,"update.zip");
        await Updates.SaveChecked(new MemoryStream(content),file,release,default);
        Check(File.ReadAllBytes(file).SequenceEqual(content),"verified update saved");
        foreach(var bad in new[]{new byte[content.Length],new byte[1],new byte[content.Length+1]}){
            try{await Updates.SaveChecked(new MemoryStream(bad),file,release,default);throw new Exception("bad bytes accepted");}
            catch(InvalidDataException){Check(File.ReadAllBytes(file).SequenceEqual(content)&&!Directory.EnumerateFiles(temp,"*.part").Any(),"failed download preserves previous ZIP");}
        }
    }

    static void AdminResultContract()
    {
        // Invalid shapes only: no system operation, elevation or file path is used.
        foreach(var a in new[]{Array.Empty<string>(),new[]{"--component-admin"},new[]{"--other","status"},
            new[]{"--component-admin","status"},new[]{"--component-admin","cleanup"},new[]{"--component-admin","unknown"},new[]{"--component-admin","status","extra"},
            new[]{"--component-admin","status","--result","unused.txt"}})
            Check(ComponentAdmin.Run(a)==2,"invalid admin arguments are rejected");
        foreach(var (error,expected) in new (Exception,int)[]{
            (new HandlerConflict("private"),10),(new UnauthorizedAccessException(),11),
            (new System.Resources.MissingManifestResourceException(),12),(new UnsafeComponentPath("private"),13),
            (new IOException(),14),(new InvalidOperationException(),4)})
            Check(ComponentAdmin.ErrorCode(error)==expected && !AdminRunner.Result(expected).Output.Contains("private"),"safe diagnostic "+expected);
        foreach(int code in new[]{0,2,3,4,10,11,12,13,14,255})
        {
            var result=AdminRunner.Result(code);
            Check(result.Code==(code==255?4:code) && (result.Output.Length==0)==(code==0),"bounded local admin result: "+code);
        }
    }

    static void ReportLabel(string temp)
    {
        var saved=Preferences.Current;
        var prefs=Path.Combine(temp,"report-test-prefs.json");
        try
        {
            var at=DateTimeOffset.UtcNow;
            const string label="Серия </script><b>текст</b> <A> & B \"цитата\"";
            var sample=new Sample(at,3,2,false,"");
            var run=new Run(at,"fixture",1,label,new[]{new Route(new Node("Demo","One","192.0.2.1:1"),new(){sample})});
            foreach(string language in new[]{"ru","en"})
            {
                Preferences.Save(prefs,new Preferences(language,false));
                var dir=Path.Combine(temp,"label-"+language);
                Files.Export(run,dir);
                var html=File.ReadAllText(Path.Combine(dir,language=="en"?"Report.html":"Отчёт.html"));
                const string open="<script type=\"application/json\" id=\"payload\">";
                int i=html.IndexOf(open,StringComparison.Ordinal);
                Check(i>=0,"report has inert JSON container: "+language);
                i+=open.Length;
                int j=html.IndexOf("</script>",i,StringComparison.Ordinal);
                string json=html[i..j];
                using var doc=JsonDocument.Parse(json);
                Check(!json.Contains('<') && !json.Contains('>') && !json.Contains('&') && doc.RootElement.GetProperty("Label").GetString()==label,
                    "display label escaped for embedding and round-trips: "+language);
            }
        }
        finally{Preferences.Save(prefs,saved);}
    }

    static void CatalogAndArgs()
    {
        var sample=Encoding.UTF8.GetBytes("{\"mode\":\"roxy\",\"pools\":[{\"name\":\"MSK1\",\"tunnels\":[{\"name\":\"MSK1-2\",\"address\":\"85.119.149.8:29450\"}]}]}");
        var parsed=Catalog.Parse(sample);
        var weighted=Encoding.UTF8.GetBytes("""{"clientToTunnelRttWeight":2.5,"""+Encoding.UTF8.GetString(sample)[1..]);
        Check(Catalog.Parse(weighted).SequenceEqual(parsed) &&
            QuickProbe.FromMeasurement(17.25,5,false,DateTimeOffset.UnixEpoch).TotalMs==22.25,
            "non-unit catalog weight leaves fixed 1:1 estimate unchanged");
        Check(parsed.Length==1&&parsed[0].Address=="85.119.149.8:29450","catalog parses public tunnel");
        try{Catalog.Parse(Encoding.UTF8.GetBytes("{\"mode\":\"roxy\",\"pools\":[{\"name\":\"Test\",\"tunnels\":[{\"name\":\"T1\",\"address\":\"127.0.0.1:29450\"}]}]}"));throw new Exception("loopback accepted");}
        catch(InvalidDataException){Check(true,"catalog rejects loopback");}

        var original=new[]{"--graphics-api","dx12","-Droxy_address_override.ru=85.119.149.7:29450","--username","SamplePlayer"};
        var applied=RouteArgs.Apply(original,"ru","85.119.149.8:29450");
        Check(applied.Contains("--graphics-api")&&applied.Contains("dx12")&&applied.Contains("--username")&&applied.Contains("SamplePlayer"),"non-override arguments preserved");
        Check(applied.Count(a=>a.StartsWith("-Droxy_address_override.ru=",StringComparison.Ordinal))==1,"existing override replaced");
        Check(applied[^1]=="-Droxy_address_override.ru=85.119.149.8:29450","new override appended");
        Check(RouteArgs.Apply(applied,"ru","85.119.149.8:29450").Count(a=>a.StartsWith("-Droxy_address_override.ru=",StringComparison.Ordinal))==1,"override idempotent");
        try{RouteArgs.Apply(original,"ru","127.0.0.1:29450");throw new Exception("bad ip accepted");}catch(ArgumentException){Check(true,"invalid loopback override rejected");}
        try{RouteArgs.Apply(original,"xx","85.119.149.8:29450");throw new Exception("bad region accepted");}catch(ArgumentException){Check(true,"invalid region rejected");}
        Check(RouteArgs.ValidAddress("85.119.149.8:29450",out var canonical)&&canonical=="85.119.149.8:29450","canonical address");
    }

    static void ConfigRoundTrip(string temp)
    {
        var path=Path.Combine(temp,"route.json");
        var node=new RouteCandidate("MSK1","MSK1-2","85.119.149.8:29450");
        var other=new RouteCandidate("MSK1","MSK1-5","85.119.149.25:29450");
        var cfg=new LauncherConfig{
            MeasuredAt=DateTimeOffset.Parse("2026-12-20T12:00:00+03:00"),RunLabel="вечер",
            Measured=new(){node,other},
            Steam=new(){Game=@"C:\Steam\steamapps\common\STALZONE",Mode="manual",Node=node,Region="ru",Expected=node.Address,CatalogRows=JsonSerializer.Serialize(new[]{new Node("MSK1","MSK1-2",node.Address)})},
            Exbo=new(){Game=@"D:\stalcraft",Mode="auto",ExcludedGroups=new(){"MSK2","MSK2X"}}
        };
        LauncherConfigCodec.Save(path,cfg);
        var loaded=LauncherConfigCodec.Load(path);
        Check(loaded.Measured.Count==2&&loaded.Measured[0].Name=="MSK1-2"&&loaded.Steam.Node?.Group=="MSK1","config round-trips nodes");
        Check(loaded.Steam.Game==cfg.Steam.Game&&loaded.Steam.Mode=="manual"&&loaded.Steam.Expected==node.Address,"steam profile persisted");
        Check(loaded.Exbo.Mode=="auto"&&loaded.Exbo.ExcludedGroups.Count==2&&loaded.Exbo.Game==@"D:\stalcraft"&&loaded.Exbo.Node==null,"exbo profile persisted independently");

        var corrupt=Path.Combine(temp,"bad.json");
        File.WriteAllText(corrupt,"{not json");
        Check(LauncherConfigCodec.TryLoad(corrupt)==null,"corrupt config rejected without throw");
        var tampered=LauncherConfigCodec.TryParse("{\"version\":1,\"steam\":{\"mode\":\"manual\",\"node\":{\"group\":\"bad group\",\"name\":\"X\",\"address\":\"1.2.3.4:29450\"}}}");
        Check(tampered!=null&&tampered.Steam.Node==null&&tampered.Steam.Mode=="manual","invalid node dropped on load");
        Check(LauncherConfigCodec.TryParse("{\"version\":9}")==null,"wrong config version rejected");
    }

    static void LegacyRulesReadOnly()
    {
        int count=ComponentInstaller.CountLegacyFirewallRules();
        Check(count>=0,"legacy firewall rule count is readable without changes");
        Console.WriteLine("Legacy Tunnel Lab firewall rules currently present: "+count);
    }

    static void Logging(string temp)
    {
        var log=Path.Combine(temp,"launch-log.jsonl");
        var rec=new LaunchRecord{At=DateTimeOffset.Now,Target=@"C:\game\start_protected_game.exe",Platform="Steam",Mode="auto",
            NodeName="MSK1-2",NodeGroup="MSK1",Address="85.119.149.8:29450",Region="ru",Source="auto-measured",Note="ok",Pid=1234,Median=22.1,P90=26.5,Good=5,Probes=5};
        LaunchLog.Append(rec,log);
        var read=LaunchLog.Last("Steam",log);
        Check(read!=null&&read.NodeName=="MSK1-2"&&read.Median==22.1&&read.Good==5&&read.Region=="ru","launch record round-trip");
        var other=new LaunchRecord{At=DateTimeOffset.Now.AddSeconds(1),Target=@"D:\stalcraft\start_protected_game.exe",Platform="EXBO",Mode="off",Source="off",Pid=2};
        LaunchLog.Append(other,log);
        Check(LaunchLog.Last("Steam",log)?.Platform=="Steam"&&LaunchLog.Last("EXBO",log)?.Mode=="off","last record filtered by platform");
    }

    static void LogCheck(string temp)
    {
        string tempGame=Path.Combine(temp,"game");
        Directory.CreateDirectory(tempGame);
        var dir=Directory.CreateDirectory(Path.Combine(tempGame,"logs"));
        string now=DateTime.Now.ToString("[yyyy-MM-dd HH:mm:ss]");
        string addr="85.119.149.8:29450";
        string file=Path.Combine(dir.FullName,"client-5.log");
        File.WriteAllText(file,now+" [main/INFO] started with: -Droxy_address_override.ru=85.119.149.8:29450\n"+
            now+" [connect/INFO] Selected override tunnel entrypoint: 85.119.149.8:29450 (roxy: Some(\"Override\"))\n"+
            now+" [connect/INFO] Connecting to backend 85.119.149.8:29450\n"+
            now+" [protos-io 85.119.149.8:29450/INFO] Protos connection 1 established (encrypted)");
        string boot=DateTimeOffset.Now.ToString("[yyyy-MM-ddTHH:mm:ss.fffzzz]")+" INFO: Launching native game via Easy Anti-Cheat bootstrapper: C:\\steamapps\\common\\STALZONE\\start_protected_game.exe -Djava.library.path=bin_ru/win64/java/bin -Droxy_address_override.ru=85.119.149.8:29450";
        File.WriteAllText(Path.Combine(tempGame,"sclauncher.log"),boot);
        var profile=new LauncherProfile{Game=tempGame,Started=DateTimeOffset.Now.AddMinutes(-1),Mode="manual",Node=new RouteCandidate("MSK1","MSK1-2",addr),Expected=addr,CatalogRows=JsonSerializer.Serialize(new[]{new Node("MSK1","MSK1-2",addr)})};
        var verify=GameLogCheck.Verify(profile);
        Check(verify.Contains("подтверждено")&&verify.Contains("MSK1-2")&&verify.Contains(addr)&&verify.Contains("«Override»"),"game log confirms selected tunnel and explains Override");
        var mismatch=profile;mismatch.Expected="85.119.149.10:29450";
        Check(GameLogCheck.Verify(mismatch).Contains("Маршрут отличается."),"game log detects mismatched tunnel");
        File.WriteAllText(file,now+" [connect/INFO] Connecting to backend 85.119.149.8:29450\n"+now+" [protos-io 85.119.149.8:29450/INFO] Protos connection 1 established\n");
        profile.Started=DateTimeOffset.Now.AddHours(1);
        Check(!GameLogCheck.Verify(profile).Contains("подтверждено"),"stale log records ignored");
        try{File.Delete(file);}catch(IOException){}
    }

    sealed class MemoryIfeo:IIfeoStore
    {
        public IfeoInfo Info=new(IfeoState.NotInstalled,null,null,false);
        public bool FailSet;
        public IfeoInfo Read()=>Info;
        public void SetDebugger(string value)
        {
            if(FailSet)throw new IOException("injected registry failure");
            Info=new(IfeoState.Ours,value,null,false);
        }
        public void DeleteDebugger(){Info=new(IfeoState.NotInstalled,null,null,false);}
    }

    static void Component(string temp)
    {
        string dir=Path.Combine(temp,"install-"+Guid.NewGuid().ToString("N"));
        string helper=Path.Combine(dir,"TunnelLabLauncher.exe");
        var store=new MemoryIfeo();
        byte[] payload=Enumerable.Range(0,2048).Select(i=>(byte)(i*7)).ToArray();
        var status=ComponentInstaller.Install(payload,store,dir,helper,secureAcl:false);
        Check(status.Installed&&status.Text.Contains("установлен"),"fresh install registers helper");
        Check(store.Info.State==IfeoState.Ours&&store.Info.Debugger=="\""+helper+"\"","IFEO Debugger points to installed helper");
        Check(File.ReadAllBytes(helper).SequenceEqual(payload),"helper bytes match payload");
        var again=ComponentInstaller.Install(payload,store,dir,helper,secureAcl:false);
        Check(again.Installed&&File.ReadAllBytes(helper).SequenceEqual(payload),"repeat install is idempotent");
        byte[] newer=Enumerable.Range(0,3072).Select(i=>(byte)(i*13)).ToArray();
        ComponentInstaller.Install(newer,store,dir,helper,secureAcl:false);
        Check(File.ReadAllBytes(helper).SequenceEqual(newer)&&Directory.GetFiles(dir,"launcher-*.tmp").Length==0,"update replaces helper and removes temp");
        var stale=ComponentInstaller.Status(store,helper,newer);
        Check(stale.Installed,"status validates helper bytes");

        store.FailSet=true;
        try{ComponentInstaller.Install(payload,store,dir,helper,secureAcl:false);throw new Exception("failure not surfaced");}
        catch(IOException){}
        Check(File.ReadAllBytes(helper).SequenceEqual(newer),"failed registry write restores previous helper");
        store.FailSet=false;

        store.Info=new(IfeoState.Foreign,"\"C:\\Program Files\\Stalzone Tunnel Switcher\\service.exe\"","Найден Debugger сторонней программы (Stalzone Tunnel Switcher).",false);
        try{ComponentInstaller.Install(payload,store,dir,helper,secureAcl:false);throw new Exception("foreign overwritten");}
        catch(InvalidOperationException e){Check(e.Message.Contains("Stalzone Tunnel Switcher"),"foreign IFEO entry is never overwritten");}
        store.Info=new(IfeoState.Ours,"\""+helper+"\"",null,false);

        var uninstalled=ComponentInstaller.Uninstall(store,dir,helper,secureAcl:false);
        Check(uninstalled.Installed==false&&store.Info.State==IfeoState.NotInstalled&&!File.Exists(helper)&&!Directory.Exists(dir),"uninstall removes helper and IFEO entry");

        var emptyStore=new MemoryIfeo();
        ComponentInstaller.Install(payload,emptyStore,dir,helper,secureAcl:false);
        emptyStore.Info=new(IfeoState.Foreign,"\"other.exe\"","Другой Debugger",false);
        try{ComponentInstaller.Uninstall(emptyStore,dir,helper,secureAcl:false);throw new Exception("foreign uninstalled");}
        catch(InvalidOperationException){Check(File.Exists(helper)&&Directory.Exists(dir),"foreign entry stops uninstall and keeps files");}

        bool elevated=new System.Security.Principal.WindowsPrincipal(System.Security.Principal.WindowsIdentity.GetCurrent())
            .IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        if(elevated)
        {
            var aclDir=Path.Combine(temp,"acl-"+Guid.NewGuid().ToString("N"));
            string aclHelper=Path.Combine(aclDir,"TunnelLabLauncher.exe");
            var aclStore=new MemoryIfeo();
            var acl=ComponentInstaller.Install(payload,aclStore,aclDir,aclHelper,secureAcl:true);
            Check(acl.Installed&&File.Exists(aclHelper),"secure ACL install succeeds for admin/owner");
            var dirSec=new DirectoryInfo(aclDir).GetAccessControl();
            Check(dirSec.AreAccessRulesProtected,"install directory ACL is protected");
            var owner=dirSec.GetOwner(typeof(System.Security.Principal.SecurityIdentifier));
            Check(owner!=null,"install directory has explicit owner");
            var fileSec=new FileInfo(aclHelper).GetAccessControl();
            Check(fileSec.AreAccessRulesProtected,"helper file ACL is protected");
            ComponentInstaller.Uninstall(aclStore,aclDir,aclHelper,secureAcl:true);
            Check(!Directory.Exists(aclDir),"ACL install uninstalls cleanly");
        }
        else Console.WriteLine("SKIP secure ACL install requires elevation; covered by admin install flow");
    }

    static async Task Routing(string temp)
    {
        using var fast=new UdpClient(new IPEndPoint(IPAddress.Loopback,0));
        using var slow=new UdpClient(new IPEndPoint(IPAddress.Loopback,0));
        int fastPort=((IPEndPoint)fast.Client.LocalEndPoint!).Port;
        int slowPort=((IPEndPoint)slow.Client.LocalEndPoint!).Port;
        using var cancel=new CancellationTokenSource();
        async Task Respond(UdpClient sock,int replyDelay,int serverMs,int total)
        {
            for(int i=0;i<total && !cancel.IsCancellationRequested;i++)
            {
                try
                {
                    var q=await sock.ReceiveAsync(cancel.Token);
                    if(replyDelay>0)await Task.Delay(replyDelay,cancel.Token);
                    var reply=new byte[21];
                    q.Buffer.CopyTo(reply,0);
                    System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(reply.AsSpan(16),serverMs);
                    await sock.SendAsync(reply,q.RemoteEndPoint,cancel.Token);
                }
                catch(OperationCanceledException){break;}
                catch(SocketException){break;}
            }
        }
        var fastNode=new Node("Test","Fast-1","127.0.0.1:"+(fastPort-1));
        var slowNode=new Node("Test","Slow-1","127.0.0.1:"+(slowPort-1));
        var responderFast=Respond(fast,0,1,40);
        var responderSlow=Respond(slow,60,500,40);
        var stable=new ProbeStat(10,10,25,26,27,0){Jitter=1};
        Check(QuickProbe.DefaultCount==10 && AutoRoute.Score(stable)<AutoRoute.Score(new ProbeStat(10,10,16,24,44,0){Jitter=6}),"stable node beats faster noisy node");
        Check(double.IsInfinity(AutoRoute.Score(stable with {LastLimited=true})) && double.IsInfinity(AutoRoute.Score(stable with {Good=8,FailRate=.2})),"reject limit and repeated failures");
        var measured=QuickProbe.FromMeasurement(17.2504,5,false,DateTimeOffset.UnixEpoch);
        Check(measured.TotalMs==22.25 && measured.ServerMs==5 &&
            measured.TotalMs==new Sample(measured.At,17.25,5,false,"").Total,
            "17.2504 ms rounds to 17.250 ms, plus 5 ms backend exactly once equals 22.25 ms");
        Check(QuickProbe.FromMeasurement(17.25,0,false,measured.At).TotalMs==17.25,
            "zero backend delay preserves the measured RTT");
        Check((await QuickProbe.One(slowNode,TimeSpan.FromSeconds(1),cancel.Token)) is {} reply && reply.TotalMs>=reply.ServerMs,"quick RTT includes backend delay");
        var stat=await QuickProbe.Measure(fastNode,5,cancel.Token);
        Check(stat.Good==5&&stat.P90!=null&&stat.Median!=null&&stat.FailRate==0,"quick probe measures all replies");
        var (best,bestStat,report)=await AutoRoute.Pick(new[]{slowNode,fastNode},5,TimeSpan.FromSeconds(5),cancel.Token);
        Check(best!=null&&best.Name=="Fast-1"&&bestStat!=null&&bestStat.Good>=3,"auto pick chooses faster node by P90");
        cancel.Cancel();
        await Task.WhenAll(responderFast,responderSlow);

        var original=RoutePlanner.LiveProbe;var originalFetch=RoutePlanner.CatalogFetch;
        int probeCalls=0;
        try
        {
            string gameDir=Path.Combine(temp,"probe-game");
            Directory.CreateDirectory(gameDir);
            string exe=Path.Combine(gameDir,"start_protected_game.exe");
            File.WriteAllText(exe,"");
            var node=new Node("MSK1","MSK1-2","85.119.149.8:29450");
            var cfg=new LauncherConfig{Measured=new(){RouteCandidate.From(node)!},Steam=new(){Game=gameDir,Mode="manual",Node=RouteCandidate.From(node)}};
            var manual=await RoutePlanner.Decide(cfg,exe,new[]{"--graphics-api","dx12"},CancellationToken.None);
            Check(manual.Source=="manual"&&manual.FinalArgs.SequenceEqual(new[]{"--graphics-api","dx12","-Droxy_address_override.ru=85.119.149.8:29450"}),"manual route adds override without probing");
            Check(manual.Platform=="Steam","platform resolved by game path");

            cfg.Steam.Mode="auto";
            RoutePlanner.LiveProbe=async(nodes,probes,budget,ct)=>{
                probeCalls++;
                return (RouteCandidate.From(nodes[0]),new ProbeStat(5,5,22,27,30,0),"test");
            };
            var auto=await RoutePlanner.Decide(cfg,exe,new[]{"--graphics-api","dx12"},CancellationToken.None);
            Check(auto.Source=="auto-measured"&&auto.Node?.Name=="MSK1-2"&&auto.FinalArgs[^1]=="-Droxy_address_override.ru=85.119.149.8:29450","auto route probes measured list and picks best");
            Check(probeCalls==1&&auto.Median==22,"auto decision reports probe stats");

            cfg.Steam.Pool.Add(new RouteCandidate("MSK1","MSK1-4","85.119.149.10:29450"));
            string poolPath=Path.Combine(temp,"pool.json");
            LauncherConfigCodec.Save(poolPath,cfg);
            var custom=await RoutePlanner.Decide(LauncherConfigCodec.Load(poolPath),exe,Array.Empty<string>(),CancellationToken.None);
            Check(custom.Source=="auto-pool" && custom.Node?.Name=="MSK1-4","saved shortlist overrides measurements");
            RoutePlanner.CatalogFetch=ct=>throw new Exception("custom pool escaped");
            RoutePlanner.LiveProbe=async(nodes,probes,budget,ct)=>(null,null,"silent");
            var fallback=await RoutePlanner.Decide(cfg,exe,new[]{"--graphics-api"},CancellationToken.None);
            Check(fallback.Source=="off"&&fallback.Node==null,"no unverified fallback when shortlist silent");

            var empty=new LauncherConfig{Steam=new(){Game=gameDir,Mode="auto",ExcludedGroups=new(){"MSK2","MSK2X"}}};
            string? seenGroups=null;
            RoutePlanner.LiveProbe=async(nodes,probes,budget,ct)=>{
                seenGroups=string.Join(",",nodes.Select(n=>n.Group));
                return (RouteCandidate.From(nodes[0]),new ProbeStat(5,5,30,35,40,0),"live");
            };
            RoutePlanner.CatalogFetch=ct=>Task.FromResult(new[]{new Node("MSK2","MSK2-1","1.1.1.1:29450"),new Node("MSK1","MSK1-2","85.119.149.8:29450"),new Node("MSK2X","MSK2-ROXY1","1.1.1.2:29450")});
            var live=await RoutePlanner.Decide(empty,exe,new[]{"--graphics-api"},CancellationToken.None);
            Check(live.Source=="auto-live"&&live.Node?.Name=="MSK1-2"&&seenGroups=="MSK1","auto live catalog respects excluded groups");

            // Trigger cancellation directly instead of sleeping 25 seconds.
            var unchangedArgs=new[]{"--graphics-api","dx12"};
            using var probeDeadline=new CancellationTokenSource();
            RoutePlanner.LiveProbe=(nodes,count,budget,ct)=>{
                probeDeadline.Cancel();
                return AutoRoute.Pick(nodes,count,budget,ct);
            };
            var interrupted=await RoutePlanner.Decide(empty,exe,unchangedArgs,probeDeadline.Token);
            Check(interrupted.Source=="off" && interrupted.Node==null && ReferenceEquals(interrupted.FinalArgs,unchangedArgs),
                "auto deadline during live probe preserves original launch arguments");
            using var fetchDeadline=new CancellationTokenSource();
            RoutePlanner.CatalogFetch=ct=>{
                fetchDeadline.Cancel();
                return Task.FromCanceled<Node[]>(ct);
            };
            var interruptedFetch=await RoutePlanner.Decide(empty,exe,unchangedArgs,fetchDeadline.Token);
            Check(interruptedFetch.Source=="off" && interruptedFetch.Node==null && ReferenceEquals(interruptedFetch.FinalArgs,unchangedArgs),
                "auto deadline during catalog fetch preserves original launch arguments");

            // Pure decisions: no executable exists and neither callback may be reached.
            int outsideCalls=0;
            RoutePlanner.LiveProbe=(ns,n,t,c)=>{outsideCalls++;throw new Exception("unexpected probe");};
            RoutePlanner.CatalogFetch=c=>{outsideCalls++;throw new Exception("unexpected catalog call");};
            var tokens=new[]{"--fixture","unchanged value",""};
            var outside=Path.Combine(temp,"unrelated",Ifeo.TargetExe);
            foreach(var sm in new[]{"off","manual","auto"})
            foreach(var em in new[]{"off","manual","auto"})
            {
                var profiles=new LauncherConfig{
                    Steam=new(){Game=Path.Combine(temp,"profile-a"),Mode=sm,Node=RouteCandidate.From(node)},
                    Exbo=new(){Game=Path.Combine(temp,"profile-b"),Mode=em,Node=RouteCandidate.From(node)}};
                var foreign=await RoutePlanner.Decide(profiles,outside,tokens,CancellationToken.None);
                Check(foreign.Source=="off" && foreign.Node==null && ReferenceEquals(tokens,foreign.FinalArgs)
                    && outsideCalls==0,"no inferred profile for an outside path: "+sm+"/"+em);
                profiles.Exbo.Game=profiles.Steam.Game;
                var shared=await RoutePlanner.Decide(profiles,Path.Combine(profiles.Steam.Game!,Ifeo.TargetExe),tokens,CancellationToken.None);
                Check(shared.Source=="off" && shared.Node==null && ReferenceEquals(tokens,shared.FinalArgs)
                    && outsideCalls==0,"conflicting profile ownership stays off: "+sm+"/"+em);
            }

            cfg.Steam.Mode="off";
            var off=await RoutePlanner.Decide(cfg,exe,new[]{"--graphics-api"},CancellationToken.None);
            Check(off.Source=="off"&&off.FinalArgs.SequenceEqual(new[]{"--graphics-api"})&&off.Node==null,"off mode passes original arguments untouched");

            cfg.Steam.Mode="manual";cfg.Steam.Node=new RouteCandidate("MSK1","MSK1-2","10.0.0.1:29450");
            var bad=await RoutePlanner.Decide(cfg,exe,new[]{"--graphics-api"},CancellationToken.None);
            Check(bad.Source=="off"&&bad.FinalArgs.SequenceEqual(new[]{"--graphics-api"}),"invalid stored node launches without override");
        }
        finally{RoutePlanner.LiveProbe=original;RoutePlanner.CatalogFetch=originalFetch;}
    }

    static void CommandLine()
    {
        Check(CommandLineJoin.Quote(@"C:\Program Files\Game\start_protected_game.exe")==@"""C:\Program Files\Game\start_protected_game.exe""","quotes path with spaces");
        Check(CommandLineJoin.Quote(@"C:\steamapps\common\STALZONE\start_protected_game.exe")==@"C:\steamapps\common\STALZONE\start_protected_game.exe","leaves paths without spaces unquoted");
        Check(CommandLineJoin.Join(new[]{"--graphics-api","dx12","-Droxy_address_override.ru=85.119.149.8:29450"})=="--graphics-api dx12 -Droxy_address_override.ru=85.119.149.8:29450","joins plain arguments");
        Check(CommandLineJoin.Quote("a b\"c")=="\"a b\\\"c\"","escapes embedded quote");
    }

    static void UiRouting(string temp,string history,string shot)
    {
        var cfgPath=Path.Combine(temp,"ui-route.json");
        var gameDir=Path.Combine(temp,"ui-game");
        Directory.CreateDirectory(gameDir);
        var exe=Path.Combine(gameDir,"start_protected_game.exe");
        File.WriteAllText(exe,"");
        string calls="";
        Func<string,Task<(int Code,string Output)>> admin=action=>{calls+=action+";";return Task.FromResult((0,"Компонент запуска установлен."));};
        Dashboard? ui=null;
        try
        {
            ui=new Dashboard(history,cfgPath,RouteAdmin.LoadOrDefault,admin);
            var win=ui.Win;
            var settings=Preferences.Dialog(null,Path.Combine(temp,"settings.json"));
            var auto=(Button)settings.FindName("AutoUpdate");
            Check(auto.Content.ToString()!.Contains("выкл"),"automatic update check defaults off");
            auto.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(auto.Content.ToString()!.Contains("вкл") && !Preferences.Current.CheckOnStartup,"pending update preference stays local");
            ((Button)settings.FindName("En")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(((Button)settings.FindName("CheckUpdate")).Content.ToString()=="Check now","update button translated");
            settings.Close();
            void Click(string id)=>((Button)win.FindName(id)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            string Text(string id)=>((TextBlock)win.FindName(id)).Text;
            string Btn(string id)=>((Button)win.FindName(id)).Content?.ToString()??"";
            Check(((ListBox)win.FindName("Table")).Items.Count>0,"history loaded into table");
            Click("RouteButton");
            Check(((Grid)win.FindName("Sheet")).Visibility==Visibility.Visible,"route sheet opens from main window");
            var status=ComponentInstaller.Status(null,null,HelperSource.TryReadEmbedded());
            Check(Text("ComponentStatus")==Preferences.TranslateStatus(status.Text),"component status matches current version check");
            Check(Text("RouteChosen").Contains("MSK1")||Text("RouteChosen").Contains("MSK2"),"pending node seeded from selection: "+Text("RouteChosen"));
            Click("Exbo");
            Check(((Button)win.FindName("Exbo")).Foreground==Dashboard.Mint,"platform switch highlights EXBO");
            Click("ModeAuto");
            Check(Btn("ModeAuto").Contains("Автовыбор")&&((Button)win.FindName("ModeAuto")).Foreground==Dashboard.Mint,"mode auto selected");
            Click("ModeOff");
            Check(((Button)win.FindName("ModeOff")).Foreground==Dashboard.Mint,"mode off selected");
            Click("ExcludeSecond");
            Check(((Button)win.FindName("ExcludeSecond")).Content.ToString()!.StartsWith("✓"),"auto exclusion toggle updates");
            // Save + apply with injected admin runner (no real UAC, no real IFEO).
            bool componentInstalled=status.Installed;
            Click("ModeManual");
            Click("ApplyRoute");
            Check(componentInstalled?calls=="":calls=="install;","Apply requests admin install only when component is missing: "+calls);
            var saved=LauncherConfigCodec.Load(cfgPath);
            Check(saved.Exbo.Mode=="manual","Apply saves current platform profile mode");
            Check(saved.Steam.Mode=="manual","Other platform profile remains untouched");
            Check(saved.Exbo.Game!=null,"Exbo game folder saved: "+(saved.Exbo.Game??"null"));
            Check(saved.Measured.Count>=1,"Apply stores measured ranking: "+saved.Measured.Count);
            Check(Text("SheetMessage").Contains("Готово"),"Apply success message shown: "+Text("SheetMessage"));
            calls="";
            Click("ApplyRoute");
            // The injected runner does not change the installed version on disk.
            Check(calls==(componentInstalled?"":"install;"),"repeat apply respects unchanged component status");
            ui.Preview(shot+".sheet.png",1240,800);
            Click("SheetClose");
            Check(((Grid)win.FindName("Sheet")).Visibility==Visibility.Collapsed&&((Grid)win.FindName("MainGrid")).IsEnabled,"route sheet closes");
            ui.Preview(shot+".main.png",1190,770);
        }
        finally{if(ui!=null)try{ui.Win.Close();}catch{}}
    }

    static void AutoDetect(string temp)
    {
        string? steam=GameLocator.FindSteam();
        if(steam!=null)Console.WriteLine("Detected Steam folder: "+steam);
        string? exbo=GameLocator.FindExbo();
        if(exbo!=null)Console.WriteLine("Detected EXBO folder: "+exbo);
        Check(steam==null||GameLocator.IsGameDir(steam),"detected Steam folder has start_protected_game.exe");
        Check(exbo==null||GameLocator.IsGameDir(exbo),"detected EXBO folder has start_protected_game.exe");
        var appData=Path.Combine(temp,"ad");
        Directory.CreateDirectory(Path.Combine(appData,"EXBO","runtime"));
        var game=Path.Combine(temp,"MyStalcraft");
        Directory.CreateDirectory(game);
        File.WriteAllText(Path.Combine(game,"start_protected_game.exe"),"");
        void Str(BinaryWriter w,string s){var b=Encoding.UTF8.GetBytes(s);w.Write((byte)(b.Length>>8));w.Write((byte)(b.Length&255));w.Write(b);}
        using(var fs=new FileStream(Path.Combine(appData,"EXBO","runtime","clients"),FileMode.Create))
        using(var w=new BinaryWriter(fs))
        {
            fs.Write(new byte[]{0,0,0,2});
            Str(w,"stalcraft");Str(w,game);
            Str(w,"stalcraft_ots");Str(w,Path.Combine(temp,"absent"));
        }
        var found=GameLocator.FindExbo(appData);
        Check(found==Path.GetFullPath(game),"EXBO clients binary resolves game folder");
        var steamAppData=Path.Combine(temp,"steamapps");
        Check(GameLocator.Detect(true,"")==null||GameLocator.IsGameDir(GameLocator.Detect(true,"")!),"Steam detection is safe");
    }

    static void EmbeddedHelper()
    {
        var bytes=HelperSource.TryReadEmbedded();
        Check(bytes!=null&&bytes.Length>1024&&bytes[0]=='M'&&bytes[1]=='Z',"launcher component embedded in application");
    }

    [STAThread] public static void Main(string[] args)
    {
        var temp=Directory.CreateTempSubdirectory("TunnelLab-test-").FullName;
        try
        {
            UpdateChecks(temp).GetAwaiter().GetResult();
            AdminResultContract();
            ReportLabel(temp);
            CatalogAndArgs();
            ConfigRoundTrip(temp);
            Logging(temp);
            LogCheck(temp);
            Component(temp);
            LegacyRulesReadOnly();
            Routing(temp).GetAwaiter().GetResult();
            CommandLine();
            EmbeddedHelper();
            AutoDetect(temp);
            if(args.Length>=2) UiRouting(temp,Path.GetFullPath(args[0]),Path.GetFullPath(args[1]));
            Console.WriteLine("PASS "+passed);
        }
        finally{try{Directory.Delete(temp,true);}catch(IOException){}}
    }
}
