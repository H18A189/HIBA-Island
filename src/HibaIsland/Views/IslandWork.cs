namespace HibaIsland.Views;

public partial class IslandWindow
{
    private bool _configuringWork, _compactResize;
    private (bool Badge, bool Label, bool Music, bool List, bool Plan) _workLayout;
    private double _fromCover;
    private readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(2.6) };
    private readonly Border _toast = new()
    {
        Visibility = Visibility.Collapsed, IsHitTestVisible = false, CornerRadius = new(14),
        Background = Brushes.Black, HorizontalAlignment = HorizontalAlignment.Center,
        Padding = new(14,5,14,5)
    };

    private void ConnectWork()
    {
        HitZone.Children.Add(_toast);
        _toastTimer.Tick += (_,_) => { _toastTimer.Stop(); _toast.Visibility = Visibility.Collapsed; };
        if (_vm.Weather is { } weather)
        {
            weather.Changed += _vm.RefreshTemperature;
            weather.Alert += _vm.Events.PostWeather;
            _vm.Events.WeatherNotice += WeatherToast;
        }
        if (_vm.Work is not { } monitor) return;
        monitor.Changed += WorkChanged;
        monitor.Alert += _vm.Events.PostActivity;
        _vm.Events.Activity += ShowActivity;
    }

    private void DisconnectWork()
    {
        _toastTimer.Stop();
        if (_vm.Weather is { } weather)
        {
            weather.Changed -= _vm.RefreshTemperature;
            weather.Alert -= _vm.Events.PostWeather;
            _vm.Events.WeatherNotice -= WeatherToast;
            weather.Dispose();
        }
        if (_vm.Work is not { } monitor) return;
        monitor.Changed -= WorkChanged;
        monitor.Alert -= _vm.Events.PostActivity;
        _vm.Events.Activity -= ShowActivity;
        monitor.Dispose();
    }

    private void WeatherToast(string text)
    {
        if (!_toastTimer.IsEnabled && !Desktop.IsFullscreen(_display,_handle,Desktop.GetForegroundWindow()))
            Toast(text,6);
    }

    private void ShowActivity(BackgroundWork work) => Toast(work.Source + "   ·   " + work.Status,2.6);

    private void Toast(string text,double seconds)
    {
        if (!IsVisible || _vm.State.Mode is not (Mode.Compact or Mode.Idle)) return;
        _toast.Child = new TextBlock { Foreground = Brushes.White, FontSize = 12,
            Text = text };
        double gap = _activeInset + 52 * Scale.ScaleY + 6;
        _toast.VerticalAlignment = Stage.VerticalAlignment;
        _toast.Margin = _prefs.AtBottom ? new(0,0,0,gap) : new(0,gap,0,0);
        _toast.Visibility = Visibility.Visible;
        _toastTimer.Stop();
        _toastTimer.Interval = TimeSpan.FromSeconds(seconds);
        _toastTimer.Start();
    }

    private (bool Badge, bool Label, bool Music, bool List, bool Plan) WorkLayout() =>
        (_vm.CompactWork != null, _vm.CompactWork?.Caption.Length > 0 && _prefs.CodexTitle,
         _vm.State.Playing, _vm.Work?.Items.Length > 1, _vm.Work?.Items.Any(t => t.Steps?.Length > 0) == true);

    private double CoverOffset(Scene scene) => _vm.State.Mode == Mode.Compact && _vm.State.Tracking &&
        _vm.State.Playing ? scene.Width > 330 ? 112 : 43 : 0;

    private void WorkChanged()
    {
        if (_configuringWork || _closed) return;
        var before = _workLayout;
        var after = _workLayout = WorkLayout();
        var mode = _vm.State.Mode;
        _vm.State.SetTracking(after.Badge);
        if (_target == null) return;
        if ((mode == Mode.Compact && (before.Badge, before.Label, before.Music) !=
            (after.Badge, after.Label, after.Music)) ||
            (_vm.State.Current?.Panel == "chat" && (before.Plan, before.List) != (after.Plan, after.List)))
            Transition(_scenes.Create());
        UpdateGrip(_target);
        ScheduleCollapse();
    }
}
