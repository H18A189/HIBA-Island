namespace HibaIsland.Core;

public record Column(Tile First, Tile? Second, bool Tall)
{
    public int Width => Math.Max(First.Width, Second?.Width ?? 0);
}

public record IslandPage(List<Column> Columns)
{
    public const int Gap = 8, Clock = 122, Padding = 11;
    public int Width => 2 * Padding + Clock + Columns.Sum(c => c.Width + Gap);

    public static List<IslandPage> Arrange(IReadOnlyList<(Tile Tile, TileSize Size)> tiles, double available)
    {
        List<IslandPage> pages = [new([])];
        for (int i = 0; i < tiles.Count; i++)
        {
            var (tile, size) = tiles[i];
            Tile? second = null;
            if (size == TileSize.Small && i + 1 < tiles.Count && tiles[i + 1].Size == TileSize.Small)
                second = tiles[++i].Tile;
            var column = new Column(tile, second, size == TileSize.Large);
            var page = pages[^1];
            if (page.Columns.Count > 0 && page.Width + Gap + column.Width > available)
                pages.Add(page = new([]));
            page.Columns.Add(column);
        }
        return pages;
    }
}
