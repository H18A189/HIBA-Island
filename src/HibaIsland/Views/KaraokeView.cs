using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Input;

namespace HibaIsland.Views;

// Layout is measured once per document. Playback only moves the strip and changes
// the emphasis of the lines near the old and new playhead.
internal sealed class KaraokeView : Grid
{
    internal const double ViewWidth = 606, ViewHeight = 450;
    private readonly TranslateTransform _offset = new();
    private readonly DropShadowEffect _highlight = new()
    {
        Color = Colors.White, ShadowDepth = 0, BlurRadius = 7, Opacity = .72
    };
    private readonly StackPanel _strip = new() { Width = ViewWidth };
    private readonly TextBlock _word = Line("", 29);
    private readonly TextEffect _spot = new() { Foreground = Brushes.White };
    private int _raw = -1;
    private WordCue[] _cues = [];
    internal int ActiveWord { get; private set; } = -1;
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
    private readonly DispatcherTimer _resume = new() { Interval = TimeSpan.FromSeconds(6) };
    private int _pending = -1;
    internal event Action<long>? SeekRequested;
    internal bool CanSeek
    {
        get => _strip.Cursor == Cursors.Hand;
        set => _strip.Cursor = value ? Cursors.Hand : null;
    }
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
        // Relative bounds include offscreen lyrics. Keep both fades fixed to the viewport.
        OpacityMask = new LinearGradientBrush(new GradientStopCollection
        {
            new(Colors.Transparent, 0), new(Colors.White, .12),
            new(Colors.White, .88), new(Colors.Transparent, 1)
        }, new Point(0, 0), new Point(0, ViewHeight)) { MappingMode = BrushMappingMode.Absolute };
        _viewport.RenderTransform = _offset;
        _viewport.Children.Add(_strip);
        _word.Width = ViewWidth;
        _word.IsHitTestVisible = false;
        _word.Foreground = Brushes.Transparent;
        _word.TextEffects = new TextEffectCollection { _spot };
        _word.Effect = _highlight;
        _word.Visibility = Visibility.Hidden;
        _viewport.Children.Add(_word);
        Children.Add(_viewport);
        _plain.Margin = new(0, 52, 0, 52);
        _manual.Content = _plain;
        _manual.Visibility = Visibility.Collapsed;
        Children.Add(_manual);
        PreviewMouseWheel += Wheel;
        _resume.Tick += (_, _) => Follow();
        Unloaded += (_, _) => Follow();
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
        _resume.Stop();
        _pending = -1;
        _lines = lines;
        _text = plain;
        _strip.Children.Clear();
        _labels.Clear();
        _centers.Clear();
        _map.Clear();
        _index = -1;
        _raw = ActiveWord = -1;
        _word.Text = "";
        _word.Visibility = Visibility.Hidden;
        _cues = [];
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
                int index = _map.Count;
                label.Background = Brushes.Transparent;
                label.MouseLeftButtonDown += (_, e) =>
                {
                    if (!CanSeek || SeekRequested == null || !ReferenceEquals(lines, _lines)) return;
                    e.Handled = true;
                    // Keep the selected verse in view until the player reports its new position.
                    Hold(index, 1.5);
                    SeekRequested(line.Time);
                };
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

    internal void Sync(double? seconds, double duration = 0)
    {
        if (_labels.Count == 0 || !seconds.HasValue) return;
        int raw = Lyrics.Index(_lines, seconds.Value);
        bool gap = raw < 0 || string.IsNullOrWhiteSpace(_lines[raw].Text);
        int target = raw < 0 ? 0 : Math.Max(0, _map[raw]);
        if (_pending >= 0 && _pending == raw) Follow(target);
        if (_raw != raw)
        {
            _raw = raw;
            ActiveWord = -1;
            _word.Visibility = Visibility.Hidden;
            _cues = gap ? [] : WordTiming.ForLine(_lines, raw, duration);
            if (!gap)
            {
                var label = _labels[target];
                _word.Text = label.Text;
                _word.RenderTransform = label.RenderTransform;
                Canvas.SetTop(_word, _centers[target] - label.DesiredSize.Height / 2);
            }
        }
        double ms = seconds.Value * 1000;
        int word = -1;
        if (!gap && ms < (_lines[raw].End ?? long.MaxValue))
        {
            for (int i = _cues.Length - 1; i >= 0; i--)
            {
                if (_cues[i].Start > ms) continue;
                if (ms < _cues[i].End) word = i;
                break;
            }
        }
        if (word != ActiveWord)
        {
            ActiveWord = word;
            if (word >= 0)
            {
                _spot.PositionStart = _cues[word].Offset;
                _spot.PositionCount = _cues[word].Length;
            }
            _word.Visibility = word < 0 ? Visibility.Hidden : Visibility.Visible;
        }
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
            double strength = distance switch { 0 => gap ? .53 : .61, 1 => .45, 2 => .36, _ => .27 };
            Change(label, OpacityProperty, strength, animate);
            double scale = distance == 0 ? 1 : .88;
            Change((ScaleTransform)label.RenderTransform, ScaleTransform.ScaleXProperty, scale, animate);
            Change((ScaleTransform)label.RenderTransform, ScaleTransform.ScaleYProperty, scale, animate);
        }
        for (int i = Math.Max(0, previous - 2); i <= Math.Min(previous + 2, Count - 1); i++)
            if (Math.Abs(i - target) > 2) Paint(i);
        for (int i = Math.Max(0, target - 2); i <= Math.Min(target + 2, Count - 1); i++) Paint(i);
        if (!_resume.IsEnabled) Move(ViewHeight / 2 - _centers[target], animate);
    }

    private void Hold(int pending, double seconds)
    {
        _pending = pending;
        _resume.Stop();
        _resume.Interval = TimeSpan.FromSeconds(seconds);
        _resume.Start();
    }

    internal void Follow(int? target = null)
    {
        if (!_resume.IsEnabled) return;
        _resume.Stop();
        _pending = -1;
        int index = target ?? _index;
        if (index < 0) return;
        double y = ViewHeight / 2 - _centers[index];
        Move(y, Math.Abs(y - _offset.Y) < ViewHeight * .8);
    }

    private void Wheel(object sender, MouseWheelEventArgs e)
    {
        if (Plain || Count == 0) return;
        e.Handled = true;
        Hold(-1, 6);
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
