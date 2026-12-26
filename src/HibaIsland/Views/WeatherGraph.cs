using System.Globalization;
using System.Windows.Input;

namespace HibaIsland.Views;

internal sealed class WeatherGraph : FrameworkElement
{
    private Hour[] _hours = [];
    private City _city = City.Default;
    private int _hover = -1;
    internal void Update(City city,Hour[] hours)
    {
        _hours = hours;
        _city = city;
        _hover = -1;
        InvalidateVisual();
    }

    private double X(Hour h) => 31 + (h.Time-_hours[0].Time).TotalHours/Math.Max(23,(_hours[^1].Time-_hours[0].Time).TotalHours)*(ActualWidth-62);
    protected override void OnMouseMove(MouseEventArgs e)
    {
        Inspect(e.GetPosition(this).X);
    }

    internal Hour? Inspect(double x)
    {
        if (_hours.Length == 0) return null;
        int index = Enumerable.Range(0,_hours.Length).MinBy(i => Math.Abs(X(_hours[i])-x));
        if (_hover != index) { _hover = index; InvalidateVisual(); }
        return _hours[index];
    }
    protected override void OnMouseLeave(MouseEventArgs e) { _hover = -1; InvalidateVisual(); }

    protected override void OnRender(DrawingContext dc)
    {
        var ink = Brushes.AliceBlue;
        var blue = new SolidColorBrush(Color.FromRgb(164,222,247));
        var grid = new Pen(new SolidColorBrush(Color.FromArgb(38,170,210,230)),1);
        dc.DrawRectangle(Brushes.Transparent,null,new Rect(RenderSize));
        void Label(string s,double x,double y,double size,Brush color,bool center = true)
        {
            var text = new FormattedText(s,CultureInfo.CurrentCulture,FlowDirection.LeftToRight,
                new Typeface(size > 14 ? "Segoe UI Semibold" : "Segoe UI"),size,color,VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.DrawText(text,new(center ? x-text.Width/2 : x,y));
        }
        Label("Температура · 24 часа",18,7,15,ink,false);
        var values = _hours.Where(h => h.Temp.HasValue).ToArray();
        if (values.Length == 0) { Label("Нет данных",ActualWidth/2,68,14,ink); return; }
        double low = values.Min(h => h.Temp!.Value), high = values.Max(h => h.Temp!.Value);
        double Y(double t) => 78 - (t-(low+high)/2)*48/Math.Max(2,high-low);
        for (int j=0;j<4;j++) dc.DrawLine(grid,new(31,53+j*20),new(ActualWidth-31,53+j*20));
        var fill = new LinearGradientBrush(Color.FromArgb(64,135,212,250),Color.FromArgb(10,135,212,250),90);
        fill.MappingMode = BrushMappingMode.Absolute;
        fill.StartPoint = new(0,50); fill.EndPoint = new(0,115);
        Point? previous = null;
        for (int i=0;i<_hours.Length;i++)
        {
            var h = _hours[i];
            var x = X(h);
            if (i%4 == 0 && i < 21 || i == 23)
            {
                var t = _city.Local(h.Time);
                Label(t.ToString("HH:mm"),x,121,11,Brushes.LightSteelBlue);
                if (h.Temp is double v) Label(Forecast.Degrees(v),x,Y(v)-18,12,ink);
            }
            if (h.Temp == null) { previous = null; continue; }
            var p = new Point(x,Y(h.Temp.Value));
            if (previous is Point a && h.Time-_hours[i-1].Time == TimeSpan.FromHours(1))
            {
                var mid = (a.X+x)/2;
                StreamGeometry Segment(bool area)
                {
                    var path = new StreamGeometry();
                    using var ctx = path.Open();
                    ctx.BeginFigure(a,area,area);
                    ctx.BezierTo(new(mid,a.Y),new(mid,p.Y),p,true,true);
                    if (area) { ctx.LineTo(new(x,114),false,false); ctx.LineTo(new(a.X,114),false,false); }
                    return path;
                }
                dc.DrawGeometry(fill,null,Segment(true));
                dc.DrawGeometry(null,new Pen(blue,2.4),Segment(false));
            }
            dc.DrawEllipse(blue,null,p,1.3,1.3);
            previous = p;
        }
        if (_hover >= 0)
        {
            var h = _hours[_hover];
            double x = X(h);
            dc.DrawLine(new Pen(Brushes.LightSlateGray,1),new(x,34),new(x,114));
            if (h.Temp is double t) dc.DrawEllipse(ink,null,new(x,Y(t)),4,4);
            Label($"{_city.Local(h.Time):dd.MM  HH:mm zzz}    {h.Temp?.ToString("0.#") ?? "—"}°",565,9,13,blue);
        }
        else Label("Ближайшие часы",615,9,12,Brushes.LightSteelBlue);
    }
}
