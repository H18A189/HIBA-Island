using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace HibaIsland.Views;

internal sealed class WorkRing : Grid
{
    private readonly Ellipse _arc;
    private readonly TextBlock _label;
    private readonly RotateTransform _spin = new(-90);
    private readonly double _length;
    private double _progress;
    private bool _animate;
    private int _motion;
    private string? _id;
    internal WorkRing(double size)
    {
        Width = Height = size;
        double stroke = size < 40 ? 2.6 : 4;
        _length = Math.PI * (size - stroke) / stroke;
        Children.Add(new Ellipse { Stroke = new SolidColorBrush(Color.FromArgb(52, 163,184,199)), StrokeThickness = stroke });
        _arc = new Ellipse { StrokeThickness = stroke, RenderTransformOrigin = new(.5,.5), RenderTransform = _spin };
        Children.Add(_arc);
        _label = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            FontWeight = FontWeights.SemiBold };
        Children.Add(_label);
        IsVisibleChanged += (_, _) => Spin();
    }

    private void Spin()
    {
        _spin.BeginAnimation(RotateTransform.AngleProperty, IsVisible && _animate && _motion > 0 &&
            SystemParameters.ClientAreaAnimation ? new DoubleAnimation(-90,270,
            TimeSpan.FromSeconds(3.2 - .021 * _motion)) { RepeatBehavior = RepeatBehavior.Forever } : null);
    }

    internal void Update(BackgroundWork? item, Preferences options)
    {
        var phase = item?.Phase;
        var color = new SolidColorBrush(Palette.ColorOf(phase switch
        {
            WorkPhase.Waiting => "#FFD071", WorkPhase.Failed => "#FF737F", _ => "#88E0BB"
        }));
        _arc.Stroke = color;
        _label.Foreground = item == null ? Brushes.Gray : color;
        int? progress = phase == WorkPhase.Running ? item?.Progress : null;
        _label.FontSize = Width * (progress == null ? .49 : .32);
        _label.Text = phase switch
        {
            WorkPhase.Done => "✓", WorkPhase.Waiting => "Ⅱ", WorkPhase.Failed => "!", null => "•",
            _ => progress.HasValue && options.CodexPercent ? progress + (Width >= 40 ? "%" : "") : ""
        };
        bool spin = phase == WorkPhase.Running && progress == null;
        if (_animate != spin || _motion != options.CodexMotion)
        {
            _animate = spin;
            _motion = options.CodexMotion;
            Spin();
        }
        double value = item == null ? 0 : spin ? .34 : progress / 100d ?? 1;
        _arc.StrokeDashArray = new() { _length, _length + 1 };
        double offset = _length * (1 - value);
        var tween = !spin && progress.HasValue && _id == item?.Id && _motion > 0 && SystemParameters.ClientAreaAnimation
            ? new DoubleAnimation(_length * (1 - _progress), offset, TimeSpan.FromMilliseconds(120 + _motion * 3)) : null;
        _arc.StrokeDashOffset = offset;
        _arc.BeginAnimation(Shape.StrokeDashOffsetProperty, tween);
        _progress = value;
        _id = item?.Id;
    }
}
