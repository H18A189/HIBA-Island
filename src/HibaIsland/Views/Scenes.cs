using System.Windows.Data;
using System.Windows.Shapes;
using System.Windows.Automation;
using static HibaIsland.Views.Palette;
using ShapePath = System.Windows.Shapes.Path;

namespace HibaIsland.Views;

internal record Scene(FrameworkElement Content, double Width, double Height, double Radius, bool Idle = false);

internal sealed partial class Scenes(IslandViewModel vm)
{
    // Keep only the current layout. A theme, module or display change invalidates all its visuals.
    private readonly Dictionary<int, Scene> _pages = [];
    private Scene? _compact;
    private Scene? _music;
    internal double MusicScale { get; set; } = 1;
    internal const double MusicWidth = 1000, MusicHeight = 526;
    private Scene _notch = null!;
    private bool _timed;

    public void Invalidate(Preferences prefs)
    {
        _notch = new(Face(prefs.NotchWidth, prefs.NotchHeight, ColorOf(prefs.NotchColor)), prefs.NotchWidth, prefs.NotchHeight, Math.Min(prefs.NotchHeight * .8, 18), true);
        _compact = null;
        _music = null;
        _pages.Clear();
    }

    public void PreparePage()
    {
        if (_pages.ContainsKey(vm.PageIndex)) return;
        var page = Expanded();
        page.Content.DataContext = vm;
        page.Content.Measure(new(page.Width, page.Height));
        _pages.Add(vm.PageIndex, page);
    }

    private static TextBlock Text(string text, double size = 13, string brush = "Ink", bool bold = false) => new()
    {
        Text = text, FontSize = size, Foreground = Brush(brush),
        FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
        VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.NoWrap
    };

    private static TextBlock ClockText(string property, double size, bool bold)
    {
        var label = Text("", size, bold ? "Ink" : "Muted", bold);
        label.SetBinding(TextBlock.TextProperty, new Binding(property));
        return label;
    }

    private static FrameworkElement Icon(string id, string color, double size = 22)
    {
        var drawing = new Canvas { Width = 24, Height = 24 };
        drawing.Children.Add(new ShapePath
        {
            Data = (Geometry)Application.Current.FindResource(id), Stroke = Brush(color),
            StrokeThickness = id == "Pause" ? 3 : 1.65,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round
        });
        return new Viewbox { Width = size, Height = size, Child = drawing };
    }

    private static StackPanel Stack(Orientation orientation, double gap, params FrameworkElement[] items)
    {
        var stack = new StackPanel { Orientation = orientation, VerticalAlignment = VerticalAlignment.Center };
        foreach (var child in items)
        {
            if (stack.Children.Count != 0)
                child.Margin = orientation == Orientation.Horizontal ? new(gap, 0, 0, 0) : new(0, gap, 0, 0);
            stack.Children.Add(child);
        }
        return stack;
    }

    private static StackPanel Row(double gap, params FrameworkElement[] children) => Stack(Orientation.Horizontal, gap, children);
    private static StackPanel Col(double gap, params FrameworkElement[] children) => Stack(Orientation.Vertical, gap, children);

    private static T Center<T>(T element) where T : FrameworkElement
    {
        element.HorizontalAlignment = HorizontalAlignment.Center;
        return element;
    }

    private static Border Box(FrameworkElement? child, double w, double h, string color, double radius = 12) =>
        new() { Width = w, Height = h, CornerRadius = new(radius), Background = Brush(color), Child = child,
            VerticalAlignment = VerticalAlignment.Center };

    private static Grid Ends(FrameworkElement left, FrameworkElement right)
    {
        left.HorizontalAlignment = HorizontalAlignment.Left;
        right.HorizontalAlignment = HorizontalAlignment.Right;
        return new Grid { Children = { left, right } };
    }

    private static Button Button(FrameworkElement content, string label, Action click, string? fill = "Tile")
    {
        var button = new Button
        {
            Content = content, Style = (Style)Application.Current.FindResource("IslandButton"),
            Padding = new(0), ToolTip = label, Background = fill == null ? Brushes.Transparent : Brush(fill)
        };
        if (fill == null) button.BorderThickness = new(0);
        AutomationProperties.SetName(button, label);
        button.Click += (_, _) => click();
        return button;
    }

    private static Button Mini(string icon, string label, Action click, int w = 36)
    {
        var b = Button(Center(Icon(icon, "Muted", 18)), label, click, "Chip");
        b.Width = w;
        b.Height = 28;
        return b;
    }

    private static Border Demo() => Box(Center(Text("ДЕМО", 10, "Mint", true)), 45, 19, "Inset", 9);

    public Scene Create()
    {
        DetachPanel();
        if (vm.State.Mode == Mode.Idle) return _notch;
        if (vm.State.Current is { } notice)
        {
            if (notice.Panel == "weather" && vm.Weather != null) return WeatherPanel(vm.Weather);
            if (notice.Panel == "chat") return ChatPanel();
            if (notice.Panel == "music" && vm.Systems != null)
                return _music ??= new(new Viewbox
                {
                    Child = new Grid { Width = MusicWidth, Height = MusicHeight,
                        Children = { Center(MusicView(990, true, true)) } }
                }, MusicWidth * MusicScale, MusicHeight * MusicScale, 30 * MusicScale);
            return notice.Panel is { } panel && vm.Systems != null ? SystemPanel(panel) : Contextual(notice);
        }
        if (vm.State.Mode == Mode.Compact)
        {
            bool timed = vm.Systems?.Power.Scheduled != null;
            if (timed != _timed) { _compact = null; _timed = timed; }
            if (vm.CompactWork != null) return Compact();
            return _compact ??= Compact();
        }
        PreparePage();
        return _pages[vm.PageIndex];
    }

    private static Grid Face(double width, double height, Color? idle = null)
    {
        var clock = Center(ClockText("Time", Math.Min(17, Math.Min(height * .69, width * .14)), true));
        var ink = idle is Color c && .299*c.R + .587*c.G + .114*c.B > 155 ? Brushes.Black : Brushes.White;
        clock.Foreground = ink;
        var forecast = ClockText(nameof(IslandViewModel.Temperature), Math.Min(clock.FontSize, width * .085), false);
        if (idle != null) forecast.Visibility = Visibility.Collapsed;
        forecast.Foreground = ink;
        forecast.HorizontalAlignment = HorizontalAlignment.Right;
        forecast.Margin = new(0, 0, Math.Min(width * .07, height * .45), 0);
        return new Grid { Height = height, Background = idle == null ? Brushes.Black : Brushes.Transparent,
            Children = { clock, forecast } };
    }

    private Scene Compact()
    {
        var work = vm.CompactWork;
        bool label = work?.Caption.Length > 0 && vm.Work!.Options.CodexTitle;
        double width = work == null ? 260 : vm.State.Playing ? label ? 410 : 286 : label ? 330 : 260;
        var face = Face(width,44);
        face.Background = Brushes.Transparent;
        var capsule = new Border { Background = Brushes.Black, CornerRadius = new(22), Child = face };
        var open = Button(capsule, _timed ? "Раскрыть   •   Отменить таймер можно в трее или в блоке «Питание»" :
            "Раскрыть   •   ПКМ  Настройки   •   Средняя кнопка  Демособытие", vm.State.Toggle, null);
        if (work == null) return new(open, width, 44, 22);
        var badge = Badge(label,vm.State.Playing);
        return new(new Grid { Children = { open, badge } },width,44,22);
    }

    private Scene Contextual(Notice notice)
    {
        var icon = Box(Icon(notice.Icon, notice.Accent), 42, 42, "Chip", 13);
        var title = Row(8, Text(notice.Title, 15, "Ink", true));
        if (notice.Demo) title.Children.Add(new Border { Margin = new(8,0,0,0), Child = Demo() });
        var copy = Col(2, title, Text(notice.Body, 13, "Muted"));
        var action = Button(Center(Text(notice.IsDetail ? "Назад" : "Готово", 13, "Ink", true)),
            "Вернуться", vm.State.Dismiss, "Chip");
        action.Width = 88;
        action.Height = 34;
        var group = Row(14, icon, copy);
        group.Measure(new(double.PositiveInfinity, 60));
        var width = Math.Max(476, Math.Ceiling(group.DesiredSize.Width) + 144);
        var content = Ends(group, action);
        content.Margin = new(14, 0, 14, 0);
        return new(content, width, notice.IsDetail ? 74 : 62, 31);
    }

    private FrameworkElement Clock()
    {
        var controls = Row(6, Mini("Collapse", "Свернуть", vm.State.Toggle),
            Mini("Sliders", "Настройки и блоки", vm.Events.Edit));
        FrameworkElement footer = vm.Pages.Count > 1
            ? Row(4, Mini("Left", "Предыдущая страница", () => vm.Move(-1), 26),
                Text($"{vm.PageIndex + 1} / {vm.Pages.Count}", 12, "Mint", true),
                Mini("Right", "Следующая страница", () => vm.Move(1), 26))
            : Row(7, Icon("Wave","Mint",16), Text("HIBA", 11, "Muted", true));
        var time = Col(0, Center(ClockText("Time", 32, true)), Center(ClockText("Date", 12, false)));
        var clock = Col(10, Center(Button(time, "Свернуть", vm.State.Toggle, null)), Center(controls), Center(footer));
        clock.Width = IslandPage.Clock;
        return clock;
    }

    private Scene Expanded()
    {
        var page = vm.Page;
        var columns = new List<FrameworkElement>();
        foreach (var c in page.Columns)
        {
            var top = Card(c.First, c.Width, c.Tall);
            if (c.Second != null) columns.Add(Col(8, top, Card(c.Second, c.Width, false)));
            else columns.Add(top);
        }
        columns.Insert(columns.Count / 2, Clock());
        return new(Center(Row(IslandPage.Gap, columns.ToArray())), page.Width, 178, 32);
    }

    private FrameworkElement Card(Tile tile, int w, bool tall)
    {
        try
        {
            if (tile.Id == "weather" && vm.Weather != null) return WeatherTile(tile,w,tall,vm.Weather);
            if (tile.Id == "chat") return ChatTile(tile,w,tall);
            if (tile.Id == "music" && vm.Systems != null) return MusicView(w, tall, false);
            FrameworkElement text = tile.Live ? LiveCard(tile, w, tall) : (tile.Id, tall) switch
            {
                ("network", false) => Metric(tile),
                _ => Generic(tile, tall, w)
            };
            if (!tile.Live)
            {
                var mark = Text("ДЕМО", 9, "Mint", true);
                mark.HorizontalAlignment = HorizontalAlignment.Right;
                mark.VerticalAlignment = VerticalAlignment.Top;
                mark.Margin = new(0, 5, 0, 0);
                text = new Grid { Height = tall ? 154 : 72, Children = { text, mark } };
            }
            var button = Button(text, tile.Title + (tile.Live ? "" : "   ·   Демо"), () => vm.Events.Post(Notice.For(tile)));
            button.Width = w;
            button.Height = tall ? 156 : 74;
            button.Padding = new(12, 0, 12, 0);
            return button;
        }
        catch (Exception ex)
        {
            Diagnostics.Report(ex);
            return Box(Center(Text("Недоступно", 13, "Muted")), w, tall ? 156 : 74, "Tile", 16);
        }
    }

    private static FrameworkElement Metric(Tile tile)
    {
        return Col(1, Row(7, Icon(tile.Icon, "Muted", 17), Text(tile.Title, 13, "Muted")),
            Row(7, Text("↓24.8", 22, "Mint", true), Text("Мбит/с", 12, "Muted")));
    }

    private static FrameworkElement Generic(Tile tile, bool tall, int w)
    {
        string heading = tile.Title;
        var icon = Box(Icon(tile.Icon, tile.Accent), 42, 42, "Inset");
        FrameworkElement indicator = tile.Id switch
        {
            "vpn" => Box(new Border { Child = Box(null, 12, 12, "OnAccent", 6),
                HorizontalAlignment = HorizontalAlignment.Right, Margin = new(0, 0, 4, 0) }, 32, 18, "Mint", 10),
            "telegram" => Box(Center(Text("3", 13, "OnAccent", true)), 23, 23, "Sky"),
            _ => Icon(tile.Id == "chat" ? "Arrow" : "Right", "Muted", 16)
        };
        var body = Col(3, Text(heading, 16, "Ink", true), Text(tile.Caption, 12, "Muted"));
        if (!tall) return Ends(Row(11, icon, body), indicator);
        var detail = Text(tile.Detail, 12, "Muted");
        detail.TextWrapping = TextWrapping.Wrap;
        detail.Width = w - 26;
        return Col(8, Ends(icon, indicator), Text(heading, 17, "Ink", true), detail);
    }

    private static FrameworkElement Bar(double value, double width, int height = 5)
    {
        var progress = Box(null, value * width, height, "Fill", 3);
        progress.HorizontalAlignment = HorizontalAlignment.Left;
        return Box(progress, width, height, "Bar", 3);
    }

    private FrameworkElement LiveCard(Tile tile, int w, bool tall)
    {
        if (vm.Systems == null) return Text("Недоступно", 13, "Muted");
        var source = vm.Systems[tile.Id];
        TextBlock Field(string property, double size, double width, bool strong = false)
        {
            var text = Text("", size, strong ? "Ink" : "Muted", strong);
            text.Width = width;
            text.TextTrimming = TextTrimming.CharacterEllipsis;
            text.SetBinding(TextBlock.TextProperty, new Binding(property) { Source = source });
            return text;
        }
        FrameworkElement Gauge(string label, string property)
        {
            var name = Text(label, 12, "Muted");
            name.Width = 34;
            var number = Text("", 13, "Ink", true);
            number.Width = 40;
            number.SetBinding(TextBlock.TextProperty, new Binding(property)
                { Source = source, TargetNullValue = "—", StringFormat = "{0}%" });
            number.TextAlignment = TextAlignment.Right;
            var fill = Box(null, w - 120, 5, "Fill", 3);
            var scale = new ScaleTransform();
            BindingOperations.SetBinding(scale, ScaleTransform.ScaleXProperty,
                new Binding(property + "Scale") { Source = source });
            fill.RenderTransform = scale;
            return Row(10, name, Box(fill, w - 120, 5, "Bar", 3), number);
        }
        if (tile.Id == "system" && tall)
            return Col(14, Row(8, Icon("Pulse", "Muted", 18), Text("Система", 14, "Muted")),
                Gauge("CPU", "Cpu"), Gauge("GPU", "Gpu"), Gauge("RAM", "Ram"));
        var head = Row(7, Icon(tile.Icon, tile.Accent, 17), Text(tile.Title, 13, "Muted"));
        if (tile.Id == "sound")
        {
            var body = Row(6, Field("Value", 21, 60, true), Field("Caption", 12, w - 92));
            return tall ? Col(10, head, body, Field("Info", 12, w - 26)) : Col(1, head, body);
        }
        if (tall) return Col(12, head, Field("Caption", 15, w - 26, true), Field("Info", 12, w - 26));
        return Row(10, Box(Icon(tile.Icon, tile.Accent), 38, 40, "Inset"),
            Col(3, Text(tile.Title, 15, "Ink", true), Field("Caption", 12, w - 75)));
    }
}
