using System.Globalization;
using System.IO;
using System.Text.Json;
using TunnelLab;

internal static partial class Checks
{
    static void VerificationFromLaunchLog(string temp)
    {
        const string actual="85.119.149.8:29450";
        const string saved="85.119.149.10:29450";
        string game=Path.Combine(temp,"verification-game");
        string path=Path.Combine(Directory.CreateDirectory(Path.Combine(game,"logs")).FullName,"client-5.log");
        var sessionStarted=DateTimeOffset.Now.AddMinutes(-5);
        string Timestamp(DateTimeOffset value)=>value.ToString("[yyyy-MM-dd HH:mm:ss]",CultureInfo.InvariantCulture);
        File.WriteAllLines(path,new[]{
            Timestamp(sessionStarted)+" [main/INFO] Starting client",
            Timestamp(sessionStarted.AddSeconds(3))+$" [connect/INFO] Selected override tunnel entrypoint: {actual}",
            Timestamp(sessionStarted.AddSeconds(3))+$" [connect/INFO] Connecting to backend {actual}",
            Timestamp(sessionStarted.AddSeconds(4))+$" [protos-io {actual}/INFO] Protos connection 1 established"
        });

        var profile=new LauncherProfile
        {
            Game=game,Started=sessionStarted.AddMinutes(-10),Mode="manual",
            Node=new RouteCandidate("MSK1","old",saved),Expected=saved,
            CatalogRows=JsonSerializer.Serialize(new[]{new Node("MSK1","MSK1-2",actual)})
        };
        LaunchRecord Record(string mode,string source,string? address)=>new()
        {
            At=sessionStarted.AddSeconds(-5),
            Target=Path.Combine(game,LauncherPaths.TargetExe),Platform="Steam",
            Mode=mode,Source=source,Address=address
        };
        bool ActualOnly(GameLogCheck.Verification result)=>!result.Warning &&
            result.Summary.Contains("Последнее подключение") && result.Summary.Contains(actual) &&
            !result.Summary.Contains("Ожидался");

        var good=Record("auto","auto-measured",actual);
        var confirmed=GameLogCheck.Verify(profile,"Steam",good);
        Check(confirmed.Launch==good && !confirmed.Warning && confirmed.Summary.Contains("подтверждено") &&
            confirmed.Summary.Contains("MSK1-2") && confirmed.Summary.Contains("«Override»"),
            "matching launch confirms the actual node even with a different saved manual node");

        var mismatch=GameLogCheck.Verify(profile,"Steam",Record("manual","manual",saved));
        Check(mismatch.Warning && mismatch.Summary.Contains("Маршрут отличается.") &&
            mismatch.Summary.Contains(saved),"a matching launch with a different applied node reports a mismatch");

        var logPath=Path.Combine(temp,"verification-launch.jsonl");
        LaunchLog.Append(good,logPath);
        LaunchLog.Append(Record("auto","off",null),logPath);
        Check(ActualOnly(GameLogCheck.Verify(profile,"Steam",LaunchLog.Last("Steam",logPath))),
            "latest auto fallback does not reuse either the previous launch address or the saved node");
        Check(ActualOnly(GameLogCheck.Verify(profile,"Steam",Record("off","off",saved))),
            "off launch ignores an address even when present in the record");
        Check(ActualOnly(GameLogCheck.Verify(profile,"Steam",null)),
            "missing launch record shows actual node alone");

        var foreign=Record("manual","manual",saved);
        foreign.Target=Path.Combine(temp,"other-game",LauncherPaths.TargetExe);
        var wrongPath=GameLogCheck.Verify(profile,"Steam",foreign);
        Check(wrongPath.Launch==null && ActualOnly(wrongPath),"a different game path cannot supply an expected node");

        var wrongPlatform=GameLogCheck.Verify(profile,"EXBO",good);
        Check(wrongPlatform.Launch==null && ActualOnly(wrongPlatform),"a different platform cannot supply an expected node");

        var stale=Record("manual","manual",saved);
        stale.At=sessionStarted.AddMinutes(-8);
        var previousSession=GameLogCheck.Verify(profile,"Steam",stale);
        Check(previousSession.Launch==null && ActualOnly(previousSession),"a previous session cannot supply an expected node");
        stale.At=profile.Started!.Value.AddSeconds(-1);
        var beforeSave=GameLogCheck.Verify(profile,"Steam",stale);
        Check(beforeSave.Launch==null && ActualOnly(beforeSave),"a launch older than the profile save is ignored");

        profile.Started=sessionStarted.AddHours(1);
        var noConnection=GameLogCheck.Verify(profile,"Steam",good);
        Check(noConnection.Launch==null && noConnection.Warning && noConnection.Summary.Contains("не найдено"),
            "a stale client log is not reported as a fresh connection");

        profile.Started=sessionStarted.AddMinutes(-10);
        profile.CatalogRows=null;
        good.NodeName="MSK1-Fixture";
        string start=Timestamp(sessionStarted)+" [main/INFO] Starting client";
        string Selected(string address,int offset)=>Timestamp(sessionStarted.AddSeconds(offset))+
            $" [connect/INFO] Selected override tunnel entrypoint: {address} (roxy: Some(\"Override\"))";
        File.WriteAllLines(path,new[]{start,Selected(actual,10)});

        var selected=GameLogCheck.Verify(profile,"Steam",good);
        Check(selected.Launch==good && !selected.Warning &&
              selected.Summary.Contains($"Клиент выбрал туннель MSK1-Fixture ({actual})") &&
              selected.Summary.Contains("Адрес совпадает") && selected.Summary.Contains("нет подтверждения соединения"),
            "current log format shows the selected override and uses the matching launch's node name");

        var selectionOnly=GameLogCheck.Verify(profile,"Steam",null);
        Check(!selectionOnly.Warning && selectionOnly.Summary.Contains($"Клиент выбрал туннель {actual}") &&
              !selectionOnly.Summary.Contains("Адрес совпадает"),
            "selection-only log works without a launch record");

        var mismatchedSelection=GameLogCheck.Verify(profile,"Steam",Record("manual","manual",saved));
        Check(mismatchedSelection.Warning && mismatchedSelection.Summary.Contains("Клиент выбрал другой адрес") &&
              mismatchedSelection.Summary.Contains(saved) && mismatchedSelection.Summary.Contains("нет подтверждения соединения"),
            "a different client selection is reported separately from a confirmed connection mismatch");

        string Connecting(string address,int offset)=>Timestamp(sessionStarted.AddSeconds(offset))+
            $" [connect/INFO] Connecting to backend {address}";
        string Established(string address,int offset)=>Timestamp(sessionStarted.AddSeconds(offset))+
            $" [protos-io {address}/INFO] Protos connection 1 established";
        File.WriteAllLines(path,new[]{start,Selected(actual,3),Connecting(actual,4),Established(actual,5),Selected(saved,10)});
        var newerSelection=GameLogCheck.Verify(profile,"Steam",good);
        Check(newerSelection.Summary.Contains($"Клиент выбрал туннель {saved}") &&
              !newerSelection.Summary.Contains("подтверждено журналом"),
            "a new selection supersedes an earlier established connection");

        File.WriteAllLines(path,new[]{start,Selected(actual,10),Connecting(saved,11),Established(saved,12)});
        Check(GameLogCheck.Verify(profile,"Steam",good).Summary.Contains("UDP (Protos)"),"endpoint-matched Protos connection");
        Check(newerSelection.Summary.Contains("не указан в журнале"),"reconnect clears old transport");
        var newerConnection=GameLogCheck.Verify(profile,"Steam",good);
        Check(newerConnection.Warning && newerConnection.Summary.Contains($"игра подключилась к {saved}"),
            "a later established connection takes precedence over the override selection");

        File.WriteAllLines(path,new[]{start,Selected(actual,10),Connecting(saved,11)});
        Check(GameLogCheck.Verify(profile,"Steam",good).Summary.Contains("не найдено"),
            "a newer attempt to a different address does not reuse an old override selection");

        File.WriteAllLines(path,new[]{start,Selected(actual,10),Timestamp(sessionStarted.AddSeconds(12))+" [connect/INFO] Transport: roxy_tunnel_tcp"});
        var tcpSelection=GameLogCheck.Verify(profile,"Steam",null);
        Check(tcpSelection.Warning && tcpSelection.Summary.Contains("Транспорт: TCP") && tcpSelection.Summary.Contains("UDP"),"explicit TCP warns even without a route mismatch");
        File.WriteAllLines(path,new[]{start,Selected(actual,10),Timestamp(sessionStarted.AddSeconds(12))+" [main/INFO] HTTP CONNECT tunnel established, response 200"});
        Check(GameLogCheck.Verify(profile,"Steam",good).Summary.Contains("не указан в журнале"),"HTTP CONNECT is not game transport");
        File.WriteAllLines(path,new[]{start,Selected("999.119.149.8:29450",10),
            Timestamp(sessionStarted.AddSeconds(11))+$" [main/INFO] text: Selected override tunnel entrypoint: {actual}"});
        Check(GameLogCheck.Verify(profile,"Steam",good).Summary.Contains("не найдено"),
            "invalid addresses and mentions outside the connection logger are ignored");
    }
}
