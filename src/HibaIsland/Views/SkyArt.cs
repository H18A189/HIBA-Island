using System.Diagnostics;
using static System.Math;

namespace HibaIsland.Views;

internal sealed class SkyArt : FrameworkElement
{
    private readonly bool _city;
    private readonly DispatcherTimer _frames = new() { Interval=TimeSpan.FromMilliseconds(50) };
    private readonly Stopwatch _watch = new();
    private bool _motion,_opened,_visit;
    private int? _code;
    private double _elapsed;
    private double _fadeAt = double.PositiveInfinity;
    internal bool AllowVisit { get; set; } = true;
    private SkyCycle? _before;
    private DateTimeOffset _local;
    private double _blend=1;
    internal SkyCycle? Snapshot { get; private set; }
    internal bool Running => _frames.IsEnabled;
    internal SkyArt(bool city)
    {
        _city=city;
        _frames.Tick += (_,_) =>
        {
            _elapsed = _watch.Elapsed.TotalSeconds;
            _blend = Min(1,_elapsed*2);
            if (_elapsed >= _fadeAt+.35 || _elapsed >= (_visit ? 10 : _city ? .5 : 2.4)) Stop();
            InvalidateVisual();
        };
        IsVisibleChanged += (_,_) => { if (!IsVisible) Stop(); else Open(); };
        Unloaded += (_,_) => Stop();
    }

    private void Open()
    {
        if (!AllowVisit || !_city || _opened || Snapshot == null || !IsVisible) return;
        _opened=true;
        if (NightVisit.TryStart(Diagnostics.DirectoryPath,_local,Snapshot.Sun.Altitude,_motion,Random.Shared.NextDouble))
        {
            _visit=true;
            _watch.Restart();
            _frames.Start();
        }
    }

    private void Stop()
    {
        _frames.Stop();
        _watch.Reset();
        _visit=false;
        _elapsed=0;
        _blend=1;
        InvalidateVisual();
    }

    internal void PreviewVisit(double seconds)
    {
        _visit=true;
        _elapsed=seconds;
        InvalidateVisual();
    }

    internal void Hover(bool over)
    {
        if (!_motion || !IsVisible || _city) return;
        if (over) { _fadeAt=double.PositiveInfinity; _watch.Restart(); _frames.Start(); }
        else if (Running) _fadeAt=_elapsed;
    }

    internal void Update(City city,DateTimeOffset now,int? code,bool motion)
    {
        _motion=motion;
        _code=code;
        _local=city.Local(now);
        _localSouth=city.Lat<0;
        _before=Snapshot;
        Snapshot=SkyCycle.At(city,now);
        if (!motion) Stop();
        if (_city && motion && IsVisible && _before != null && !_visit)
        {
            _blend=0;
            _watch.Restart();
            _frames.Start();
        }
        Open();
        InvalidateVisual();
    }

    private static Color C(string value) => Palette.ColorOf("#"+value);
    private static SolidColorBrush B(string value) => new(C(value));
    private static Color Mix(Color a,Color b,double t)
    {
        byte Blend(int x,int y) => (byte)Round(x+(y-x)*Clamp(t,0,1));
        return Color.FromRgb(Blend(a.R,b.R),Blend(a.G,b.G),Blend(a.B,b.B));
    }
    private static void Dot(DrawingContext d,Brush b,double x,double y,double r) => d.DrawEllipse(b,null,new(x,y),r,r);
    private static void Halo(DrawingContext d,double x,double y,double r,Color color,byte alpha)
    {
        var glow = new RadialGradientBrush(Color.FromArgb(alpha,color.R,color.G,color.B),Color.FromArgb(0,color.R,color.G,color.B));
        Dot(d,glow,x,y,r);
    }
    private static void Cloud(DrawingContext d,double x,double y,double size,Brush brush)
    {
        d.DrawRoundedRectangle(brush,null,new(x-size*.5,y-size*.19,size,size*.33),size*.16,size*.16);
        Dot(d,brush,x-size*.14,y-size*.13,size*.24);
        Dot(d,brush,x+size*.16,y-size*.07,size*.19);
    }
    private void Moon(DrawingContext d,double x,double y,double r)
    {
        var sky=Snapshot!;
        Halo(d,x,y,r*2.7,C("CADFFF"),(byte)(sky.Fraction*90));
        Dot(d,B("324661"),x,y,r);
        double sign=(sky.Phase<180 ? 1 : -1)*(_localSouth ? -1 : 1);
        var path = new StreamGeometry();
        using (var ctx=path.Open())
        {
            ctx.BeginFigure(new(x,y-r),true,true);
            for (int i=0;i<=80;i++)
            {
                double a=(i<=40 ? i : 80-i)*PI/40;
                ctx.LineTo(new(x+sign*r*Sin(a)*(i<=40 ? 1 : 1-2*sky.Fraction),y-r*Cos(a)),true,false);
            }
        }
        d.DrawGeometry(B("D9E7FF"),null,path);
    }
    private bool _localSouth;
    protected override void OnRender(DrawingContext d)
    {
        if (Snapshot is not { } sky || ActualWidth<=0 || ActualHeight<=0) return;
        var rect=new Rect(RenderSize);
        d.PushClip(new RectangleGeometry(rect,17,17));
        if (_city) Landscape(d,sky);
        else Illustration(d,rect,sky);
        d.Pop();
    }

    private void Illustration(DrawingContext d,Rect rect,SkyCycle sky)
    {
        double w=rect.Width,h=rect.Height;
        bool night=sky.Sun.Altitude<-.83;
        var code=_code;
        var end=night ? "374D70" : code switch
        {
            0 or 1 or 2 => "759BAB", 45 or 48 => "8296A1", >=95 => "525975",
            >=71 and <=77 or 85 or 86 => "91ADC4", _ => "506C84"
        };
        d.DrawRectangle(new LinearGradientBrush(C(night ? "16253B" : code is 0 or 1 or 2 ? "355B74" : "2B4054"),C(end),0),null,rect);
        if (code==null) return;
        var s=Min(h*.82,w*.31);
        double x=w*.79,y=h*.48;
        double fade=Clamp((_fadeAt+.35-_elapsed)/.35,0,1);
        double pulse=Pow(Sin(_elapsed*PI/2.4),2)*fade;
        if (night)
        {
            var rng=new Random(130);
            for (int i=0;i<34;i++) Dot(d,Brushes.LightSteelBlue,w*(.61+.39*rng.NextDouble()),h*rng.NextDouble(),.4+.55*pulse*rng.NextDouble());
            if (sky.Moon.Altitude>0) Moon(d,x+s*.1,y-s*.12,s*.30);
        }
        else if (code<=2)
        {
            double sx=x+s*(code==0 ? 0 : .10),sy=y-s*(code==0 ? 0 : .1);
            Halo(d,sx,sy,s*1.1,C("FFD68C"),(byte)(97+65*pulse));
            Dot(d,B("FFE5A3"),sx,sy,s*.32);
            if (code==0) for(int i=0;i<8;i++)
            {
                Point At(double k)=>new(x+s*k*Cos(i*PI/4),y+s*k*Sin(i*PI/4));
                d.DrawLine(new Pen(B("FFF0C3"),1.6),At(.39),At(.47));
            }
        }
        if (code==0) return;
        x+=pulse*5;
        if (code is 45 or 48)
        {
            Halo(d,x,y,s,C("DBEAF3"),90);
            Cloud(d,x,y-s*.08,s*.86,B("B1CCDBE5"));
            for(int i=0;i<3;i++)
            {
                double width=s*(.88-i*.14);
                var fog=new LinearGradientBrush(C("19D8F1FF"),C("22D8F1FF"),0);
                fog.GradientStops.Add(new(C("DCE6F5FF"),.5));
                d.DrawRoundedRectangle(fog,null,new(x-width/2+(i%2)*5,y+s*(i*.105+.06),width,s*.049),2,2);
            }
            return;
        }
        bool wet=code>=51;
        if (wet) y-=s*.11;
        if (code>=95) Halo(d,x,y,s,C("E4D9FF"),(byte)(75+40*pulse));
        Cloud(d,x-s*.18,y-s*.015,s*.62,B("A8C4DA"));
        Cloud(d,x+s*.06,y+s*.17,s*.77,B("DBE8F0"));
        if (!wet) return;
        d.PushOpacity(.65+.35*fade);
        for(int i=0;i<9;i++)
        {
            var t=(i*.39+_elapsed*.83)%1;
            var px=x+s*(i*.08-.27-.06*t);
            var py=y+s*(.29+t*.28);
            if (code is >=71 and <=77 or 85 or 86) Dot(d,Brushes.White,px,py,1.35);
            else d.DrawLine(new Pen(Brushes.LightBlue,1.2),new(px,py),new(px-2,py+4));
        }
        d.Pop();
        if (code>=95)
        {
            d.PushTransform(new TranslateTransform(x,y+s*.20));
            d.DrawGeometry(B("FFDE9C"),null,Geometry.Parse("M2,0 L-8,16 L-1,15 L-5,28 L10,9 L3,10 Z"));
            d.Pop();
        }
    }

    private void Landscape(DrawingContext d,SkyCycle sky)
    {
        double Tween(double a,double b) => a+(b-a)*_blend;
        var old=_before ?? sky;
        double alt=Tween(old.Sun.Altitude,sky.Sun.Altitude);
        double day=Clamp((alt+12)/25,0,1);
        double dusk=Max(0,1-Abs(alt+1)/11);
        double lights=Clamp((5-alt)/15,0,1);
        var top=Mix(C("101931"),C("3877A6"),day);
        var bottom=Mix(Mix(C("263754"),C("9EC9D7"),day),C("F6AA83"),dusk*.82);
        var rect=new Rect(0,0,692,160);
        d.DrawRectangle(new LinearGradientBrush(top,bottom,90),null,rect);
        var rng=new Random(471);
        var star=B("E2EEFF");
        d.PushOpacity(Clamp((-alt-2)/11,0,1));
        for(int i=0;i<138;i++) Dot(d,star,rng.NextDouble()*692,rng.NextDouble()*105,.22+rng.NextDouble()*.82);
        d.Pop();
        if (_code is >0 and not (45 or 48))
        {
            d.PushOpacity(.08+day*.45);
            foreach (var (x,y) in new[]{(79,48),(213,70),(503,36),(630,61)})
                Cloud(d,x,y,49,B("BCD1DF"));
            d.Pop();
        }
        var pen=new Pen(B("79E8F5FF"),.9) { DashStyle=new DashStyle(new double[]{7,7},0) };
        d.DrawGeometry(null,pen,Geometry.Parse("M76,109 Q346,-27 616,109"));
        if (alt>-.83)
        {
            double x=692*Tween(old.Sun.X,sky.Sun.X),y=109-68*Tween(old.Sun.Height,sky.Sun.Height);
            Halo(d,x,y,60,C("FFD08A"),170);
            Dot(d,B("FFF0B7"),x,y,13);
        }
        if (sky.Moon.Altitude>0)
        {
            d.PushOpacity(1-.48*day);
            Moon(d,692*Tween(old.Moon.X,sky.Moon.X),109-68*Tween(old.Moon.Height,sky.Moon.Height),10);
            d.Pop();
        }
        for(int i=0;i<2;i++)
        {
            var hill=new StreamGeometry();
            using (var ctx=hill.Open())
            {
                ctx.BeginFigure(new(0,160),true,true);
                for(int j=0;j<=18;j++) ctx.LineTo(new(j*39,96+i*10+rng.Next(14)),true,false);
                ctx.LineTo(new(692,160),true,false);
            }
            d.DrawGeometry(new SolidColorBrush(Mix(C(i==0?"283755":"1E2E48"),C(i==0?"7093A4":"527488"),day)),null,hill);
        }
        if (_visit) Visitor(d,_elapsed);
        for(int layer=0;layer<2;layer++)
        {
            var building=new SolidColorBrush(Mix(C(layer==0?"1A2A43":"101C32"),C(layer==0?"455F73":"2D475C"),day));
            var lamp=B("FFE5A4");
            for(int x=-5;x<692;)
            {
                int w=rng.Next(12,38),y=111+layer*7+rng.Next(-12,23);
                d.DrawRectangle(building,null,new(x,y,w,161-y));
                if (rng.Next(3)==0) d.DrawRectangle(building,null,new(x+4,y-4,w*.56,5));
                if (rng.Next(4)==0) d.DrawRectangle(building,null,new(x+w/2,y-9,1,10));
                for(int a=x+4;a<x+w-2;a+=6)
                    for(int b=y+4;b<155;b+=7)
                    {
                        double threshold=rng.NextDouble()*2.2;
                        if (threshold>=lights) continue;
                        d.PushOpacity(Min(1,(lights-threshold)*4));
                        d.DrawRectangle(lamp,null,new(a,b,2,3));
                        d.Pop();
                    }
                x+=w+rng.Next(1,5);
            }
        }
        d.DrawRectangle(new LinearGradientBrush(C("0007131E"),C("EF07131E"),90),null,new(0,103,692,57));
    }

    private static void Visitor(DrawingContext d,double t)
    {
        double Smooth(double a) { a=Clamp(a,0,1); return a*a*(3-2*a); }
        var x=-24+262*Smooth(t/3)+490*Smooth((t-7)/3);
        var y=50+2*Sin(t*3)-14*Smooth((t-7)/3);
        d.PushTransform(new TranslateTransform(x,y));
        var opacity=Smooth(t-3)*(1-Smooth(t-6));
        d.PushOpacity(opacity);
        d.DrawGeometry(new LinearGradientBrush(C("874CFEC2"),C("084CFEC2"),90),null,Geometry.Parse("M-3,3 L-15,84 L15,84 L3,3 Z"));
        d.DrawRectangle(Brushes.Black,null,new(-1,76-76*Smooth((t-3.6)/2.5),2.6,2.6));
        d.Pop();
        Halo(d,0,0,20,C("77ECEC"),80);
        d.DrawEllipse(new LinearGradientBrush(C("DDECF4"),C("435E74"),90),null,new(0,0),12,3);
        d.DrawEllipse(B("78CED0"),null,new(0,-2.5),5,3.8);
        Dot(d,Brushes.LightCyan,-1.5,-4,1.3);
        for(int i=-1;i<=1;i++) Dot(d,Brushes.Aquamarine,i*6,2,1.1);
        d.Pop();
    }
}
