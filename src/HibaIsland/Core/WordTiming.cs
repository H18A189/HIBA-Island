using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace HibaIsland.Core;

internal readonly record struct WordCue(int Offset, int Length, long Start, long End);

internal static class WordTiming
{
    private sealed class Document
    {
        public List<Row> Lines { get; set; } = [];
    }
    private sealed class Row
    {
        public string Text { get; set; } = "";
        public long? StartMs { get; set; }
        public long? EndMs { get; set; }
        public List<Row>? Words { get; set; }
    }

    // Only read the documented lyricsfile fields, without aliases or nested object graphs.
    internal static Lyric[] Read(string yaml)
    {
        try
        {
            var parser = new Parser(new StringReader(yaml));
            int depth = 0;
            while (parser.MoveNext())
            {
                if (parser.Current is AnchorAlias) return [];
                if (parser.Current is MappingStart or SequenceStart && ++depth > 16) return [];
                if (parser.Current is MappingEnd or SequenceEnd) depth--;
            }
            var doc = new DeserializerBuilder().WithNamingConvention(UnderscoredNamingConvention.Instance)
                .IgnoreUnmatchedProperties().Build().Deserialize<Document>(yaml);
            if (doc?.Lines is not { Count: > 0 and <= 10000 }) return [];
            var result = new List<Lyric>();
            foreach (var row in doc.Lines)
            {
                if (row?.StartMs is not long start || start < 0 || row.Text is not { Length: <= 2048 }) return [];
                var words = new List<WordCue>();
                int at = 0;
                foreach (var word in row.Words ?? [])
                {
                    if (word?.StartMs is not long time || string.IsNullOrWhiteSpace(word.Text) ||
                        time < start || words.Count > 0 && time < words[^1].Start) { words.Clear(); break; }
                    var text = word.Text.Trim();
                    int offset = row.Text.IndexOf(text, at, StringComparison.OrdinalIgnoreCase);
                    if (offset < 0) { words.Clear(); break; }
                    words.Add(new(offset, text.Length, time, word.EndMs ?? long.MaxValue));
                    at = offset + text.Length;
                }
                result.Add(new(start, row.Text, words.Count > 0 ? words.ToArray() : null, row.EndMs));
            }
            return result.Any(x => x.Words != null) ? result.OrderBy(x => x.Time).ToArray() : [];
        }
        catch (Exception e) when (e is YamlException or ArgumentException or FormatException or OverflowException)
        {
            return [];
        }
    }

    internal static WordCue[] ForLine(Lyric[] lines, int index, double duration)
    {
        var line = lines[index];
        if (line.Words != null) return line.Words;
        var tokens = Regex.Matches(line.Text, @"\S+").Where(m => m.Value.Any(char.IsLetterOrDigit)).ToArray();
        if (tokens.Length == 0) return [];
        long span = (line.End ?? (index + 1 < lines.Length ? lines[index + 1].Time :
            duration > 0 ? (long)(duration * 1000) : line.Time + tokens.Length * 450)) - line.Time;
        // Don't stretch a short line over a long instrumental break or outro.
        if (span > Math.Max(5000, tokens.Length * 1800)) span = Math.Max(2500, tokens.Length * 1000);
        double[] weights = tokens.Select(m => Math.Sqrt(Math.Max(2, m.Value.Count(char.IsLetterOrDigit)))).ToArray();
        double total = weights.Sum(), cumulative = 0;
        var cues = new WordCue[tokens.Length];
        long begin = line.Time;
        for (int i = 0; i < cues.Length; i++)
        {
            cumulative += weights[i];
            long end = line.Time + (long)Math.Round(span * cumulative / total);
            cues[i] = new(tokens[i].Index, tokens[i].Length, begin, end);
            begin = end;
        }
        return cues;
    }
}
