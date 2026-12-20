using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;


namespace TunnelLab;

// A single, input-transparent surface for the entire window.
public sealed class AsciiField : FrameworkElement
{
    const int Cell=8, HeightPx=13;
    const string Code="  fn route(node) { return net.rtt(); }    0x3a  map(addr => addr.ttl)    if (ack) return true;   00101001   let hop = select(peer);   rx <- packet   ";
    const string Ramp=".:-=+*x%#@";
    // Four horizontal phases keep slow-moving rows smooth between pixel boundaries.
    readonly record struct Ink(byte X,byte Y,byte Alpha);
    readonly Ink[][] letters=new Ink[128*4][];
    bool active;
    bool motion=Preferences.Current.Animation;
    readonly Action sync;
    public void SetMotion(bool enabled){
        motion=enabled;
        ClearTrail();
        sync();
        InvalidateVisual();
    }
    BitmapSource? displayed;
    static readonly LinearGradientBrush Fade=CreateFade();
    static readonly LinearGradientBrush PanoramaFade=CreateFade(true);
    static LinearGradientBrush CreateFade(bool panorama=false){
        var mask=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(1,0)};
        (double,byte)[] stops=panorama
            ? [(0,0),(.09,12),(.23,49),(.29,78),(.36,172),(.43,239),(.49,255),(.72,255),(.80,234),(.88,158),(.96,26),(1,0)]
            : [(0,0),(.05,50),(.14,215),(.21,255),(.79,255),(.9,200),(.97,28),(1,0)];
        foreach(var (offset,alpha) in stops)
            mask.GradientStops.Add(new GradientStop(Color.FromArgb(alpha,0,0,0),offset));
        mask.Freeze();
        return mask;
    }
    TimeSpan? previous;
    WriteableBitmap? surface;
    byte[] pixels=[];
    int w,h;
    // A coarse displacement field retains the path after the pointer has moved on.
    const int Pitch=12;
    Vector[] trail=[];
    int stride;
    Point? pointer;
    double lastTouch=double.NegativeInfinity,updated;
    void ClearTrail(){
        pointer=null;
        lastTouch=double.NegativeInfinity;
        Array.Clear(trail);
    }
    void Relax(){
        if(time==updated)return;
        double elapsed=time-updated;
        updated=time;
        if(double.IsNegativeInfinity(lastTouch))return;
        if(time-lastTouch>=1.2){
            Array.Clear(trail);
            lastTouch=double.NegativeInfinity;
            return;
        }
        double decay=Math.Exp(-4.3*elapsed);
        for(int i=0;i<trail.Length;i++)trail[i]*=decay;
    }
    double time;
    readonly FrameworkElement hero;

    public AsciiField(Window owner,FrameworkElement header)
    {
        hero=header;
        System.Windows.Controls.Grid.SetRowSpan(this,2);
        hero.SizeChanged+=(_,_)=>InvalidateVisual();
        IsHitTestVisible=false;
        RenderOptions.SetBitmapScalingMode(this,BitmapScalingMode.LowQuality);
        var type=new Typeface("Lucida Console");
        for(int n=32;n<127;n++){
            var visual=new DrawingVisual();
            using(var dc=visual.RenderOpen())
                dc.DrawText(new FormattedText(((char)n).ToString(),CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight,type,11,Brushes.White,1),new Point(0,-1));
            var bmp=new RenderTargetBitmap(Cell,HeightPx,96,96,PixelFormats.Pbgra32);
            bmp.Render(visual);
            var bytes=new byte[Cell*HeightPx*4];
            bmp.CopyPixels(bytes,Cell*4,0);
            for(int phase=0;phase<4;phase++){
                var ink=new List<Ink>();
                for(byte y=0;y<HeightPx;y++)for(byte x=0;x<Cell;x++){
                    int k=4*(y*Cell+x)+3;
                    int alpha=((4-phase)*bytes[k]+phase*(x==0?0:bytes[k-4]))/4;
                    if(alpha>2)ink.Add(new Ink(x,y,(byte)alpha));
                }
                letters[n*4+phase]=ink.ToArray();
            }
        }
        owner.PreviewMouseMove+=(_,e)=>Move(e.GetPosition(this));
        owner.MouseLeave+=(_,_)=>pointer=null;
        void Sync(){
            bool enable=motion && owner.IsActive && owner.IsVisible && owner.WindowState!=WindowState.Minimized && SystemParameters.ClientAreaAnimation;
            if(enable==active)return;
            active=enable;
            previous=null;
            if(active)CompositionTarget.Rendering+=Frame;
            else CompositionTarget.Rendering-=Frame;
        }
        sync=Sync;
        owner.Loaded+=(_,_)=>Sync();
        owner.Activated+=(_,_)=>Sync();
        owner.Deactivated+=(_,_)=>{ClearTrail();Sync();InvalidateVisual();};
        owner.StateChanged+=(_,_)=>Sync();
        owner.IsVisibleChanged+=(_,_)=>Sync();
        owner.Closed+=(_,_)=>{active=false;CompositionTarget.Rendering-=Frame;};
    }
    void Frame(object? sender,EventArgs args){
        var now=((RenderingEventArgs)args).RenderingTime;
        if(previous==now)return;
        if(previous is TimeSpan last)time+=Math.Clamp((now-last).TotalSeconds,0,.05);
        previous=now;
        if(Artwork.Current is Artwork art && ReferenceEquals(displayed,art.Frame(time)))return;
        InvalidateVisual();
    }
    void Move(Point p){
        if(!motion||Artwork.Current!=null||trail.Length==0||!SystemParameters.ClientAreaAnimation)return;
        Point next=new(p.X*w/ActualWidth,p.Y*h/ActualHeight);
        var from=pointer;
        pointer=next;
        if(from is not Point start)return;
        Vector delta=next-start;
        double length=delta.Length;
        if(length<.01)return;
        Relax();
        lastTouch=time;
        // Deposit along the entire stroke, including fast moves between frames.
        int count=(int)Math.Ceiling(length/Pitch);
        Vector step=delta/count;
        for(int n=0;n<count;n++){
            Point center=start+step*(n+.5);
            int cx=(int)(center.X/Pitch),cy=(int)(center.Y/Pitch);
            for(int j=Math.Max(0,cy-6);j<=Math.Min(trail.Length/stride-1,cy+6);j++)
            for(int i=Math.Max(0,cx-7);i<=Math.Min(stride-1,cx+7);i++){
                double dx=(i*Pitch-center.X)/84,dy=(j*Pitch-center.Y)/72;
                double weight=1-dx*dx-dy*dy;
                if(weight<=0)continue;
                double impulse=weight*weight*length/count/48;
                ref Vector v=ref trail[j*stride+i];
                v=v*(1-impulse)+step*(impulse*count/length);
            }
        }
        if(!active)InvalidateVisual();
    }
    void Stamp(double x,double y,char ch,int light,int ceiling)
    {
        if(ch==' ')return;
        bool displaced=false;
        if(!double.IsNegativeInfinity(lastTouch) && x>=0 && y>=0 && x<w && y<h){
            double gx=x/Pitch,gy=y/Pitch;
            int ix=(int)gx,iy=(int)gy,index=ix+iy*stride;
            double u=gx-ix,v=gy-iy;
            Vector flow=(trail[index]*(1-u)+trail[index+1]*u)*(1-v)
                       +(trail[index+stride]*(1-u)+trail[index+stride+1]*u)*v;
            if(flow.LengthSquared>.00001){
                displaced=true;
                double strength=flow.Length;
                // Decode the stroke from dense symbols back to the original glyph.
                if(strength>.085){
                    string set=strength>.48?"#@%MH":strength>.23?"|[]+x=":";:.~-/";
                    ch=set[((int)(time*14)+ix*7+iy*13+ch)%set.Length];
                }
                x+=flow.X*5;
                y+=flow.Y*4;
                light+=(int)(ceiling*strength*.62);
            }
        }
        int left=(int)x,top=(int)y;
        if(left<0||top<0||left+Cell>w||top+HeightPx>h)return;
        var mask=letters[ch*4+((int)(x*4)&3)];
        light=Math.Min(246,light);
        int start=top*w+left;
        // Fractional vertical movement is only needed inside the trail.
        if(displaced && top+HeightPx<h){
            int fraction=(int)((y-top)*256);
            foreach(var ink in mask){
                int i=start+ink.Y*w+ink.X;
                int value=ink.Alpha*light;
                int upper=8+((value*(256-fraction))>>16);
                int lower=8+((value*fraction)>>16);
                if(upper>pixels[i])pixels[i]=(byte)upper;
                if(lower>pixels[i+w])pixels[i+w]=(byte)lower;
            }
            return;
        }
        foreach(var ink in mask){
            int i=start+ink.Y*w+ink.X;
            int value=8+((ink.Alpha*light)>>8);
            if(value>pixels[i])pixels[i]=(byte)value;
        }
    }
    protected override void OnRender(DrawingContext dc)
    {
        if(ActualWidth<10||ActualHeight<10)return;
        if(Artwork.Current is Artwork art){
            var frame=displayed=art.Frame(motion?time:0);
            double fh=hero.ActualHeight+5;
            // Compare physical pixels, not WPF units. Keep the compact layout for smaller GIFs.
            if(art.SourceWidth>=Math.Round(ActualWidth*VisualTreeHelper.GetDpi(this).DpiScaleX)){
                double panoramaHeight=ActualWidth*frame.PixelHeight/frame.PixelWidth;
                dc.PushClip(new RectangleGeometry(new Rect(0,47,ActualWidth,fh)));
                dc.PushOpacityMask(PanoramaFade);
                dc.DrawImage(frame,new Rect(0,47+(fh-panoramaHeight)/2,ActualWidth,panoramaHeight));
                dc.Pop();
                dc.Pop();
                return;
            }
            double scale=Math.Min(ActualWidth*.61/frame.PixelWidth,fh/frame.PixelHeight);
            double fw=frame.PixelWidth*scale,displayHeight=frame.PixelHeight*scale;
            dc.PushOpacityMask(Fade);
            dc.DrawImage(frame,new Rect((ActualWidth-fw)/2,47+(fh-displayHeight)/2,fw,displayHeight));
            dc.Pop();
            return;
        }
        int width=(int)Math.Min(2560,ActualWidth),height=(int)Math.Min(1600,ActualHeight);
        if(surface==null||width!=w||height!=h){
            w=width;h=height;pixels=new byte[w*h];
            stride=w/Pitch+2;
            trail=new Vector[stride*(h/Pitch+2)];
            ClearTrail();
            surface=new WriteableBitmap(w,h,96,96,PixelFormats.Gray8,null);
        }
        Array.Fill(pixels,(byte)8);
        Relax();
        double top=44*h/ActualHeight,hh=Math.Max(86,hero.ActualHeight+21)*h/ActualHeight;
        for(int j=0,y=0;y<h;j++,y+=15){
            double drift=time*(17+(j*37)%49);
            int cells=(int)(drift/Cell);
            double offset=drift-cells*Cell;
            for(int i=0;i*Cell-offset<w;i++){
                double x=i*Cell-offset;
                int n=i+cells+j*53;
                int a=6+(int)(7*(1+Math.Sin(j*57+n*.14)));
                Stamp(x,y,Code[n%Code.Length],a,y<top+hh?135:84);
            }
        }
        double cx=w*(.568+.014*Math.Cos(time*.64)),cy=top+hh*(.50+.043*Math.Sin(time*.73));
        double size=hh*.53;
        for(int y=(int)top;y<top+hh;y+=10)
        for(int x=(int)(w*.32);x<w*.88;x+=7){
            double dx=(x-cx)/1.62,dy=y-cy;
            double r=Math.Sqrt(dx*dx+dy*dy)/size;
            if(r<.13||r>2.1)continue;
            double angle=Math.Atan2(dy,dx),lr=Math.Log(r);
            double a=lr*3.25-time*1.24+.11*Math.Sin(5*angle+time*.51);
            double arc=.5+.5*Math.Cos(a*Math.Tau);
            double spoke=.5+.5*Math.Cos(24*angle+lr*4+time*.65);
            double fade=Math.Clamp((2.1-r)*.77,0,1)*Math.Min(1,r*3.4);
            double lum=(.1+.66*Math.Pow(arc,5)+.51*Math.Pow(spoke,16)+.13*Math.Sin(4*angle+lr+time))*fade;
            if(lum>.025){
                int index=(x*13+y*23)%Ramp.Length;
                Stamp(x,y,Ramp[index],(int)(lum*233),125);
            }
        }
        for(int ring=0;ring<12;ring++){
            double r=.12*Math.Pow(1.27,ring+time*.65%1);
            // Keep dots on their tracks instead of respacing the full ring on every tick.
            int count=88;
            for(int j=0;j<count;j++){
                double a=Math.Tau*j/count+.075*time;
                double x=cx+r*size*1.62*Math.Cos(a),y=cy+r*size*Math.Sin(a);
                if(y<top||y>top+hh)continue;
                int b=(int)((119+64*Math.Cos(a*3+time))*Math.Clamp((1.8-r)*1.4,0,1)*Math.Clamp((r-.12)*12,0,1));
                Stamp(x,y,j%7==0?'+':'.',b,135);
            }
        }
        surface.WritePixels(new Int32Rect(0,0,w,h),pixels,w,0);
        dc.DrawImage(surface,new Rect(RenderSize));

    }
}