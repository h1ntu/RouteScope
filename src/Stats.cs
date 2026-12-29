using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json;

namespace TunnelLab;

public sealed class Row
{
    [System.Text.Json.Serialization.JsonIgnore] public Route Route {get;}
    public string Name => Route.Node.Name;
    public string Group => Route.Node.Group;
    public int Count => Route.Data.Count;
    public int Good {get;}
    public int Failed => Count-Good;
    public int Chain {get;}
    public int Limits {get;}
    public double? Median {get;}
    public double? P95 {get;}
    public double? P99 {get;}
    public double? Peak {get;}
    public double? Jitter {get;}
    public double? Local {get;}
    public double? Remote {get;}
    public double? Score {get;}
    public int Spikes {get;}
    public double FailPct => Count==0?0:100d*Failed/Count;
    public bool Eligible => Good>0 && Good*100>=95*Count && !Route.Data.Last().Limit;
    public string Status => Good==0?Preferences.T("Нет ответов"):Route.Data.Last().Limit?Preferences.T("Лимит"):!Eligible?Preferences.T("Много ошибок"):Limits>0?Preferences.T("Был лимит"):"";
    public static double? Quantile(IEnumerable<double> values, int percent=50)
    {
        var a=values.Order().ToArray();
        if(a.Length==0)return null;
        if(percent==50)return (a[(a.Length-1)/2]+a[a.Length/2])/2;
        return a[(percent*a.Length+99)/100-1];
    }
    public Row(Route route)
    {
        Route=route;
        var ok=route.Data.Where(s=>s.Total.HasValue).ToArray();
        var values=ok.Select(s=>s.Total!.Value).ToArray();
        Good=ok.Length;
        Limits=ok.Count(x=>x.Limit);
        int chain=0; double? last=null;
        List<double> diffs=new();
        foreach(var s in route.Data)
        {
            if(s.Total is double x)
            {
                if(last.HasValue)diffs.Add(Math.Abs(x-last.Value));
                last=x;chain=0;
            }
            else{Chain=Math.Max(Chain,++chain);last=null;}
        }
        if(Good==0)return;
        Median=Quantile(values);P95=Quantile(values,95);P99=Quantile(values,99);
        Peak=values.Max();
        Spikes=values.Count(t=>t>Median+10);
        Local=Quantile(ok.Select(s=>s.Client!.Value));
        Remote=Quantile(ok.Select(s=>(double)s.Server!.Value));
        Jitter=diffs.Count>0?diffs.Average():null;
        // Transparent comparative cost. No model of in-game hit registration.
        Score=0.5*Median+0.35*P95+0.15*P99+1.25*(Jitter??0)
            +240d*Failed/Count+5*Math.Max(0,Chain-1)+100d*Limits/Count;
    }
    internal static string SeriesWarning(Row[] rows,bool en)
    {
        if(rows.Length<4 || rows.Select(r=>r.Group).Distinct().Count()<2)return "";
        int noisy=rows.Count(r=>r.Good>=20 && r.Jitter>=4);
        if(4*noisy<3*rows.Length)return "";
        return en?$"Elevated jitter across routes: {noisy}/{rows.Length} nodes at ≥ 4 ms."
            :$"Повышенный джиттер в серии: {noisy} из {rows.Length} узлов ≥ 4 мс.";
    }
    public static Row[] Rank(Run run)=>run.Routes.Select(x=>new Row(x))
        .OrderByDescending(x=>x.Eligible).ThenBy(x=>x.Score??double.MaxValue)
        .ThenBy(x=>x.Name,StringComparer.Ordinal).ToArray();
}

static class Files
{
    public static string Text(string name)
    {
        var a=Assembly.GetExecutingAssembly();
        using var s=a.GetManifestResourceStream(a.GetManifestResourceNames().Single(n=>n.EndsWith("."+name)))!;
        using var r=new StreamReader(s);
        return r.ReadToEnd();
    }
    static string Num(double? n)=>n?.ToString("0.###",CultureInfo.GetCultureInfo(Preferences.English?"en-US":"ru-RU"))??"";
    public static void Export(Run run,string dir)
    {
        Directory.CreateDirectory(dir);
        var rows=Row.Rank(run);
        using var summary=new StreamWriter(Path.Combine(dir,Preferences.English?"Ranking.csv":"Рейтинг.csv"),false,new UTF8Encoding(true));
        using var raw=new StreamWriter(Path.Combine(dir,Preferences.English?"Probes.csv":"Пробы.csv"),false,new UTF8Encoding(true));
        summary.WriteLine(Preferences.English?"Group;Tunnel;Ranked;Score;Median ms;P95 ms;P99 ms;Max ms;Jitter ms;Failures %;Failure streak;Replies;Probes;Limit;PC median ms;Backend median ms;Spikes >10 ms":"Группа;Туннель;В рейтинге;Балл;Медиана мс;P95 мс;P99 мс;Макс мс;Джиттер мс;Неудачи %;Неудач подряд;Ответы;Пробы;Лимит;Медиана ПК мс;Медиана backend мс;Скачки >10 мс");
        raw.WriteLine(Preferences.English?"Group;Tunnel;Round;Time ISO 8601;PC ms;Backend ms;Total ms;Limit;Error":"Группа;Туннель;Раунд;Время ISO 8601;ПК мс;Backend мс;Сумма мс;Лимит;Ошибка");
        foreach(var r in rows)
        {
            summary.WriteLine(string.Join(";",r.Group,r.Name,Preferences.English?(r.Eligible?"yes":"no"):(r.Eligible?"да":"нет"),Num(r.Score),Num(r.Median),Num(r.P95),Num(r.P99),Num(r.Peak),Num(r.Jitter),Num(r.FailPct),r.Chain,r.Good,r.Count,r.Limits,Num(r.Local),Num(r.Remote),r.Spikes));
            int i=0;
            foreach(var s in r.Route.Data)
            {
                string err=string.Concat((s.Error??"").Where(c=>char.IsAsciiLetterOrDigit(c)||c=='_'));
                raw.WriteLine(string.Join(";",r.Group,r.Name,++i,s.At.ToString("O"),Num(s.Client),Num(s.Server),Num(s.Total),s.Limit?1:0,err));
            }
        }
        var first60=run.Done>60?Row.Rank(run.First60()):Array.Empty<Row>();
        var dto=new {
            first60,tips=Help.Tips,seriesWarning=Row.SeriesWarning(rows,Preferences.English),
            run.Label,run.Start,run.Done,run.Rounds,run.Source,End=run.Routes.Max(r=>r.Data.Last().At),
            routes=rows.Select(r=>new{v=r,points=r.Route.Data.Select(s=>new object?[]{s.At.ToString("HH:mm:ss.fff"),s.Client,s.Server,s.Limit,s.Error})})
        };
        var html=Text(Preferences.English?"ReportEnglish.html":"Report.html").Replace("/*RUN_DATA*/",JsonSerializer.Serialize(dto));
        File.WriteAllText(Path.Combine(dir,Preferences.English?"Report.html":"Отчёт.html"),html,Encoding.UTF8);
    }
}