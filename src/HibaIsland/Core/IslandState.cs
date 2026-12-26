namespace HibaIsland.Core;

public enum Mode { Compact, Expanded, Contextual, Idle }
public record Notice(string Title, string Body, string Icon, string Accent, bool IsDetail = false,
    string? Panel = null, bool Demo = true)
{
    public static Notice Example => new("Steam · Обновление игры", "Cyberpunk 2077   •   78%", "Download", "Sky");
    public static Notice For(Tile tile) => new(tile.Title, tile.Detail, tile.Icon, tile.Accent, true,
        tile.Live ? tile.Id : null, !tile.Live);
}

public sealed class IslandState
{
    private readonly Queue<Notice> _pending = new();
    private Mode _baseMode;
    private bool _idleEnabled;
    internal bool Playing { get; private set; }
    private Mode Rest => _idleEnabled && !Busy ? Mode.Idle : Mode.Compact;

    internal bool Tracking { get; private set; }
    internal bool Busy => Playing || Tracking;
    internal void SetTracking(bool active)
    {
        Tracking = active;
        if (active && _baseMode == Mode.Idle)
        {
            _baseMode = Mode.Compact;
            if (Current == null) Changed?.Invoke();
        }
    }

    internal void SetPlayback(bool playing)
    {
        Playing = playing;
        // Pause leaves the existing collapse timer in charge of the return to Idle.
        if (!playing || _baseMode != Mode.Idle) return;
        _baseMode = Mode.Compact;
        if (Current == null) Changed?.Invoke();
    }

    public Notice? Current { get; private set; }
    public Mode Mode => Current == null ? _baseMode : Mode.Contextual;
    public event Action? Changed;

    // Called alongside a layout rebuild, which presents the new state immediately.
    internal void ConfigureIdle(bool enabled)
    {
        if (_idleEnabled == enabled) return;
        _idleEnabled = enabled;
        if (_baseMode is Mode.Compact or Mode.Idle)
            _baseMode = Rest;
    }

    public void Wake()
    {
        if (Mode != Mode.Idle) return;
        _baseMode = Mode.Compact;
        Changed?.Invoke();
    }

    public void Leave(bool autoCollapse)
    {
        if (Current != null || _baseMode == Mode.Idle || (_baseMode == Mode.Expanded && !autoCollapse)) return;
        var next = Rest;
        if (_baseMode == next) return;
        _baseMode = next;
        Changed?.Invoke();
    }

    public void Toggle()
    {
        if (Current != null) { Dismiss(); return; }
        _baseMode = _baseMode == Mode.Expanded ? Mode.Compact : Mode.Expanded;
        Changed?.Invoke();
    }

    public void Notify(Notice notice)
    {
        if (Current != null)
        {
            if (_pending.Count < 8) _pending.Enqueue(notice);
            return;
        }
        Current = notice;
        Changed?.Invoke();
    }

    public void Dismiss()
    {
        if (Current == null) return;
        Current = _pending.TryDequeue(out var next) ? next : null;
        Changed?.Invoke();
    }

    public void Reset()
    {
        _pending.Clear();
        Current = null;
        _baseMode = Rest;
        Changed?.Invoke();
    }
}

public sealed class IslandEvents
{
    internal event Action<string>? WeatherNotice;
    internal void PostWeather(string message) => WeatherNotice?.Invoke(message);
    internal event Action<BackgroundWork>? Activity;
    internal void PostActivity(BackgroundWork work) => Activity?.Invoke(work);
    public event Action<Notice>? Posted;
    public event Action? SettingsRequested;
    public void Post(Notice notice) => Posted?.Invoke(notice);
    public void Edit() => SettingsRequested?.Invoke();
}
