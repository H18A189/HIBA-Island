using System.Text;
using System.Text.RegularExpressions;

namespace HibaIsland.Core;

internal record Lyric(long Time, string Text, WordCue[]? Words = null, long? End = null);

internal static class Lyrics
{
    private static readonly Regex Stamp = new(@"\[(\d{1,4}):([0-5]\d)(?:[.:](\d{1,3}))?\]", RegexOptions.Compiled);
    internal static (Lyric[] Timed, string Plain) Find(string folder, string artist, string title)
    {
        string stem = $"{artist} - {title}";
        if (string.IsNullOrWhiteSpace(artist) || string.IsNullOrWhiteSpace(title) ||
            stem.Length > 240 || stem.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return ([], "");
        foreach (var ext in new[] { ".lrc", ".txt" })
        {
            var path = Path.Combine(folder, stem + ext);
            if (!File.Exists(path)) continue;
            try
            {
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) continue;
                if (ext == ".lrc") return (Load(path), "");
                var text = Read(path).Trim();
                if (text.Length <= 64000) return ([], text);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException) { }
        }
        return ([], "");
    }

    public static Lyric[] Load(string path) => Parse(Read(path));

    private static string Read(string path)
    {
        using var file = File.OpenRead(path);
        if (file.Length > 1024 * 1024) throw new InvalidDataException();
        using var reader = new StreamReader(file, new UTF8Encoding(false, true), true);
        return reader.ReadToEnd();
    }

    internal static Lyric[] Parse(string body)
    {
        var offset = Regex.Match(body, @"(?i)\[offset:\s*([+-]?\d+)\]");
        int.TryParse(offset.Groups[1].Value, out var shift);
        var lines = new List<Lyric>();
        foreach (string row in body.Split('\n'))
        {
            var marks = Stamp.Matches(row);
            if (marks.Count == 0) continue;
            var content = Stamp.Replace(row, "").Trim();
            if (content.Length > 2048 || lines.Count + marks.Count > 10000) throw new InvalidDataException();
            foreach (Match mark in marks)
            {
                var g = mark.Groups;
                long ms = (int.Parse(g[1].Value) * 60L + int.Parse(g[2].Value)) * 1000 +
                    int.Parse(g[3].Value.PadRight(3, '0')) - shift;
                lines.Add(new(Math.Max(ms, 0), content));
            }
        }
        if (!lines.Any(x => x.Text.Length > 0)) throw new InvalidDataException();
        return lines.OrderBy(l => l.Time).ToArray();
    }

    public static int Index(Lyric[] lines, double seconds)
    {
        int lo = 0, hi = lines.Length;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (lines[mid].Time <= seconds * 1000) lo = mid + 1;
            else hi = mid;
        }
        return lo - 1;
    }
}
