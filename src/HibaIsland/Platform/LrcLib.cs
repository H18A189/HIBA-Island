using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace HibaIsland.Platform;

internal record Song(string Artist, string Title, string Album, int Duration);
internal record SongText(Lyric[] Lines, string Plain, string Source)
{
    internal static readonly SongText Empty = new([], "", "");
}

internal sealed class LrcLib
{
    private static readonly HttpClient Client = new(new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false })
    {
        BaseAddress = new Uri("https://lrclib.net/api/"),
        Timeout = TimeSpan.FromSeconds(10),
        MaxResponseContentBufferSize = 4 * 1024 * 1024,
        DefaultRequestHeaders = { { "User-Agent", "HIBA-Island/0.3.4 (+https://github.com/H18A189/HIBA-Island)" } }
    };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    internal record Entry(long Id, string? TrackName, string? ArtistName, string? AlbumName,
        double Duration, string? SyncedLyrics, string? PlainLyrics, bool Instrumental,
        bool HasWordSync = false, string? Lyricsfile = null);
    private readonly Dictionary<Song, (DateTime Until, SongText Text)> _cache = new();

    private static string Key(string? value) => Regex.Replace((value ?? "").Normalize().ToLowerInvariant()
        .Replace('ё','е'), @"[^\p{L}\p{N}]+", " ").Trim();

    internal static SongText Match(Song song, IEnumerable<Entry> results)
    {
        string artist = Key(song.Artist), title = Key(song.Title), album = Key(song.Album);
        if (artist == "" || title == "") return SongText.Empty;
        var matches = results.Where(e => !e.Instrumental && Key(e.TrackName) == title &&
            Key(e.ArtistName) == artist && (song.Duration == 0 || Math.Abs(e.Duration - song.Duration) <= 2))
            .OrderByDescending(e => album != "" && Key(e.AlbumName) == album)
            .ThenByDescending(e => e.HasWordSync)
            .ThenByDescending(e => !string.IsNullOrWhiteSpace(e.SyncedLyrics))
            .ThenBy(e => Math.Abs(e.Duration - song.Duration)).ToArray();
        if (song.Duration == 0 && (album == "" || !matches.Any(e => Key(e.AlbumName) == album)))
            return SongText.Empty;
        foreach (var e in matches)
        {
            if (song.Duration == 0 && Key(e.AlbumName) != album) continue;
            string source = $"LRCLIB #{e.Id}";
            if (e.HasWordSync && e.Lyricsfile is { Length: > 0 and <= 512000 } yaml &&
                WordTiming.Read(yaml) is { Length: > 0 } timed)
                return new(timed, "", source);
            if (e.SyncedLyrics is { Length: > 0 and <= 128000 } lrc)
            {
                try { return new(Lyrics.Parse(lrc), "", source); }
                catch (InvalidDataException) { }
            }
            if (e.PlainLyrics is { Length: > 0 and <= 64000 } plain && !string.IsNullOrWhiteSpace(plain))
                return new([], plain.Trim(), source);
        }
        return SongText.Empty;
    }

    private static async Task<(SongText Text, bool Cache)> Request(Song song, string path, bool search, CancellationToken token)
    {
        using var response = await Client.GetAsync(path, token).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound) return (SongText.Empty, false);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
        Entry[] rows = search ? JsonSerializer.Deserialize<Entry[]>(body, Json) ?? []
            : JsonSerializer.Deserialize<Entry>(body, Json) is { } item ? [item] : [];
        var policy = response.Headers.CacheControl;
        return (Match(song, rows), policy?.NoStore != true && policy?.NoCache != true && policy?.MaxAge == null);
    }

    internal async Task<SongText> Lookup(Song song, CancellationToken token)
    {
        if (_cache.TryGetValue(song, out var cached) && cached.Until > DateTime.UtcNow) return cached.Text;
        if (string.IsNullOrWhiteSpace(song.Artist) || string.IsNullOrWhiteSpace(song.Title) ||
            song.Artist.Length + song.Title.Length + song.Album.Length > 1200 ||
            (song.Duration <= 0 && string.IsNullOrWhiteSpace(song.Album))) return SongText.Empty;

        static string Escape(string value) => Uri.EscapeDataString(value.Trim());
        string query = $"track_name={Escape(song.Title)}&artist_name={Escape(song.Artist)}";
        var result = (Text: SongText.Empty, Cache: false);
        // Debounce skips. Only the exact endpoint requires all four fields.
        await Task.Delay(350, token);
        if (!string.IsNullOrWhiteSpace(song.Album) && song.Duration > 0)
        {
            result = await Request(song, $"get?{query}&album_name={Escape(song.Album)}&duration={song.Duration}", false, token);
            if (result.Text == SongText.Empty) await Task.Delay(300, token);
        }
        if (result.Text == SongText.Empty)
            result = await Request(song, "search?" + query, true, token);
        token.ThrowIfCancellationRequested();
        if (result.Cache && result.Text != SongText.Empty)
        {
            if (_cache.Count >= 24) _cache.Remove(_cache.MinBy(pair => pair.Value.Until).Key);
            _cache[song] = (DateTime.UtcNow.AddMinutes(30), result.Text);
        }
        return result.Text;
    }

    public void Clear() => _cache.Clear();
}
