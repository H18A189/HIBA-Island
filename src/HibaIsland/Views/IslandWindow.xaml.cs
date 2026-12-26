using System.Diagnostics;
using System.Windows.Input;
using System.Windows.Interop;

namespace HibaIsland.Views;

public partial class IslandWindow : Window
{
    private readonly IslandViewModel _vm;
    private readonly Scenes _scenes;
    private readonly ModuleManager _modules;
    private Preferences _prefs;
    private readonly MusicEdge _edge = new();
    private readonly DispatcherTimer _hover = new();
    private readonly DispatcherTimer _tabs = new() { Interval = TimeSpan.FromMilliseconds(50) };
    private Point _anchor;
    private readonly DispatcherTimer _collapse = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly DispatcherTimer _notice = new() { Interval = TimeSpan.FromSeconds(4) };
    private readonly DispatcherTimer _desktop = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _minute = new();
    private readonly Stopwatch _motion = new();
    private readonly RectangleGeometry _clip = new();
    private Scene? _target;
    private (double Width, double Height, double Radius, double Opacity, double Idle) _from;
    private double _activeInset, _radius;
    private bool _settingsOpen;
    private bool _swapped, _relocating, _hidden, _closed;
    private nint _handle;
    private nint _previousFocus;
    private bool _editing;
    private Display _display = null!;
    private Action<bool>? _sizeHost;

    public bool ManuallyHidden => _hidden;
    internal bool Animating => _motion.IsRunning;
    internal FrameworkElement Surface => Stage;
    internal nint Handle => _handle;

    public IslandWindow(IslandViewModel vm, Preferences prefs, ModuleManager modules)
    {
        _vm = vm;
        _prefs = prefs;
        _modules = modules;
        _scenes = new(vm);
        InitializeComponent();
        DataContext = vm;
        Layer.Clip = _clip;
        Stage.Children.Add(_edge);
        _hover.Tick += (_, _) =>
        {
            _hover.Stop();
            if (!CanWake || Pressed) return;
            if (_tabs.IsEnabled)
            {
                var p = System.Windows.Forms.Cursor.Position;
                var local = Stage.PointFromScreen(new(p.X, p.Y));
                if (!InHoverZone(local, Stage.RenderSize, false, true) || (local - _anchor).Length >= 5) return;
            }
            vm.State.Wake();
        };
        _tabs.Tick += (_, _) => CheckTabs();
        HitZone.MouseEnter += (_, e) =>
        {
            _collapse.Stop();
            if (CanWake) CheckTabs();
            if (!_tabs.IsEnabled) TrackHover(e.GetPosition(Stage));
        };
        HitZone.MouseMove += (_, e) => TrackHover(e.GetPosition(Stage));
        HitZone.MouseLeave += (_, _) =>
        {
            if (!_tabs.IsEnabled) _hover.Stop();
            ScheduleCollapse();
        };
        HitZone.IsMouseCaptureWithinChanged += (_, _) => ScheduleCollapse();
        HitZone.MouseRightButtonUp += (_, e) => { e.Handled = true; vm.Events.Edit(); };
        HitZone.PreviewMouseDown += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.Left && vm.State.Mode is Mode.Idle or Mode.Compact)
            {
                if (Layer.Children.Count > 0 && Layer.Children[0] is Grid grid && grid.Children.Count == 2 &&
                    grid.Children[1] is Button { IsMouseOver: true } && vm.CompactWork != null) return;
                // A short click may arrive before the compact content has faded in.
                e.Handled = true;
                vm.State.Toggle();
                return;
            }
            if (e.ChangedButton != MouseButton.Middle) return;
            e.Handled = true;
            vm.Events.Post(Notice.Example);
        };
        _collapse.Tick += (_, _) =>
        {
            _collapse.Stop();
            if (CanCollapse) vm.State.Leave(_prefs.AutoCollapse);
        };
        _notice.Tick += (_, _) => vm.State.Dismiss();
        _desktop.Tick += (_, _) =>
        {
            RefreshVisibility();
            if (CanWake && !_tabs.IsEnabled) CheckTabs();
        };
        _minute.Tick += (_, _) => UpdateClock();
        vm.State.Changed += OnStateChanged;
        vm.PageChanged += () => { Transition(_scenes.Create()); UpdateModules(); };
        vm.Events.Posted += vm.State.Notify;
        ConnectWork();
        if (vm.Systems != null)
        {
            vm.Systems.Power.Changed += OnPowerChanged;
            vm.Systems.Music.Changed += UpdateEdge;
        }
        SourceInitialized += (_, _) =>
        {
            _handle = new WindowInteropHelper(this).Handle;
            if (vm.Systems != null) vm.Systems.Handle = _handle;
            Desktop.PreventActivation(_handle);
            HwndSource.FromHwnd(_handle)!.AddHook(WindowMessage);
        };
        DpiChanged += (_, _) => SchedulePlacement();
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible) { _toast.Visibility = Visibility.Collapsed; FinishMotion(); EndInput(); CancelHover(); }
            ScheduleCollapse();
            UpdateModules();
        };
        PreviewMouseLeftButtonDown += StartInput;
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && _vm.State.Current?.Panel != null)
            {
                e.Handled = true;
                _vm.State.Dismiss();
            }
        };
        Deactivated += (_, _) => EndInput();
        Closed += (_, _) =>
        {
            _closed = true;
            DisconnectWork();
            CancelHover();
            _edge.Stop();
            if (vm.Systems != null) vm.Systems.Music.Changed -= UpdateEdge;
            _scenes.DetachPanel();
            FinishMotion();
            _desktop.Stop();
            _minute.Stop();
            _notice.Stop();
            _collapse.Stop();
            vm.Events.Posted -= vm.State.Notify;
            vm.State.Changed -= OnStateChanged;
            if (vm.Systems != null) vm.Systems.Power.Changed -= OnPowerChanged;
        };
    }

    private bool CanWake => !_closed && IsVisible && !_settingsOpen && _vm.State.Mode == Mode.Idle;
    private static bool Pressed => System.Windows.Forms.Control.MouseButtons != System.Windows.Forms.MouseButtons.None;

    private void CancelHover()
    {
        _hover.Stop();
        if (!_tabs.IsEnabled) return;
        _tabs.Stop();
        Desktop.PassThrough(_handle, false);
    }

    internal Func<Point, bool> TabStripAt { get; init; } = Desktop.TabStripAt;

    private void CheckTabs()
    {
        if (!CanWake || _prefs.AtBottom || !TabStripAt(Stage.PointToScreen(new(Stage.ActualWidth/2, 0))))
        {
            if (_tabs.IsEnabled) CancelHover();
            return;
        }
        if (!_tabs.IsEnabled)
        {
            _tabs.Start();
            Desktop.PassThrough(_handle, true);
        }
        var p = System.Windows.Forms.Cursor.Position;
        var local = Stage.PointFromScreen(new(p.X, p.Y));
        _tabs.Interval = TimeSpan.FromMilliseconds(Math.Abs(local.X - Stage.ActualWidth/2) < 160 &&
            Math.Abs(local.Y) < 65 ? 40 : 120);
        TrackHover(local);
    }

    internal static bool InHoverZone(Point p, Size size, bool bottom, bool tabs)
    {
        double y = bottom ? size.Height - p.Y : p.Y;
        return Math.Abs(p.X - size.Width/2) <= size.Width * .32 &&
            y >= -.5 && y <= Math.Min(tabs ? 4 : 9, size.Height);
    }

    internal void TrackHover(Point p)
    {
        if (!CanWake || Pressed || !InHoverZone(p, Stage.RenderSize, _prefs.AtBottom, _tabs.IsEnabled))
        {
            _hover.Stop();
            return;
        }
        if (_hover.IsEnabled && (p - _anchor).Length < 5) return;
        _anchor = p;
        _hover.Stop();
        _hover.Interval = TimeSpan.FromMilliseconds(_prefs.HoverDelayMs);
        _hover.Start();
    }

    private void UpdateEdge()
    {
        if (_closed) return;
        bool playing = _vm.Systems is { } systems && systems["music"].Running && systems.Music.Current?.Playing == true;
        if (_vm.State.Playing != playing)
        {
            _vm.State.SetPlayback(playing);
            if (_vm.State.Tracking) WorkChanged();
            if (_target != null) UpdateGrip(_target);
            ScheduleCollapse();
        }
        _vm.RefreshTemperature();
        if (!IsVisible || _vm.Systems?.Music is not { } music || !_vm.Systems["music"].Running)
        {
            _edge.Stop();
            return;
        }
        _edge.Update(_prefs, _vm.State.Mode is Mode.Idle or Mode.Compact, music.Current?.Playing == true,
            music.Selected?.Id, music.Cover, music.Swatches);
    }

    private bool _timerActive;
    private void OnPowerChanged()
    {
        bool active = _vm.Systems?.Power.Scheduled != null;
        if (active == _timerActive) return;
        _timerActive = active;
        if (!_closed && _target != null && _vm.State.Mode == Mode.Compact) Transition(_scenes.Create());
    }

    private void StartInput(object sender, MouseButtonEventArgs e)
    {
        if (_vm.State.Current?.Panel == null) return;
        for (var node = e.OriginalSource as DependencyObject; node is Visual; node = VisualTreeHelper.GetParent(node))
        {
            if (node is not TextBox field) continue;
            if (!_editing)
            {
                _previousFocus = Desktop.GetForegroundWindow();
                _editing = true;
                Desktop.AllowTextInput(_handle);
                Activate();
            }
            field.Focus();
            break;
        }
    }

    private void EndInput()
    {
        if (!_editing) return;
        _editing = false;
        if (Desktop.GetForegroundWindow() == _handle && _previousFocus != 0)
            Desktop.SetForegroundWindow(_previousFocus);
        Desktop.PreventActivation(_handle);
    }

    private void UpdateModules()
    {
        if (_vm.Systems == null || _closed) return;
        string? panel = IsVisible ? _vm.State.Current?.Panel : null;
        List<string> ids = [];
        if (panel != null) ids.Add(panel);
        else if (IsVisible && _vm.State.Mode == Mode.Expanded)
            foreach (var column in _vm.Page.Columns)
            {
                ids.Add(column.First.Id);
                if (column.Second != null) ids.Add(column.Second.Id);
            }
        _vm.Systems.Show(ids, panel, IsVisible);
        UpdateEdge();
    }

    private nint WindowMessage(nint hwnd, int message, nint w, nint l, ref bool handled)
    {
        switch (message)
        {
            case 0x0021: // WM_MOUSEACTIVATE
                handled = true;
                return 3; // MA_NOACTIVATE, deliver the click
            case 0x007E: // WM_DISPLAYCHANGE
            case 0x001A: // WM_SETTINGCHANGE
                SchedulePlacement();
                break;
        }
        return 0;
    }

    public void Start()
    {
        new WindowInteropHelper(this).EnsureHandle();
        UpdateClock();
        Apply(_prefs);
    }

    private void UpdateClock()
    {
        _vm.Tick();
        _minute.Interval = TimeSpan.FromSeconds(60 - DateTime.Now.Second);
        _minute.Start();
    }

    private void SchedulePlacement()
    {
        if (_relocating || _closed) return;
        _relocating = true;
        Dispatcher.InvokeAsync(() =>
        {
            _relocating = false;
            if (!_closed) Apply(_prefs);
        }, DispatcherPriority.Background);
    }

    public void Apply(Preferences prefs)
    {
        CancelHover();
        _prefs = prefs;
        Palette.Apply(prefs);
        _display = Desktop.Resolve(prefs.Monitor);
        var work = _display.Work;
        // Move to the intended display first so Windows reports that display's DPI.
        if (System.Windows.Forms.Screen.FromHandle(_handle).DeviceName != _display.Name)
            Desktop.Place(_handle, _display, 320, 190, 0, prefs.AtBottom);
        double dpi = Desktop.GetDpiForWindow(_handle) / 96d;
        double scale = Math.Min(prefs.Scale / 100d, (work.Width - 16) / (820 * dpi));
        Scale.ScaleX = Scale.ScaleY = scale;
        Stage.VerticalAlignment = prefs.AtBottom ? VerticalAlignment.Bottom : VerticalAlignment.Top;
        EdgeGrip.VerticalAlignment = Stage.VerticalAlignment;
        Notch.Background = new SolidColorBrush(Palette.ColorOf(prefs.NotchColor));
        _vm.State.ConfigureIdle(prefs.IdleEnabled);
        double px = scale * dpi;
        var active = _modules.Apply(prefs.Tiles);
        _vm.Arrange(active, Math.Min(1350, (work.Width - 20) / px));
        _vm.WeatherMotion = prefs.WeatherMotion && SystemParameters.ClientAreaAnimation;
        _vm.Weather?.Configure(prefs, _vm.Enabled("weather"));
        _scenes.Invalidate(prefs);
        _configuringWork = true;
        _vm.Work?.Configure(prefs, _vm.Enabled("chat"));
        _vm.State.SetTracking(_vm.CompactWork != null);
        _workLayout = WorkLayout();
        _configuringWork = false;
        int width = (int)Math.Ceiling(Math.Max(820, _vm.Pages.Max(p => p.Width)) * px) + 4;
        // Keep the HWND fixed while the visible surface moves between edge and saved inset.
        var placement = _display;
        int extra = 0;
        if (prefs.IdleEnabled && !prefs.AtBottom)
        {
            extra = work.Top - _display.Bounds.Top;
            placement = _display with { Work = System.Drawing.Rectangle.FromLTRB(
                work.Left, _display.Bounds.Top, work.Right, work.Bottom) };
        }
        _activeInset = prefs.IdleEnabled ? prefs.Offset + extra / dpi : 0;
        _scenes.MusicScale = Math.Clamp(Math.Min((work.Width - 32) / (px * Scenes.MusicWidth),
            (work.Height - (prefs.Offset + 12) * dpi) / (px * (Scenes.MusicHeight + 12))), .01, 1);
        _scenes.WeatherScale = Math.Clamp(Math.Min((work.Width-32)/(px*720),
            (work.Height-(prefs.Offset+12)*dpi)/(px*642)),.01,1);
        EdgeGrip.Width = prefs.NotchWidth * scale;
        EdgeGrip.Height = Math.Min(prefs.NotchHeight * scale, _activeInset + (prefs.AtBottom ? 5 : 0));
        FinishMotion();
        bool? large = null;
        _sizeHost = music =>
        {
            if (large == music) return;
            large = music;
            bool weather = _vm.State.Current?.Panel == "weather";
            double height = weather ? 642 * _scenes.WeatherScale : music ? Math.Max(252, Scenes.MusicHeight * _scenes.MusicScale + 12) : 252;
            int w = weather ? Math.Max(width,(int)Math.Ceiling(720 * _scenes.WeatherScale * px)+32) : music ? Math.Max(width, (int)Math.Ceiling(Scenes.MusicWidth * _scenes.MusicScale * px) + 32) : width;
            Desktop.Place(_handle, placement, w, (int)Math.Ceiling(height * px + (6 + _activeInset) * dpi),
                prefs.IdleEnabled ? 0 : (int)Math.Round(prefs.Offset * dpi), prefs.AtBottom);
        };
        _target = _scenes.Create();
        ShowScene(_target);
        ScheduleCollapse();
        _desktop.IsEnabled = prefs.HideInFullscreen || prefs.IdleEnabled;
        if (CanWake) CheckTabs();
        RefreshVisibility();
        UpdateModules();
        Dispatcher.InvokeAsync(() => { if (!_closed) _scenes.PreparePage(); }, DispatcherPriority.ApplicationIdle);
    }

    public void SetHidden(bool hidden)
    {
        _hidden = hidden;
        RefreshVisibility();
    }

    private void RefreshVisibility()
    {
        if (_closed) return;
        bool visible = !_hidden && (!_prefs.HideInFullscreen || !Desktop.IsFullscreen(_display, _handle, Desktop.GetForegroundWindow()));
        if (visible && !IsVisible) { UpdateClock(); Show(); }
        if (!visible && IsVisible) Hide();
    }

    public void SetSettingsOpen(bool open)
    {
        _settingsOpen = open;
        if (open) CancelHover();
        ScheduleCollapse();
    }

    private bool CanCollapse => !_closed && IsVisible && !_settingsOpen && !_editing &&
        !HitZone.IsMouseOver && !HitZone.IsMouseCaptureWithin && _vm.State.Mode switch
        {
            Mode.Compact => _prefs.IdleEnabled && !_vm.State.Busy,
            Mode.Expanded => _prefs.AutoCollapse,
            _ => false
        };

    private void ScheduleCollapse()
    {
        _collapse.Stop();
        if (!CanCollapse) return;
        _collapse.Interval = TimeSpan.FromMilliseconds(_prefs.IdleEnabled ? _prefs.IdleDelayMs : 3000);
        _collapse.Start();
    }

    private void OnStateChanged()
    {
        _workLayout = WorkLayout();
        _toast.Visibility = Visibility.Collapsed;
        EndInput();
        _notice.Stop();
        CancelHover();
        if (_vm.State.Current is { Panel: null } n)
        {
            _notice.Interval = TimeSpan.FromSeconds(n.IsDetail ? 6 : 4);
            _notice.Start();
        }
        ScheduleCollapse();
        Transition(_scenes.Create());
        UpdateModules();
    }

    private void Transition(Scene next)
    {
        if (_vm.State.Current?.Panel is "music" or "chat" or "weather") _sizeHost?.Invoke(true);
        _compactResize = _target?.Height == 44 && next.Height == 44 && Stage.Height == 44 &&
            _vm.State.Mode == Mode.Compact && Layer.Opacity == 1;
        _fromCover = _edge.CoverOffset;
        _target = next;
        if (!IsVisible || !SystemParameters.ClientAreaAnimation)
        {
            FinishMotion();
            ShowScene(next);
            return;
        }
        _from = (Stage.Width, Stage.Height, _radius, Layer.Opacity, Notch.Opacity);
        UpdateGrip(next);
        _swapped = false;
        if (!_motion.IsRunning) CompositionTarget.Rendering += RenderFrame;
        _motion.Restart();
    }

    private void RenderFrame(object? sender, EventArgs e)
    {
        if (_target is not { } target) return;
        double t = Math.Clamp(_motion.Elapsed.TotalMilliseconds / _prefs.AnimationMs, 0, 1);
        if (t >= 1) { FinishMotion(); return; }
        // Keep the text at its natural width. Fade before changing the visual tree.
        double phase = Math.Clamp((t - .12) / .86, 0, 1);
        double k = 1 - Math.Pow(1 - phase, 4) * (1 + 4 * phase);
        double Mix(double a, double b) => a + (b - a) * k;
        _edge.CoverOffset = Mix(_fromCover, CoverOffset(target));
        ResizeGlass(Mix(_from.Width, target.Width), Mix(_from.Height, target.Height),
            Mix(_from.Radius, target.Radius), Mix(_from.Idle, target.Idle ? 1 : 0));
        if (_compactResize)
        {
            // Keep the clock and hit surface at natural scale while the two edges move.
            if (!_swapped && t >= .32) { Mount(target); _swapped = true; }
            Layer.Width = Stage.Width;
            _clip.Rect = new(0,0,Stage.Width,44);
            if (Layer.Children[0] is Grid row && row.Children.Count == 2 && row.Children[1] is Button badge)
                badge.Opacity = _swapped ? Math.Clamp((t - .52) / .46,0,1) : Math.Max(0,1 - t / .32);
            return;
        }
        if (t < .18)
        {
            Layer.Opacity = _from.Opacity * (1 - t / .18);
            return;
        }
        if (!_swapped) { Mount(target); _swapped = true; }
        double fade = Math.Clamp((t - .34) / .63, 0, 1);
        Layer.Opacity = fade * fade * (3 - 2 * fade);
        ContentScale.ScaleX = Math.Min(1, Stage.Width / target.Width);
        ContentScale.ScaleY = Math.Min(1, Stage.Height / target.Height);
    }

    private void Mount(Scene scene)
    {
        Layer.Children.Clear();
        Layer.Width = scene.Width;
        Layer.Height = scene.Height;
        Layer.HorizontalAlignment = HorizontalAlignment.Center;
        Layer.VerticalAlignment = VerticalAlignment.Center;
        _clip.Rect = new(0, 0, scene.Width, scene.Height);
        _clip.RadiusX = _clip.RadiusY = scene.Radius;
        Layer.Children.Add(scene.Content);
    }

    private void UpdateGrip(Scene scene)
    {
        // Only the original notch footprint remains clickable when the active pill moves away.
        EdgeGrip.Visibility = _prefs.IdleEnabled && !_vm.State.Busy && EdgeGrip.Height > 0 && _vm.State.Mode == Mode.Compact
            ? Visibility.Visible : Visibility.Collapsed;
        Stage.Cursor = scene.Idle ? Cursors.Hand : null;
    }

    private void ResizeGlass(double width, double height, double radius, double idle)
    {
        Stage.Width = width;
        Stage.Height = height;
        _radius = radius;
        double flat = radius * (1 - idle);
        var corners = _prefs.AtBottom ? new CornerRadius(radius, radius, flat, flat)
            : new CornerRadius(flat, flat, radius, radius);
        _edge.Corners = corners;
        Notch.CornerRadius = Glass.CornerRadius = Shadow.CornerRadius = corners;
        Notch.Opacity = idle;
        Glass.Opacity = Shadow.Opacity = 1 - idle;
        double gap = (_activeInset + (_prefs.AtBottom ? 5 : 0)) * (1 - idle);
        Stage.Margin = _prefs.AtBottom ? new(0, 0, 0, gap) : new(0, gap, 0, 0);
    }

    private void ShowScene(Scene scene)
    {
        if (!_closed) _sizeHost?.Invoke(_vm.State.Current?.Panel is "music" or "chat" or "weather");
        _edge.CoverOffset = CoverOffset(scene);
        ResizeGlass(scene.Width, scene.Height, scene.Radius, scene.Idle ? 1 : 0);
        UpdateGrip(scene);
        if (Layer.Children.Count == 0 || Layer.Children[0] != scene.Content) Mount(scene);
        Layer.Width = scene.Width;
        _clip.Rect = new(0,0,scene.Width,scene.Height);
        if (scene.Height == 44 && scene.Content is Grid row && row.Children.Count == 2 && row.Children[1] is Button badge)
            badge.Opacity = 1;
        Layer.Opacity = ContentScale.ScaleX = ContentScale.ScaleY = 1;
    }

    private void FinishMotion()
    {
        if (!_motion.IsRunning) return;
        CompositionTarget.Rendering -= RenderFrame;
        _motion.Reset();
        if (_target != null) ShowScene(_target);
    }
}
