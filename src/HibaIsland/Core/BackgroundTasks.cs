using System.Threading.Tasks;

namespace HibaIsland.Core;

internal enum WorkPhase { Running, Waiting, Done, Failed }
internal record WorkStep(string Name, bool Done, bool Current);
internal record BackgroundWork(string Source, string Id, string Project, string Title,
    DateTimeOffset Started, DateTimeOffset Updated, WorkPhase Phase = WorkPhase.Running,
    string Stage = "", WorkStep[]? Steps = null, int? Percent = null)
{
    internal int? Progress => Steps is { Length: > 0 } list
        ? (int)Math.Round(100d * list.Count(s => s.Done) / list.Length) : Percent;
    internal string Status => Phase switch
    {
        WorkPhase.Waiting => "Ожидает подтверждения",
        WorkPhase.Done => "Задача завершена",
        WorkPhase.Failed => "Ошибка выполнения",
        _ => "Выполняет задачу"
    };
    internal string Caption => Phase == WorkPhase.Running ? Stage : Phase switch
    {
        WorkPhase.Done => "Готово", WorkPhase.Waiting => "Запрос", _ => "Ошибка"
    };
}

internal interface IWorkSource : IDisposable
{
    event Action? Changed;
    BackgroundWork[] Read(DateTimeOffset now, int retainSeconds);
}

// All publication and view subscriptions live on the dispatcher. Only one reader at a time.
internal sealed class WorkMonitor(Func<IWorkSource> factory) : IDisposable
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(4) };
    private readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    private IWorkSource? _source;
    private bool _reading, _dirty;
    internal Preferences Options { get; private set; } = new();
    internal BackgroundWork[] Items { get; private set; } = [];
    internal string Empty { get; private set; } = "Мониторинг отключён";
    internal event Action? Changed;
    internal event Action<BackgroundWork>? Alert;
    private bool _initialized;
    private DateTimeOffset _since;

    internal void Configure(Preferences prefs, bool enabled)
    {
        Options = prefs;
        if (!enabled || !prefs.CodexEnabled) { Dispose(); return; }
        if (_source == null)
        {
            _since = DateTimeOffset.UtcNow;
            Empty = "Поиск задач…";
            _source = factory();
            _source.Changed += Wake;
            _timer.Tick += Tick;
            _timer.Start();
        }
        Refresh();
    }

    private void Wake() => _ui.InvokeAsync(() => _dirty = true);
    private void Tick(object? sender, EventArgs e)
    {
        if (_dirty || Items.Any(t => t.Phase is WorkPhase.Done or WorkPhase.Failed)
            || DateTime.UtcNow >= _nextScan) Refresh();
    }

    private DateTime _nextScan;
    private async void Refresh()
    {
        if (_source is not { } source) return;
        if (_reading) { _dirty = true; return; }
        _dirty = false;
        _reading = true;
        BackgroundWork[]? next;
        int retain = Options.CodexDoneSeconds;
        var now = DateTimeOffset.UtcNow;
        try { next = await Task.Run(() => source.Read(now, retain)); }
        catch (Exception) { next = null; }
        finally { _reading = false; }
        if (_source != source) return;
        if (_timer.Interval.TotalMilliseconds != 500) _timer.Interval = TimeSpan.FromMilliseconds(500);
        _nextScan = DateTime.UtcNow.AddSeconds(8);
        var empty = next == null ? "Источник Codex недоступен" : "Нет активных задач";
        next ??= [];
        var previous = Items;
        bool changed = Empty != empty || !previous.SequenceEqual(next);
        Empty = empty;
        Items = next;
        if (changed) Changed?.Invoke();
        if (Options.CodexNotifications)
            foreach (var item in next)
                if (item.Updated >= _since && (_initialized || item.Started >= _since)
                    && !previous.Any(p => p.Source == item.Source && p.Id == item.Id && p.Phase == item.Phase))
                    Alert?.Invoke(item);
        _initialized = true;
        _since = now;
    }

    public void Dispose()
    {
        _timer.Stop();
        _timer.Tick -= Tick;
        if (_source != null) { _source.Changed -= Wake; _source.Dispose(); }
        _source = null;
        Items = [];
        Empty = "Мониторинг отключён";
        _initialized = false;
        Changed?.Invoke();
    }
}
