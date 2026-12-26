using System.Windows.Media.Imaging;

namespace HibaIsland.Views;

internal sealed class MusicEdge : FrameworkElement
{
    private readonly DispatcherTimer _frames = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(50) };
    private readonly PlaybackMeter _meter = new();
    private readonly double[] _bars = new double[6];
    private double _average, _pulse;
    private readonly Color[] _colors = new Color[3];
    private Color[] _target = [];
    private ImageBrush? _cover, _old;
    private double _phase, _mix, _level, _light;
    internal double CoverOffset { get; set; }
    private bool _small, _playing;
    private string? _source;
    private Preferences _prefs = new();
    internal CornerRadius Corners { get; set; }
    internal bool Running => _frames.IsEnabled;
    internal double Light => _light;

    public MusicEdge()
    {
        IsHitTestVisible = false;
        _frames.Tick += (_, _) => Frame();
        Unloaded += (_, _) => Stop();
    }

    public void Stop()
    {
        _frames.Stop();
        _meter.Dispose();
        _level = _light = 0;
        _old = _cover = null;
        _target = [];
        Array.Clear(_bars);
        _average = _pulse = 0;
        InvalidateVisual();
    }

    internal void Update(Preferences prefs, bool small, bool playing, string? source, BitmapSource? art, Color[] colors)
    {
        _prefs = prefs;
        _small = small;
        if (_source != source || !playing || !small) _average = _pulse = 0;
        _source = source;
        _playing = playing;
        if (_frames.Interval.TotalMilliseconds != (small ? 50 : 90))
            _frames.Interval = TimeSpan.FromMilliseconds(small ? 50 : 90);
        if (!small || !playing) _meter.Dispose();
        if (art != _cover?.ImageSource)
        {
            if (_cover != null) _old = _cover;
            _cover = art == null ? null : new ImageBrush(art) { Stretch = Stretch.UniformToFill };
            _mix = 0;
        }
        _target = colors;
        if (_light == 0 && colors.Length > 0)
            for (int i = 0; i < 3; i++) _colors[i] = colors[i % colors.Length];
        if (!Running) Frame();
    }

    private static Color Blend(Color a, Color b, double f)
    {
        byte Mix(byte x, byte y) => (byte)Math.Round(x + (y - x) * f);
        return Color.FromRgb(Mix(a.R, b.R), Mix(a.G, b.G), Mix(a.B, b.B));
    }

    private void Frame()
    {
        bool sound = _playing && _small;
        double brightness = _prefs.GlowEnabled && _playing && _target.Length > 0 ? _prefs.GlowBrightness / 100d : 0;
        _light += Math.Clamp(brightness - _light, -.055, .055);
        _level = Math.Clamp(_level + (sound ? .2 : -.14), 0, 1);
        _mix = Math.Min(1, _mix + .12);
        if (_mix >= 1) _old = null;
        _phase = (_phase + _prefs.GlowSpeed / 20000d) % 1;
        if (_target.Length > 0)
            for (int i = 0; i < 3; i++) _colors[i] = Blend(_colors[i], _target[i % _target.Length], .2);
        if (sound) UpdateBars(_meter.Read(_source), Environment.TickCount64 / 1000d);
        _frames.IsEnabled = sound || _light > 0 || _level > 0;
        if (!_frames.IsEnabled) _old = null;
        InvalidateVisual();
    }

    internal ReadOnlySpan<double> UpdateBars(double? peak, double time)
    {
        // Core Audio reports one peak for the entire player. Accentuate a rise
        // above the recent level, leaving headroom even on heavily limited tracks.
        double sample = Math.Clamp(peak ?? 0, 0, 1);
        if (_average == 0) _average = sample;
        double rise = Math.Clamp((sample - _average) / Math.Max(.0001, _average), 0, 1);
        _average += (sample - _average) * .075;
        _pulse = Math.Max(rise, _pulse * .69);
        for (int i = 0; i < _bars.Length; i++)
        {
            double wave = .5 + .32 * Math.Sin(time * 8.2 + i * 2.1 + .4 * Math.Sin(time * 2 + i))
                + .18 * Math.Sin(time * 4.7 - i * 1.27);
            double shape = 1 - .12 * Math.Abs(i - 2.5);
            double target = shape * (.09 + .62 * wave + _pulse * (.36 - .14 * wave));
            _bars[i] += (target - _bars[i]) * (target > _bars[i] ? .63 : .42);
        }
        return _bars;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 1 || h < 1) return;
        if (_light > 0)
        {
            // The two halves run in opposite directions and meet at identical colours.
            var path = Outline(w, h, Corners);
            for (int half = 0; half < 2; half++)
            {
                var brush = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(1, 0) };
                for (int i = 0; i <= 8; i++)
                {
                    double offset = i / 8d;
                    double position = ((half == 0 ? offset/2 : 1-offset/2) + 1 - _phase) % 1 * 3;
                    int j = (int)position;
                    var c = Blend(_colors[j], _colors[(j+1)%3], position-j);
                    double peak = Math.Max(c.R, Math.Max(c.G, c.B));
                    double gain = 1 + _light * Math.Max(0, 230 / Math.Max(peak, 40) - 1);
                    byte Boost(byte channel) => (byte)Math.Round(channel * gain);
                    var bright = Color.FromRgb(Boost(c.R), Boost(c.G), Boost(c.B));
                    brush.GradientStops.Add(new(Blend(bright, Colors.White, .18 + .16 * _light), offset));
                }
                brush.Freeze();
                dc.PushClip(new RectangleGeometry(new Rect(-13, half == 0 ? -13 : h/2, w+26, h/2+13)));
                void Stroke(double thickness, double opacity)
                {
                    dc.PushOpacity(_light * opacity);
                    dc.DrawGeometry(null, new Pen(brush, thickness) { LineJoin = PenLineJoin.Round }, path);
                    dc.Pop();
                }
                Stroke(24, .045);
                Stroke(18, .085);
                Stroke(13, .14);
                Stroke(9, .22);
                Stroke(5, .37);
                Stroke(1.6 + _light, 1);
                dc.Pop();
            }
        }
        if (!_small || _level <= 0) return;
        double size = Math.Min(w * .18, h * .76), x = Math.Min(w * .09, h * .44);
        void DrawCover(Brush? cover, double opacity)
        {
            if (cover == null) return;
            dc.PushOpacity(_level * opacity);
            dc.DrawRoundedRectangle(cover, null, new(x + CoverOffset, (h-size)/2, size, size), size*.25, size*.25);
            dc.Pop();
        }
        DrawCover(_old, 1-_mix);
        DrawCover(_cover, _mix);
        double step = Math.Min(5, w * .035);
        dc.PushOpacity(.92 * _level);
        for (int i = 0; i < 6; i++)
        {
            double height = size * (.16 + _bars[i] * .84 * _level);
            dc.DrawRoundedRectangle(Brushes.White, null, new(w-x-(i+1)*step, (h-height)/2, step*.55, height), step, step);
        }
        dc.Pop();
    }

    private static Geometry Outline(double w, double h, CornerRadius corners)
    {
        double a = Math.Min(corners.TopLeft, h), b = Math.Min(corners.BottomLeft, h-a);
        var path = new StreamGeometry();
        using var g = path.Open();
        g.BeginFigure(new(a, 0), false, true);
        g.LineTo(new(w-a, 0), true, true);
        g.QuadraticBezierTo(new(w, 0), new(w, a), true, true);
        g.LineTo(new(w, h-b), true, true);
        g.QuadraticBezierTo(new(w, h), new(w-b, h), true, true);
        g.LineTo(new(b, h), true, true);
        g.QuadraticBezierTo(new(0, h), new(0, h-b), true, true);
        g.LineTo(new(0, a), true, true);
        g.QuadraticBezierTo(new(0, 0), new(a, 0), true, true);
        return path;
    }
}
