using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace TunnelLab;

// Draw temporary glyphs above the label, leaving its text, bindings and hit area intact.
sealed class GlyphTrail : FrameworkElement
{
    const string Blocks="█▓▌▐▀▄";
    const string Lines="┌┤┬┼│╫╬├┘";
    const string Signs=":+=#%/[]<>!?";
    readonly Grid stage;
    readonly Grid sheet;
    readonly Dictionary<TextBlock,Entry> entries=new();
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromMilliseconds(33)};
    readonly TextBlock brand;
    readonly Random random=Random.Shared;
    bool overBrand;
    long thanksUntil;
    Point? previous;
    public bool Enabled;
    sealed record Entry(string Text,Point Origin,double[] Until,double Opacity);

    public GlyphTrail(Window owner,Grid root,Grid modal){
        stage=root;sheet=modal;Enabled=Preferences.Current.Animation;
        brand=(TextBlock)owner.FindName("Brand");
        IsHitTestVisible=false;
        Grid.SetRowSpan(this,2);
        Panel.SetZIndex(this,100);
        root.Children.Add(this);
        owner.PreviewMouseMove+=(_,e)=>Move(e.GetPosition(root));
        owner.MouseLeave+=(_,_)=>{previous=null;overBrand=false;};
        owner.Deactivated+=(_,_)=>Clear();
        owner.Closed+=(_,_)=>Clear();
        owner.SizeChanged+=(_,_)=>Clear();
        owner.PreviewMouseWheel+=(_,_)=>Clear();
        owner.PreviewMouseDown+=(_,_)=>Clear();
        sheet.IsVisibleChanged+=(_,_)=>Clear();
        timer.Tick+=(_,_)=>Refresh();
    }
    public void Clear(){
        previous=null;
        thanksUntil=0;
        timer.Stop();
        foreach(var pair in entries)pair.Key.SetCurrentValue(OpacityProperty,pair.Value.Opacity);
        entries.Clear();
        InvalidateVisual();
    }
    void Move(Point point){
        if(!Enabled||Artwork.Current!=null||sheet.Visibility==Visibility.Visible||!SystemParameters.ClientAreaAnimation)return;
        var start=previous??point;
        var delta=point-start;
        if(previous!=null && delta.LengthSquared<2)return;
        previous=point;
        int steps=Math.Clamp((int)Math.Ceiling(delta.Length/10),1,100);
        long now=Environment.TickCount64;
        var originBrand=brand.TranslatePoint(new Point(),stage);
        bool inside=new Rect(originBrand,new Size(Math.Min(brand.ActualWidth,brand.FontSize*.60*brand.Text.Length),brand.ActualHeight)).Contains(point);
        // Roll once on entry, independent of frame rate and mouse polling rate.
        bool surprise=inside && !overBrand && now>=thanksUntil && random.Next(100)==0;
        overBrand=inside;
        for(int i=1;i<=steps;i++){
            Point p=start+delta*(i/(double)steps);
            if(stage.InputHitTest(p) is not DependencyObject hit)continue;
            while(hit is Visual && hit is not TextBlock && hit is not ButtonBase)
                hit=VisualTreeHelper.GetParent(hit);
            var label=hit as TextBlock;
            if(label==null && hit is ButtonBase button)label=FindLabel(button);
            if(label==null || label.Text.Length is 0 or >65 || !label.Text.Any(char.IsLetter)
                || label.Text.Any(char.IsDigit) || label.TextWrapping!=TextWrapping.NoWrap
                || label.ActualHeight>label.FontSize*1.9 || label.FontFamily.Source.Contains("Symbol"))continue;
            Point origin=label.TranslatePoint(new Point(),stage);
            double cell=label.FontSize*.60;
            if(p.X-origin.X>label.Text.Length*cell+10)continue;
            if(!entries.TryGetValue(label,out var item)){
                if(label.Opacity<.9 || label.TextAlignment!=TextAlignment.Left)continue;
                item=new(label.Text,origin,new double[label.Text.Length],label.Opacity);
                entries.Add(label,item);
                label.SetCurrentValue(OpacityProperty,0d);
            }
            if(item.Text!=label.Text)continue;
            if(label==brand && surprise){
                thanksUntil=now+1000;
                for(int j=0;j<item.Until.Length;j++)item.Until[j]=thanksUntil+160+j*30;
                surprise=false;
            }
            for(int j=0;j<item.Text.Length;j++){
                double distance=Math.Abs(origin.X+(j+.5)*cell-p.X);
                double force=1-distance/Math.Max(42,cell*3);
                if(force>0)item.Until[j]=Math.Max(item.Until[j],now+210+force*530+((j*71)%113));
            }
        }
        if(entries.Count>0){timer.Start();InvalidateVisual();}
    }
    static TextBlock? FindLabel(DependencyObject root){
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++){
            var child=VisualTreeHelper.GetChild(root,i);
            if(child is TextBlock t && t.Text.Any(char.IsLetter))return t;
            if(FindLabel(child) is TextBlock inner)return inner;
        }
        return null;
    }
    void Refresh(){
        double now=Environment.TickCount64;
        foreach(var (label,item) in entries){
            if(label.IsVisible && label.Text==item.Text && label.IsDescendantOf(stage) && label.TranslatePoint(new Point(),stage)==item.Origin
               && item.Until.Any(t=>t>now))continue;
            label.SetCurrentValue(OpacityProperty,item.Opacity);
            entries.Remove(label);
        }
        if(entries.Count==0)timer.Stop();
        InvalidateVisual();
    }
    protected override void OnRender(DrawingContext dc){
        long now=Environment.TickCount64;
        foreach(var (label,item) in entries){
            var chars=item.Text.ToCharArray();
            for(int i=0;i<chars.Length;i++){
                double left=item.Until[i]-now;
                if(left<=0 || char.IsWhiteSpace(chars[i]))continue;
                string set=left>540?Blocks:left>290?Lines:Signs;
                chars[i]=set[(int)((now/72+i*17L+chars[i])%set.Length)];
            }
            var face=new Typeface(label.FontFamily,label.FontStyle,label.FontWeight,label.FontStretch);
            bool thanks=label==brand && now<thanksUntil;
            var text=new FormattedText(thanks?"ty SilentBless":new string(chars),CultureInfo.CurrentCulture,FlowDirection.LeftToRight,
                face,thanks?label.FontSize*.71:label.FontSize,label.Foreground,VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.PushClip(new RectangleGeometry(new Rect(item.Origin,label.RenderSize)));
            dc.DrawText(text,thanks?new Point(item.Origin.X,item.Origin.Y+(label.ActualHeight-text.Height)*.5):item.Origin);
            dc.Pop();
        }
    }
}