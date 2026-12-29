using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;

namespace TunnelLab;

internal sealed record ReleaseZip(Version Version,string Name,Uri Url,long Size,string Sha256);

internal static class Updates
{
    const string Repo="h1ntu/RouteScope";
    const long MaxBytes=256L*1024*1024;
    internal static readonly Version Current=typeof(Updates).Assembly.GetName().Version!;
    internal static string Display(Version v)=>v.ToString(3);
    internal static string BuildLabel=>typeof(Updates).Assembly
        .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute),false)
        .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion.Split('+')[0]??Display(Current);
    static readonly HttpClient Http=new(new HttpClientHandler{AllowAutoRedirect=false}){
        Timeout=TimeSpan.FromSeconds(30),MaxResponseContentBufferSize=1024*1024
    };
    static Updates()=>Http.DefaultRequestHeaders.UserAgent.ParseAdd("RouteScope/"+Display(Current));

    internal static ReleaseZip? Parse(string json,Version current){
        using var doc=JsonDocument.Parse(json);
        var r=doc.RootElement;
        if(r.GetProperty("draft").GetBoolean()||r.GetProperty("prerelease").GetBoolean())return null;
        string tag=r.GetProperty("tag_name").GetString()??"";
        if(!tag.StartsWith('v')||!Version.TryParse(tag[1..],out var v)||v.Build<0||v.Revision>=0||"v"+Display(v)!=tag)
            throw new InvalidDataException();
        bool samePreview=current==Current && BuildLabel.StartsWith(Display(v)+"-",StringComparison.Ordinal) && Display(current)==Display(v);
        if(v<=current && !samePreview)return null;
        string name=$"RouteScope-{tag}-win-x64.zip";
        string url=$"https://github.com/{Repo}/releases/download/{tag}/{name}";
        var asset=r.GetProperty("assets").EnumerateArray().Single(a=>a.GetProperty("name").GetString()==name);
        long size=asset.GetProperty("size").GetInt64();
        var digest=asset.GetProperty("digest").GetString()??"";
        if(asset.GetProperty("browser_download_url").GetString()!=url || size is <=0 or >MaxBytes ||
           !digest.StartsWith("sha256:",StringComparison.Ordinal)||digest.Length!=71||!digest[7..].All(Uri.IsHexDigit))
            throw new InvalidDataException();
        return new(v,name,new Uri(url),size,digest[7..]);
    }

    internal static async Task SaveChecked(Stream input,string path,ReleaseZip release,CancellationToken ct){
        if(!string.Equals(Path.GetExtension(path),".zip",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException();
        string temp=path+"."+Guid.NewGuid().ToString("N")+".part";
        bool created=false;
        try{
            using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None,81920,true)){
                created=true;
                var buffer=new byte[81920];
                long total=0;
                int read;
                while((read=await input.ReadAsync(buffer,ct).ConfigureAwait(false))>0){
                    total+=read;
                    if(total>release.Size)throw new InvalidDataException();
                    hash.AppendData(buffer,0,read);
                    await output.WriteAsync(buffer.AsMemory(0,read),ct).ConfigureAwait(false);
                }
                if(total!=release.Size||!Convert.ToHexString(hash.GetHashAndReset()).Equals(release.Sha256,StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException();
            }
            ct.ThrowIfCancellationRequested();
            File.Move(temp,path,true);
            created=false;
        }finally{if(created)File.Delete(temp);}
    }

    static async Task Download(ReleaseZip release,string path,CancellationToken ct){
        Uri url=release.Url;
        for(int i=0;i<4;i++){
            using var response=await Http.GetAsync(url,HttpCompletionOption.ResponseHeadersRead,ct);
            if((int)response.StatusCode is 301 or 302 or 303 or 307 or 308){
                var next=response.Headers.Location;
                if(next is not {IsAbsoluteUri:true}||next.Scheme!="https"||!next.IsDefaultPort||next.UserInfo!=""||
                    next.Host is not ("release-assets.githubusercontent.com" or "objects.githubusercontent.com"))
                    throw new InvalidDataException();
                url=next;
                continue;
            }
            response.EnsureSuccessStatusCode();
            await using var input=await response.Content.ReadAsStreamAsync(ct);
            await SaveChecked(input,path,release,ct);
            return;
        }
        throw new InvalidDataException();
    }

    static bool busy;
    internal static async Task Check(Window owner,bool en,bool startup=false){
        if(busy)return;
        busy=true;
        using var cts=new CancellationTokenSource();
        void Closed(object? s,EventArgs e)=>cts.Cancel();
        owner.Closed+=Closed;
        string title="RouteScope "+BuildLabel;
        bool downloading=false;
        try{
            var json=await Http.GetStringAsync($"https://api.github.com/repos/{Repo}/releases/latest",cts.Token);
            if(!owner.IsVisible)return;
            var release=Parse(json,Current);
            if(release==null){
                if(!startup)MessageBox.Show(owner,en?"No newer stable release found.":"Новых стабильных версий нет.",title);
                return;
            }
            string ver=Display(release.Version);
            string prompt=en?$"Download RouteScope {ver} from GitHub? The ZIP will not be run automatically.":
                $"Скачать RouteScope {ver} с GitHub? ZIP не запускается автоматически.";
            if(MessageBox.Show(owner,prompt,title,MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            var dialog=new Microsoft.Win32.SaveFileDialog{FileName=release.Name,DefaultExt=".zip",Filter="ZIP|*.zip",OverwritePrompt=true};
            if(dialog.ShowDialog(owner)!=true)return;
            downloading=true;
            cts.CancelAfter(TimeSpan.FromMinutes(5));
            await Download(release,dialog.FileName,cts.Token);
            if(owner.IsVisible)MessageBox.Show(owner,(en?"SHA-256 verified. Extract the archive after closing RouteScope.":"SHA-256 совпадает. Закройте RouteScope и распакуйте архив.")+Environment.NewLine+dialog.FileName,title);
        }catch(Exception ex) when(ex is HttpRequestException or IOException or InvalidDataException or JsonException or InvalidOperationException or KeyNotFoundException or FormatException or UnauthorizedAccessException or OperationCanceledException){
            if(owner.IsVisible && (downloading||!startup))
                MessageBox.Show(owner,downloading?(en?"Download or verification failed.":"Не удалось скачать или проверить ZIP."):
                    (en?"Could not check GitHub Releases. Try again later.":"Не удалось проверить GitHub Releases. Попробуйте позже."),title);
        }finally{owner.Closed-=Closed;busy=false;}
    }
}
