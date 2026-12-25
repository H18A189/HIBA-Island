namespace HibaIsland.Views;

internal static class Palette
{
    internal static Color ColorOf(string hex) => (Color)ColorConverter.ConvertFromString(hex);
    internal static Brush Brush(string name) => (Brush)Application.Current.FindResource(name);

    public static void Apply(Preferences p)
    {
        void Put(string name, string dark, string light)
        {
            var brush = new SolidColorBrush(ColorOf(p.Light ? light : dark));
            brush.Freeze();
            Application.Current.Resources[name] = brush;
        }

        Put("Editor", "#122131", "#E1EBF4");
        Put("Ink", "#EFF5FF", "#142B40");
        Put("Muted", "#B6C7D9", "#405971");
        Put("Mint", "#94E4BC", "#087152");
        Put("Sky", "#98D2FF", "#11659B");
        Put("Pink", "#F8B5C9", "#973557");
        Put("Amber", "#FFCF80", "#985900");
        Put("Tile", "#77384B5E", "#A9FFFFFF");
        Put("Edge", "#18D3EDFF", "#27375678");
        Put("Rim", "#5CB7CADE", "#BFFFFFFF");
        Put("Inset", "#18E2F3FF", "#12334D69");
        Put("Bar", "#4B91ABC2", "#33517598");
        Put("Fill", "#A6C4DF", "#3676AE");
        Put("Hover", "#1FE4F3FF", "#15275175");
        Put("Chip", "#8939546A", "#80D0E0EF");
        Put("OnAccent", "#16293B", "#FFFFFFFF");
        var glass = new LinearGradientBrush
        {
            StartPoint = new Point(0.06, 0), EndPoint = new Point(0.48, 1),
            Opacity = p.Opacity / 100.0,
            GradientStops =
            {
                new(ColorOf(p.Light ? "#FAFDFF" : "#26394B"), 0),
                new(ColorOf(p.Light ? "#E3EDF7" : "#14202E"), .68),
                new(ColorOf(p.Light ? "#EDF5FC" : "#1C2C3B"), 1)
            }
        };
        glass.Freeze();
        Application.Current.Resources["Glass"] = glass;
    }
}
