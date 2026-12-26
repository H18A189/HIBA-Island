using System.ComponentModel;
using System.Globalization;

namespace HibaIsland.Views;

public sealed class IslandViewModel : INotifyPropertyChanged
{
    private static readonly CultureInfo Russian = CultureInfo.GetCultureInfo("ru-RU");
    private DateTime _now = DateTime.Now;
    public string Time => _now.ToString("HH:mm");
    internal WeatherService? Weather { get; set; }
    internal Action<City>? SelectCity { get; set; }
    internal bool WeatherMotion { get; set; }
    public string Temperature => Enabled("weather") && !State.Playing &&
        Weather?.Data?.Compact(DateTimeOffset.UtcNow) is double value ? Forecast.Degrees(value) : "";

    internal void RefreshTemperature() => PropertyChanged?.Invoke(this, new(nameof(Temperature)));
    public string Date
    {
        get
        {
            string value = _now.ToString("ddd, d MMMM", Russian);
            return char.ToUpper(value[0], Russian) + value[1..];
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public void Tick()
    {
        _now = DateTime.Now;
        RefreshTemperature();
        PropertyChanged?.Invoke(this, new(nameof(Time)));
        PropertyChanged?.Invoke(this, new(nameof(Date)));
    }

    public IslandState State { get; } = new();
    public IslandEvents Events { get; } = new();
    internal WorkMonitor? Work { get; set; }
    internal BackgroundWork? CompactWork => Work is { Options.CodexCompact: true } ? Work.Items.FirstOrDefault() : null;
    internal SystemModules? Systems { get; set; }
    public List<IslandPage> Pages { get; private set; } = [new([])];
    public int PageIndex { get; private set; }
    public IslandPage Page => Pages[PageIndex];
    public event Action? PageChanged;
    private HashSet<string> _enabled = [];
    public bool Enabled(string id) => _enabled.Contains(id);

    public void Arrange(IReadOnlyList<(Tile Tile, TileSize Size)> active, double available)
    {
        _enabled = active.Select(t => t.Tile.Id).ToHashSet();
        Pages = IslandPage.Arrange(active, available);
        PageIndex = Math.Min(PageIndex, Pages.Count - 1);
    }

    public void Move(int direction)
    {
        PageIndex = (PageIndex + direction + Pages.Count) % Pages.Count;
        PageChanged?.Invoke();
    }
}
