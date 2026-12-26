using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;

namespace HibaIsland.Core;

internal sealed class LiveModule(Tile tile, Action<string, bool> lifecycle) : IIslandModule, INotifyPropertyChanged
{
    public Tile Descriptor => tile;
    public bool Running { get; private set; }
    public void Start() { Running = true; lifecycle(tile.Id, true); }
    public void Stop() { Running = false; lifecycle(tile.Id, false); }
    public string Caption { get; private set; } = "Считывание…";
    public string Info { get; private set; } = "";
    public string Value { get; private set; } = "—";
    public int? Cpu { get; private set; }
    public int? Gpu { get; private set; }
    public int? Ram { get; private set; }
    public double CpuScale => (Cpu ?? 0) / 100d;
    public double GpuScale => (Gpu ?? 0) / 100d;
    public double RamScale => (Ram ?? 0) / 100d;
    public event PropertyChangedEventHandler? PropertyChanged;
    public void Update(string caption, string info = "", string value = "—", ComputerSample? pc = null)
    {
        (Caption, Info, Value) = (caption, info, value);
        (Cpu, Gpu, Ram) = (pc?.Cpu, pc?.Gpu, pc?.Ram);
        PropertyChanged?.Invoke(this, new(null));
    }
}

internal record LinkPreference(string? Id = null)
{
    public LinkPreference() : this((string?)null) { }
}

internal sealed class SystemModules : IDisposable
{
    private readonly Dictionary<string, LiveModule> _live;
    private readonly IAudio _audio;
    private readonly string _adapterFile;
    private readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromSeconds(2) };
    private NetworkMetrics _network = new();
    private ComputerMetrics? _pc;
    private readonly object _sensorLock = new();
    private bool _busy, _again, _disposed;
    private volatile int _generation;
    private HashSet<string> _view = [];
    private string? _panel;
    private CancellationTokenSource? _request;

    public SystemModules(string directory, IAudio audio, IPower power, IslandEvents events)
    {
        Music = new(Path.Combine(directory, "Lyrics"));
        _audio = audio;
        _adapterFile = Path.Combine(directory, "interface.json");
        _live = Catalog.All.Where(t => t.Live).ToDictionary(t => t.Id, t => new LiveModule(t, Lifecycle));
        Power = new(power, TimeProvider.System);
        Power.Changed += UpdatePower;
        Power.Failed += message => events.Post(new("Питание", message, "Power", "Amber", Demo: false));
        History = new(directory);
        Notes = new(Path.Combine(directory, "notes.json"), false);
        Notes.Changed += UpdateNotes;
        History.Store.Changed += UpdateHistory;
        _poll.Tick += (_, _) => Refresh();
    }

    public nint Handle { get; set; }
    public MusicService Music { get; }
    public IEnumerable<IIslandModule> All => Catalog.All.Select(t => t.Live ? (IIslandModule)_live[t.Id] : new DemoModule(t));
    public LiveModule this[string key] => _live[key];
    public PowerTimer Power { get; }
    public ClipboardHistory History { get; }
    public TextStore Notes { get; }
    public (Guid? Id, string Text)? NoteDraft { get; set; }
    public bool NotesReady { get; private set; }
    public ComputerSample? Computer { get; private set; }
    public NetworkSample? Network { get; private set; }
    public AudioSample? Sound { get; private set; }
    public string? AdapterId { get; private set; }
    public event Action<string>? Updated;
    private void Lifecycle(string id, bool active)
    {
        if (!active)
        {
            _view.Remove(id);
            if (id == "music") Music.Stop();
            if (id == "clipboard") History.Stop();
            if (id == "power") Power.Cancel();
            if (id == "system") { ReleaseSensor(); Computer = null; }
            if (id == "notes") NoteDraft = null;
            return;
        }
        try
        {
            switch (id)
            {
                case "notes": Notes.Load(); NotesReady = true; break;
                case "clipboard": History.Start(Handle); UpdateHistory(); break;
                case "power": UpdatePower(); break;
                case "internet": AdapterId = LocalData.Read<LinkPreference>(_adapterFile).Id; break;
            }
        }
        catch (Exception ex)
        {
            Diagnostics.Report(ex);
            if (id == "notes") NotesReady = false;
            _live[id].Update("Данные недоступны");
        }
    }

    private void UpdateNotes()
    {
        _live["notes"].Update($"Записей   {Notes.Items.Count}", $"Закреплено   {Notes.Items.Count(e => e.Pinned)}");
        Updated?.Invoke("notes");
    }

    public void UpdateHistory()
    {
        string state = History.Error != null ? "Ошибка истории" : !History.Options.Enabled ? "История выключена" :
            History.Options.Private ? "Приватный режим" : $"Записей   {History.Store.Items.Count} / {History.Options.Limit}";
        _live["clipboard"].Update(state, History.Options.Save ? "На диске · DPAPI" : "Только в памяти");
        Updated?.Invoke("clipboard");
    }

    private void UpdatePower()
    {
        string remaining = Power.Scheduled != null ? Power.Remaining.ToString(@"hh\:mm\:ss") : "";
        if (Power.Scheduled != null && Power.Remaining.TotalDays >= 1) remaining = "24:00:00";
        _live["power"].Update(Power.Scheduled != null ? $"{Power.Scheduled.Title}  {remaining}" :
            Power.Busy ? "Выполняется…" : Power.Status ?? "Сон и выключение", "Таймер и перезагрузка", remaining);
        Updated?.Invoke("power");
    }

    public void Show(IEnumerable<string> visible, string? panel, bool islandVisible = false)
    {
        _generation++;
        if (_panel != panel)
        {
            _request?.Cancel();
            Power.CancelPending();
        }
        _panel = panel;
        _view = visible.Where(id => _live.TryGetValue(id, out var item) && item.Running).ToHashSet();
        Music.Show(islandVisible && _live["music"].Running || _view.Contains("music"), _view.Contains("music"));
        if (!_view.Contains("system")) ReleaseSensor();
        if (!_view.Contains("internet")) _network = new();
        if (!_view.Contains("sound")) Sound = null;
        _poll.Stop();
        if (_view.Overlaps(["system", "sound", "internet"]))
        {
            _poll.Interval = TimeSpan.FromMilliseconds(750);
            Refresh();
            _poll.Start();
        }
    }

    private void ReleaseSensor()
    {
        if (_pc is not { } old) return;
        _pc = null;
        _ = Task.Run(() => { lock (_sensorLock) old.Dispose(); });
    }

    public static string Rate(double? rate) => rate == null ? "—" : rate < 1 ? $"{rate * 1000:N0} Кбит/с" : $"{rate:N1} Мбит/с";

    private async void Refresh()
    {
        if (_disposed) return;
        if (_busy) { _again = true; return; }
        _busy = true;
        int generation = _generation;
        if (_poll.IsEnabled) _poll.Interval = TimeSpan.FromSeconds(2);
        try
        {
            if (_view.Contains("sound")) ReadAudio();
            if (_view.Contains("system"))
            {
                var pc = _pc ??= new();
                bool details = _panel == "system";
                var data = await Task.Run(() =>
                {
                    lock (_sensorLock) return generation == _generation ? pc.Read(details) : null;
                });
                if (generation != _generation || data == null) return;
                Computer = data;
                static string Print(int? v) => v == null ? "—" : $"{v}%";
                _live["system"].Update($"CPU {Print(data.Cpu)}   RAM {Print(data.Ram)}", pc: data);
                Updated?.Invoke("system");
            }
        }
        catch (Exception ex)
        {
            Diagnostics.Report(ex);
            Computer = null;
            _live["system"].Update("Датчики недоступны");
            Updated?.Invoke("system");
        }
        finally
        {
            try
            {
                if (generation == _generation && _view.Contains("internet"))
                {
                    var metrics = _network;
                    string? id = AdapterId;
                    var data = await Task.Run(() => metrics.Read(id));
                    if (generation == _generation)
                    {
                        Network = data;
                        _live["internet"].Update(data.Selected?.Up == true ? "↓ " + Rate(data.Down) : "Нет соединения",
                            "↑ " + Rate(data.Up));
                        Updated?.Invoke("internet");
                    }
                }
            }
            catch (Exception ex)
            {
                Diagnostics.Report(ex);
                Network = null;
                _live["internet"].Update("Нет данных");
                Updated?.Invoke("internet");
            }
            _busy = false;
            if (_again) { _again = false; Refresh(); }
        }
    }

    public void ReadAudio()
    {
        try
        {
            Sound = _audio.Read(_panel == "sound");
            var output = Sound.Output;
            string name = output?.Name ?? "Нет выхода";
            if (name.Contains('(')) name = name[(name.IndexOf('(') + 1)..].TrimEnd(')');
            _live["sound"].Update(name, Sound.Input?.Muted == false ? "Микрофон включён" : "Микрофон выключен или недоступен",
                output == null ? "—" : output.Muted ? "Выкл" : $"{output.Level}%");
        }
        catch (Exception ex) { Diagnostics.Report(ex); Sound = null; _live["sound"].Update("Недоступно"); }
        Updated?.Invoke("sound");
    }

    internal sealed record PlayerChannel(string Source, string Device, MixerLine Session);

    internal PlayerChannel? PlayerAudio(string? source)
    {
        if (string.IsNullOrEmpty(source)) return null;
        try
        {
            var sample = _audio.Read(true);
            var matching = sample.Apps.Where(line => line.Id.Length > 0 &&
                (source.Equals(line.Name + ".exe", StringComparison.OrdinalIgnoreCase) ||
                MusicService.IsYandex(source, null) && MusicService.IsYandex(line.Name, null))).ToList();
            if (matching.Count > 1) matching.RemoveAll(line => !line.Active);
            return sample.Output != null && matching.Count == 1
                ? new(source, sample.Output.Id, matching[0]) : null;
        }
        catch (Exception) { return null; }
    }

    internal bool SetPlayerVolume(PlayerChannel channel, int percent)
    {
        if (channel.Session.Id.Length == 0) return false;
        try
        {
            _audio.Change(channel.Device, false, channel.Session.Id, Math.Clamp(percent, 0, 100), null);
            return true;
        }
        catch (Exception) { return false; }
    }

    public void Adjust(Endpoint device, bool mic, string? session, int? level, bool? mute)
    {
        if (!_live["sound"].Running || _panel != "sound") return;
        _audio.Change(device.Id, mic, session, level, mute);
        ReadAudio();
    }

    public void SelectLink(string? id)
    {
        LocalData.Write(_adapterFile, new LinkPreference(id));
        AdapterId = id;
        _network = new();
        _generation++;
        Network = null;
        Refresh();
    }

    public async Task<string> Request(string? host)
    {
        if (!_live["internet"].Running || _panel != "internet") return "";
        _request?.Cancel();
        using var cts = _request = new(TimeSpan.FromSeconds(7));
        try
        {
            return host == null ? await NetworkMetrics.ExternalIp(cts.Token) :
                await NetworkMetrics.PingHost(host.Trim(), cts.Token);
        }
        catch (Exception) { return "Ответ не получен"; }
        finally { if (_request == cts) _request = null; }
    }

    public void Dispose()
    {
        _disposed = true;
        Music.Stop();
        _generation++;
        _poll.Stop();
        _request?.Cancel();
        Power.Cancel();
        History.Stop();
        ReleaseSensor();
    }
}
