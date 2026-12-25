using System.ComponentModel;
using System.Globalization;

namespace HibaIsland.Views;

public sealed class IslandViewModel : INotifyPropertyChanged
{
    private static readonly CultureInfo Russian = CultureInfo.GetCultureInfo("ru-RU");
    private DateTime _now = DateTime.Now;
    public string Time => _now.ToString("HH:mm");
    private (int Degrees, DateTime Until)? _forecast;
    public string Temperature => Enabled("weather") && Systems?.Music.Current?.Playing != true &&
        _forecast is { } f && f.Until > _now ? $"{f.Degrees}°" : "";

    internal void SetForecast(int degrees, DateTime validUntil)
    {
        _forecast = (degrees, validUntil);
        RefreshTemperature();
    }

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
    internal SystemModules? Systems { get; set; }
    internal bool PlayerPickerOpen { get; private set; }
    internal event Action? PickerChanged;
    internal void SetPlayerPicker(bool open)
    {
        PlayerPickerOpen = open;
        PickerChanged?.Invoke();
    }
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
