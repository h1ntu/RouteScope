using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.IO;
using System.Text.RegularExpressions;
using System.Security.Cryptography;

namespace TunnelLab;

public sealed class Artwork
{
    readonly List<BitmapSource> images=new();
    readonly List<int> ends=new();
    readonly int[] votes=new int[4096];
    long red,green,blue,samples,chroma;
    int duration;
    Color accent;
    // Layout uses the logical GIF canvas, even when frames are cached at lower resolution.
    public int SourceWidth {get;private set;}
    public string Id {get;private set;}="";
    public static Artwork? Current {get;private set;}
    public static string Local(string id)=>Path.Combine(Path.GetDirectoryName(Preferences.Storage)!,id+".gif");
    public static void Restore(string? id){
        if(Current?.Id==id)return;
        Current=null;
        if(id==null||!Regex.IsMatch(id,@"\A[A-F0-9]{64}\z"))return;
        try{var item=Read(Local(id));if(item.Id==id)Current=item;}catch{ /* Missing local art must not block startup. */ }
    }
    public static Artwork Read(string path){
        using var file=File.OpenRead(path);
        if(file.Length>24*1024*1024)throw new InvalidDataException("24 MB max");
        using var ms=new MemoryStream();file.CopyTo(ms);ms.Position=0;
        var item=new Artwork{Id=Convert.ToHexString(SHA256.HashData(ms))};
        ms.Position=0;
        var decoder=new GifBitmapDecoder(ms,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnDemand);
        static int Value(BitmapMetadata? m,string name,int fallback){
            try{return Convert.ToInt32(m?.GetQuery(name)??fallback);}catch{return fallback;}
        }
        var frames=decoder.Frames;
        int w=Value(decoder.Metadata,"/logscrdesc/Width",frames[0].PixelWidth);
        int h=Value(decoder.Metadata,"/logscrdesc/Height",frames[0].PixelHeight);
        if(w<1||h<1||(long)w*h>8000000||frames.Count>800)throw new InvalidDataException("GIF size");
        item.SourceWidth=w;
        double scale=Math.Min(1,Math.Min(2560d/w,Math.Min(1440d/h,Math.Sqrt(24000000d/(w*h*1d*frames.Count)))));
        int width=Math.Max(1,(int)(w*scale)),height=Math.Max(1,(int)(h*scale));
        BitmapSource? last=null;
        Rect? clear=null;
        foreach(var f in frames){
            var meta=f.Metadata as BitmapMetadata;
            int x=Value(meta,"/imgdesc/Left",0),y=Value(meta,"/imgdesc/Top",0);
            if((long)f.PixelWidth*f.PixelHeight>8000000)throw new InvalidDataException("Frame size");
            Rect area=new(x*scale,y*scale,f.PixelWidth*scale,f.PixelHeight*scale);
            var visual=new DrawingVisual();
            using(var dc=visual.RenderOpen()){
                if(last!=null){
                    var full=new Rect(0,0,width,height);
                    if(clear.HasValue)dc.PushClip(new CombinedGeometry(GeometryCombineMode.Exclude,new RectangleGeometry(full),new RectangleGeometry(clear.Value)));
                    dc.DrawImage(last,full);
                    if(clear.HasValue)dc.Pop();
                }
                dc.DrawImage(f,area);
            }
            var image=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
            image.Render(visual);image.Freeze();
            item.images.Add(image);
            int delay=Value(meta,"/grctlext/Delay",10);
            item.ends.Add(item.duration+=delay<2?100:delay*10);
            if((item.images.Count-1)%Math.Max(1,frames.Count/12)==0)item.Sample(image);
            int disposal=Value(meta,"/grctlext/Disposal",0);
            if(disposal!=3){last=image;clear=disposal==2?area:null;}
        }
        int key=Array.IndexOf(item.votes,item.votes.Max());
        // In foggy scenes a small saturated object can dominate the hue histogram.
        if(item.samples>0 && item.chroma<item.samples*24){
            double mean=(item.red+item.green+item.blue)/(3d*item.samples);
            byte Channel(long total)=>(byte)Math.Clamp(172+4*(total/(double)item.samples-mean),80,230);
            item.accent=Color.FromRgb(Channel(item.red),Channel(item.green),Channel(item.blue));
        }
        else if(key>0)item.accent=Color.FromRgb((byte)((key>>8)*17),(byte)(((key>>4)&15)*17),(byte)((key&15)*17));
        return item;
    }
    void Sample(BitmapSource image){
        byte[] data=new byte[image.PixelWidth*image.PixelHeight*4];image.CopyPixels(data,image.PixelWidth*4,0);
        for(int i=0;i<data.Length;i+=4*Math.Max(1,data.Length/75000)){
            if(data[i+3]<170)continue;
            int r=data[i+2],g=data[i+1],b=data[i],range=Math.Max(r,Math.Max(g,b))-Math.Min(r,Math.Min(g,b));
            if(r+g+b is >90 and <700){
                samples++;red+=r;green+=g;blue+=b;chroma+=range;
            }
            if(range>20)votes[(r>>4)*256+(g>>4)*16+(b>>4)]+=range;
        }
    }
    public BitmapSource Frame(double seconds){
        int i=ends.BinarySearch((int)((seconds*1000)%duration));
        return images[i<0?~i:(i+1)%images.Count];
    }
    public string Paint(string value){
        if(accent.A==0)return value;
        return Regex.Replace(value,@"#(?:[\da-fA-F]{8}|[\da-fA-F]{6})\b",m=>{
            int v=Convert.ToInt32(m.Value[^2..],16);
            double strength=v<14?.03:v<46?.085:v<120?.23:v<228?.18:.32;
            byte Mix(byte c)=>(byte)Math.Clamp(v*(1-strength)+c*strength,0,255);
            return m.Value[..^6]+$"{Mix(accent.R):X2}{Mix(accent.G):X2}{Mix(accent.B):X2}";
        });
    }
    public static string Theme(string text)=>Current?.Paint(text)??text;
}