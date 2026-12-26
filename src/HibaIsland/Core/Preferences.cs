using System.Text.Json;

namespace HibaIsland.Core;

public sealed class Preferences
{
    public string Monitor { get; set; } = "";
    public bool AtBottom { get; set; }
    public int Offset { get; set; } = 18;
    public int Scale { get; set; } = 100;
    public int Opacity { get; set; } = 94;
    public bool Light { get; set; }
    public bool AutoCollapse { get; set; } = true;
    public bool IdleEnabled { get; set; } = true;
    public int NotchWidth { get; set; } = 132;
    public int NotchHeight { get; set; } = 16;
    public int AnimationMs { get; set; } = 350;
    public int IdleDelayMs { get; set; } = 1000;
    public int HoverDelayMs { get; set; } = 180;
    public City WeatherCity { get; set; } = City.Default;
    public bool WeatherAlerts { get; set; } = true;
    public bool WeatherMotion { get; set; } = true;
    public bool CodexEnabled { get; set; } = true;
    public bool CodexCompact { get; set; } = true;
    public bool CodexTitle { get; set; } = true;
    public bool CodexPercent { get; set; } = true;
    public bool CodexNotifications { get; set; } = true;
    public int CodexDoneSeconds { get; set; } = 7;
    public int CodexMotion { get; set; } = 70;
    public bool GlowEnabled { get; set; } = true;
    public int GlowBrightness { get; set; } = 55;
    public int GlowSpeed { get; set; } = 100;
    public string NotchColor { get; set; } = "#000000";
    public static bool ValidColor(string? color) =>
        color is { Length: 7 } && color[0] == '#' && color.Skip(1).All(Uri.IsHexDigit);
    public bool HideInFullscreen { get; set; } = true;
    public List<TileChoice> Tiles { get; set; } = Catalog.Defaults();

    public Preferences Copy()
    {
        var copy = (Preferences)MemberwiseClone();
        copy.Tiles = Tiles.Select(t => t.Copy()).ToList();
        return copy;
    }

    public void Normalize()
    {
        Scale = Math.Clamp(Scale, 70, 150);
        Offset = Math.Clamp(Offset, 0, 120);
        Opacity = Math.Clamp(Opacity, 60, 100);
        NotchWidth = Math.Clamp(NotchWidth, 60, 240);
        NotchHeight = Math.Clamp(NotchHeight, 8, 36);
        AnimationMs = Math.Clamp(AnimationMs, 100, 700);
        IdleDelayMs = Math.Clamp(IdleDelayMs, 200, 5000);
        HoverDelayMs = Math.Clamp(HoverDelayMs, 60, 700);
        CodexMotion = Math.Clamp(CodexMotion, 0, 100);
        CodexDoneSeconds = Math.Clamp(CodexDoneSeconds, 5, 10);
        GlowBrightness = Math.Clamp(GlowBrightness, 0, 100);
        GlowSpeed = Math.Clamp(GlowSpeed, 25, 200);
        if (!ValidColor(NotchColor)) NotchColor = "#000000";
        if (WeatherCity?.Valid() != true) WeatherCity = City.Default;
        Monitor ??= "";
        var valid = Catalog.Defaults().ToDictionary(t => t.Id);
        var ordered = new List<TileChoice>();
        foreach (var t in Tiles ?? [])
        {
            if (t?.Id == null || !valid.Remove(t.Id, out var original)) continue;
            if (!Enum.IsDefined(t.Size)) t.Size = original.Size;
            ordered.Add(t);
        }
        Tiles = [.. ordered, .. valid.Values];
    }
}

public sealed class PreferencesStore(string directory, Action<Exception> onError)
{
    private readonly string _file = Path.Combine(directory, "settings.json");

    public Preferences Load()
    {
        try
        {
            if (!File.Exists(_file)) return new();
            var value = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(_file)) ?? new();
            value.Normalize();
            return value;
        }
        catch (Exception ex) { onError(ex); return new(); }
    }

    public void Save(Preferences value)
    {
        Directory.CreateDirectory(directory);
        string temporary = _file + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temporary, _file, true);
    }
}
