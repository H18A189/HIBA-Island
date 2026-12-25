namespace HibaIsland.Core;

public enum TileSize { Small, Large }

public sealed class TileChoice
{
    public string Id { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public TileSize Size { get; set; }
    public TileChoice Copy() => (TileChoice)MemberwiseClone();
}

public sealed record Tile(string Id, string Title, string Caption, string Detail, string Icon,
    string Accent, TileSize DefaultSize = TileSize.Small, int Width = 228, bool Live = false);

public interface IIslandModule
{
    Tile Descriptor { get; }
    void Start();
    void Stop();
}

// Demo modules own no timers, external connections or system controls.
internal sealed class DemoModule(Tile descriptor) : IIslandModule
{
    public Tile Descriptor => descriptor;
    public void Start() { }
    public void Stop() { }
}

public static class Catalog
{
    public static readonly Tile[] All =
    [
        new("music", "Яндекс Музыка", "Instant Crush", "Daft Punk   •   2:14 / 5:37", "Music", "Pink", TileSize.Large, 268),
        new("vpn", "Happ VPN", "Нидерланды", "Пример подключения к серверу в Нидерландах", "Shield", "Mint", Width: 230),
        new("chat", "ChatGPT", "Быстрый запрос", "Поле запроса появится в V0.3", "Stars", "Ink", Width: 230),
        new("weather", "Погода", "Симферополь", "Симферополь   •   +4°   •   Переменная облачность", "Weather", "Amber", Width: 230),
        new("telegram", "Telegram", "3 новых сообщения", "Пример счётчика для трёх новых сообщений", "Plane", "Sky", Width: 230),
        new("system", "Система", "", "", "Pulse", "Sky", TileSize.Large, 232, true),
        new("network", "NetFlow", "24.8 Мбит/с", "Входящий поток   •   24.8 Мбит/с", "Wifi", "Mint", Width: 170),
        new("sound", "Звук", "", "", "Headset", "Ink", Width: 170, Live: true),
        new("internet", "Интернет", "", "", "Wifi", "Mint", Width: 212, Live: true),
        new("power", "Питание", "", "", "Power", "Amber", Width: 212, Live: true),
        new("notes", "Заметки", "", "", "Note", "Sky", Width: 212, Live: true),
        new("clipboard", "Буфер обмена", "", "", "Copy", "Mint", Width: 212, Live: true)
    ];

    public static List<TileChoice> Defaults() => All.Select(t =>
        new TileChoice { Id = t.Id, Size = t.DefaultSize }).ToList();
}

public sealed class ModuleManager(IEnumerable<IIslandModule> modules, Action<Exception> onError) : IDisposable
{
    private readonly Dictionary<string, IIslandModule> _modules = modules.ToDictionary(m => m.Descriptor.Id);
    private readonly HashSet<string> _running = [];
    public IReadOnlyList<(Tile Tile, TileSize Size)> Apply(List<TileChoice> choices)
    {
        List<(Tile, TileSize)> result = [];
        foreach (var choice in choices)
        {
            if (!_modules.TryGetValue(choice.Id, out var module)) continue;
            try
            {
                if (!choice.Enabled) { Stop(choice.Id); continue; }
                if (_running.Add(choice.Id)) module.Start();
                result.Add((module.Descriptor, choice.Size));
            }
            catch (Exception ex) { onError(ex); Stop(choice.Id); }
        }
        return result;
    }

    private void Stop(string id)
    {
        if (!_running.Remove(id)) return;
        try { _modules[id].Stop(); }
        catch (Exception ex) { onError(ex); }
    }

    public void Dispose()
    {
        foreach (string id in _running.ToArray()) Stop(id);
    }
}
