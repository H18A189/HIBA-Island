using System.Threading.Tasks;

namespace HibaIsland.Core;

internal sealed record PowerRequest(PowerAction Action, int Minutes)
{
    internal string Title => Action switch
    {
        PowerAction.Sleep => "Сон",
        PowerAction.Shutdown => "Выключение",
        PowerAction.Restart => "Перезагрузка",
        _ => throw new ArgumentOutOfRangeException()
    };
}

internal sealed class PowerTimer(IPower power, TimeProvider clock)
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    public bool CanSleep => power.CanSleep;
    public PowerRequest? Pending { get; private set; }
    public PowerRequest? Scheduled { get; private set; }
    public bool Busy { get; private set; }
    public string? Status { get; private set; }
    private DateTimeOffset _due;
    public TimeSpan Remaining => _due - clock.GetUtcNow();
    public event Action? Changed;
    public event Action<string>? Failed;

    public PowerRequest Prepare(PowerAction action, int minutes)
    {
        if (Busy || Scheduled != null || minutes is < 0 or > 1440 ||
            !Enum.IsDefined(action) || action == PowerAction.Sleep && !CanSleep) throw new InvalidOperationException();
        Status = null;
        return Pending = new(action, minutes);
    }

    public async Task Confirm(PowerRequest request)
    {
        if (request == null || !ReferenceEquals(Pending, request) || Busy || Scheduled != null) return;
        Pending = null;
        if (request.Minutes == 0) await Execute(request);
        else
        {
            Scheduled = request;
            _due = clock.GetUtcNow().AddMinutes(request.Minutes);
            _timer.Tick += Tick;
            _timer.Start();
            Changed?.Invoke();
        }
    }

    private async void Tick(object? sender, EventArgs e) => await CheckDue();

    internal async Task CheckDue()
    {
        if (Scheduled is not { } current) return;
        if (Remaining > TimeSpan.Zero) { Changed?.Invoke(); return; }
        Stop();
        if (Remaining < TimeSpan.FromSeconds(-10))
        {
            Status = "Пропущенный таймер отменён";
            Changed?.Invoke();
            Failed?.Invoke(Status);
            return;
        }
        await Execute(current);
    }

    private async Task Execute(PowerRequest confirmed)
    {
        Busy = true;
        Changed?.Invoke();
        try { await power.Execute(confirmed.Action); }
        catch (Exception ex)
        {
            Diagnostics.Report(ex);
            Status = "Windows отклонила действие";
            Failed?.Invoke(Status);
        }
        finally { Busy = false; Changed?.Invoke(); }
    }

    private void Stop()
    {
        _timer.Stop();
        _timer.Tick -= Tick;
        Scheduled = Pending = null;
    }

    public void CancelPending() => Pending = null;
    public void Cancel()
    {
        Stop();
        Status = null;
        Changed?.Invoke();
    }
}
