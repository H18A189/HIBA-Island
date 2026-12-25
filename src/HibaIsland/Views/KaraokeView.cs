using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Input;

namespace HibaIsland.Views;

// Layout is measured once per document. Playback only moves the strip and changes
// the emphasis of the lines near the old and new playhead.
internal sealed class KaraokeView : Grid
{
    internal const double ViewWidth = 606, ViewHeight = 414;
    private readonly TranslateTransform _offset = new();
    private readonly DropShadowEffect _highlight = new()
    {
        Color = Colors.White, ShadowDepth = 0, BlurRadius = 7, Opacity = .72
    };
    private readonly StackPanel _strip = new() { Width = ViewWidth };
    private readonly Canvas _viewport = new();
    private readonly ScrollViewer _manual = new()
    {
        VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        Focusable = false, Padding = new(0), BorderThickness = new(0)
    };
    private readonly TextBlock _plain = Line("", 23);
    private readonly List<TextBlock> _labels = [];
    private readonly List<double> _centers = [];
    private readonly List<int> _map = [];
    private Lyric[] _lines = [];
    private string _text = "";
    private int _index = -1;
    private bool _gap;
    private double _destination;
    internal int Active => _index;
    internal double Offset => _offset.Y;
    internal int Count => _labels.Count;
    internal bool Plain => _manual.Visibility == Visibility.Visible;

    public KaraokeView()
    {
        _highlight.Freeze();
        Width = ViewWidth;
        Height = ViewHeight;
        ClipToBounds = true;
        Background = Brushes.Transparent;
        OpacityMask = new LinearGradientBrush(new GradientStopCollection
        {
            new(Colors.Transparent, 0), new(Colors.White, .12),
            new(Colors.White, .88), new(Colors.Transparent, 1)
        }, new Point(0, 0), new Point(0, 1));
        _strip.RenderTransform = _offset;
        _viewport.Children.Add(_strip);
        Children.Add(_viewport);
        _plain.Margin = new(0, 52, 0, 52);
        _manual.Content = _plain;
        _manual.Visibility = Visibility.Collapsed;
        Children.Add(_manual);
        PreviewMouseWheel += Wheel;
    }

    private static TextBlock Line(string value, double size) => new()
    {
        Text = value, FontSize = size, FontWeight = FontWeights.Bold, Foreground = Brushes.White,
        TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.None,
        Margin = new(0, 8, 0, 8), RenderTransformOrigin = new Point(0, .5)
    };

    internal void Document(Lyric[] lines, string plain)
    {
        if (ReferenceEquals(lines, _lines) && _text == plain) return;
        _lines = lines;
        _text = plain;
        _strip.Children.Clear();
        _labels.Clear();
        _centers.Clear();
        _map.Clear();
        _index = -1;
        _gap = false;
        _plain.Text = plain;
        _manual.Visibility = plain.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _viewport.Visibility = plain.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        _manual.ScrollToVerticalOffset(0);
        double y = 0;
        foreach (var line in lines)
        {
            if (!string.IsNullOrWhiteSpace(line.Text))
            {
                var label = Line(line.Text, 29);
                label.RenderTransform = new ScaleTransform(.88, .88);
                label.Opacity = .27;
                label.Measure(new(ViewWidth, double.PositiveInfinity));
                // Reserve the entire wrapped height even when the line is dimmed.
                double height = label.DesiredSize.Height;
                _centers.Add(y + height / 2);
                y += height;
                _labels.Add(label);
                _strip.Children.Add(label);
            }
            _map.Add(_labels.Count - 1);
        }
        Move(0, false);
        if (_labels.Count > 0) FocusLine(0, true, false);
    }

    internal void Sync(double? seconds)
    {
        if (_labels.Count == 0 || !seconds.HasValue) return;
        int raw = Lyrics.Index(_lines, seconds.Value);
        bool gap = raw < 0 || string.IsNullOrWhiteSpace(_lines[raw].Text);
        int target = raw < 0 ? 0 : Math.Max(0, _map[raw]);
        if (target == _index && gap == _gap) return;
        bool animate = _index >= 0 && Math.Abs(target - _index) <= 2 &&
            Math.Abs(ViewHeight / 2 - _centers[target] - _offset.Y) < ViewHeight * .8;
        FocusLine(target, gap, animate);
    }

    private void FocusLine(int target, bool gap, bool animate)
    {
        int previous = _index;
        _index = target;
        _gap = gap;
        void Paint(int i)
        {
            int distance = Math.Abs(i - target);
            var label = _labels[i];
            label.Effect = distance == 0 && !gap ? _highlight : null;
            double strength = distance switch { 0 => gap ? .74 : 1, 1 => .51, 2 => .38, _ => .27 };
            Change(label, OpacityProperty, strength, animate);
            double scale = distance == 0 ? 1 : .88;
            Change((ScaleTransform)label.RenderTransform, ScaleTransform.ScaleXProperty, scale, animate);
            Change((ScaleTransform)label.RenderTransform, ScaleTransform.ScaleYProperty, scale, animate);
        }
        for (int i = Math.Max(0, previous - 2); i <= Math.Min(previous + 2, Count - 1); i++)
            if (Math.Abs(i - target) > 2) Paint(i);
        for (int i = Math.Max(0, target - 2); i <= Math.Min(target + 2, Count - 1); i++) Paint(i);
        Move(ViewHeight / 2 - _centers[target], animate);
    }

    private void Wheel(object sender, MouseWheelEventArgs e)
    {
        if (Plain || Count == 0) return;
        e.Handled = true;
        // Allows reading during missing timing, pauses and exceptionally long verses.
        double bottom = _centers[^1] + _labels[^1].DesiredSize.Height / 2;
        Move(Math.Clamp(_destination + e.Delta * .6, ViewHeight / 2 - bottom, ViewHeight / 2), true);
    }

    private void Move(double y, bool animate)
    {
        _destination = y;
        Change(_offset, TranslateTransform.YProperty, y, animate);
    }

    private static void Change(DependencyObject target, DependencyProperty property, double value, bool animate)
    {
        var animatable = (IAnimatable)target;
        double from = (double)target.GetValue(property);
        target.SetValue(property, value);
        animatable.BeginAnimation(property, animate && SystemParameters.ClientAreaAnimation && Math.Abs(from - value) > .001
            ? new DoubleAnimation(from, value, TimeSpan.FromMilliseconds(340))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop
            } : null);
    }
}
