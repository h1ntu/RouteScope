using System.IO;
using TunnelLab;

internal static partial class Checks
{
    static void WatchChecks(string temp)
    {
        var target=new WatchWindow();
        var episode=new WatchEpisode();
        for(int i=0;i<30;i++)target.Add(22);
        Check(target.Healthy && target.Baseline==22,"watch calibrates against the first minute");
        target.Add(120);
        Check(!target.Slow,"one spike does not cause a warning");
        for(int i=0;i<10;i++)target.Add(50);
        Check(target.Slow && episode.Notify(target,TimeSpan.Zero),"sustained +28 ms produces an alert");
        Check(!episode.Notify(target,TimeSpan.FromSeconds(4)),"episode suppresses duplicate alerts");
        for(int i=0;i<10;i++)target.Add(22);
        episode.Notify(target,TimeSpan.FromSeconds(14));
        episode.Notify(target,TimeSpan.FromSeconds(44));
        target.Add(null);target.Add(null);
        Check(!target.Missing,"two misses are tolerated");
        target.Add(null);
        Check(target.Missing && episode.Notify(target,TimeSpan.FromSeconds(50)),"three misses after recovery start another episode");
        var low=new WatchWindow();
        for(int i=0;i<30;i++)low.Add(4);
        for(int i=0;i<10;i++)low.Add(8);
        Check(!low.Slow,"absolute threshold rejects doubling of tiny RTTs");
        var silent=new WatchWindow();
        for(int i=0;i<30;i++)silent.Add(null);
        Check(silent.Missing && !silent.Healthy && silent.Baseline==null,"silent control never described as stable");

        var node=new Node("RU","one","192.0.2.1:29450");
        var now=DateTimeOffset.Now;
        string Save(string name,DateTimeOffset at,Node n,int size)
        {
            var path=Path.Combine(temp,name);
            new Run(at,"fixture",size,"",[new Route(n,Enumerable.Range(0,size)
                .Select(i=>new Sample(at,10,5,false,"")).ToList())]).Save(path);
            return path;
        }
        var older=now.AddHours(-6);
        var files=new[]{Save("later",now.AddMinutes(2),node,30),Save("short",now.AddMinutes(-2),node,10),
            Save("other",now.AddMinutes(-3),node with {Address="192.0.2.2:29450"},30),Save("day",older,node,30)};
        var baseline=WatchSummary.Previous(files,now,[node],CancellationToken.None)[node];
        Check(baseline.At==older && baseline.Median==15,"history matches identity, timestamp and adequate sample size");
        var evening=new WatchSummary(now,31,0,30);
        Check(evening.Compare(baseline,false).Contains("Стало хуже") && baseline.Compare(evening,true).Contains("Better"),"trend works in either direction");
        Check((evening with {Median=16}).Compare(baseline,false).Contains("Без заметных"),"noise does not imply a change");
        Check((evening with {Median=5,Missing=12}).Compare(baseline,true).Contains("Mixed"),"opposing metrics remain visible");
        var quiet=new WatchSummary(now,22.1,0,30,27,.21);
        Check((quiet with {Median=25.7,Jitter=4.62}).Compare(quiet,true).Contains("Worse"),"jitter regression with little median change");
        Check((quiet with {P95=48}).Compare(quiet,true).Contains("Worse"),"P95 regression alone");
        var sensitive=new WatchWindow();
        for(int i=0;i<30;i++)sensitive.Add(19);
        for(int i=0;i<10;i++)sensitive.Add(33);
        Check(sensitive.Slow,"19 to 33 ms causes sustained alert");
        for(int i=0;i<10;i++)sensitive.Add(19+i%2*6);
        Check(sensitive.Unstable && !sensitive.Slow,"jitter alert without median alert");
        var corrupt=Path.Combine(temp,"corrupt.json");
        File.WriteAllText(corrupt,"?");
        int skipped=0;
        var valid=WatchSummary.Previous(new[]{corrupt,files[^1]},now,[node],CancellationToken.None,_=>skipped++);
        Check(skipped==1 && valid.ContainsKey(node),"unreadable history reported and older valid run recovered");
        var sample=Enumerable.Range(0,30).Select(i=>new Sample(now,20+6*(i%2),0,false,"")).ToList();
        var rows=Enumerable.Range(0,4).Select(i=>new Row(new Route(new Node("g"+i,"n"+i,""),sample))).ToArray();
        Check(Row.SeriesWarning(rows,true).Contains("4/4"),"widespread jitter is shown across groups");
        Check(Row.SeriesWarning(rows[..1],true)=="","one noisy node cannot trigger a series warning");
        sample[^1]=new Sample(now,null,null,false,"timeout");
        var oneMiss=new Row(new Route(node,sample));
        double expected=.5*oneMiss.Median!.Value+.35*oneMiss.P95!.Value+.15*oneMiss.P99!.Value+1.25*oneMiss.Jitter!.Value;
        Check(Math.Abs(oneMiss.Score!.Value-expected-8)<1e-8,"one miss in 30 costs eight points");
        using var audio=typeof(Dashboard).Assembly.GetManifestResourceStream("watch-preview.wav");
        Check(audio?.Length>44,"preview sound is embedded");
    }
}
