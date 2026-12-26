using System.Threading.Tasks;
using System.Threading;
using System.Windows.Media.Imaging;
using Windows.Media.Control;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using Manager = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;
using Status = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

namespace HibaIsland.Platform;

internal record Player(Session Session, string Id, string Name, bool Yandex, bool Playing);
internal record Track(string Id, string Title, string Artist, bool Playing, bool Play, bool Pause,
    bool Previous, bool Next, bool Seek, TimeSpan Start, TimeSpan End, TimeSpan Position,
    DateTimeOffset Stamp, double Rate, TimeSpan Min, TimeSpan Max)
{
    internal double Duration => Math.Max(0, (End - Start).TotalSeconds);
    internal double Seconds(DateTimeOffset now)
    {
        double seconds = (Position - Start).TotalSeconds;
        if (Playing && Stamp > DateTimeOffset.UnixEpoch)
            seconds += Math.Max(0, (now - Stamp).TotalSeconds) * Rate;
        return Math.Clamp(seconds, 0, Duration > 0 ? Duration : double.MaxValue);
    }
    internal long SeekTicks(double ratio) => Math.Clamp(
        Start.Ticks + (long)Math.Round((End - Start).Ticks * Math.Clamp(ratio, 0, 1)),
        Math.Max(Start.Ticks, Min.Ticks), Math.Min(End.Ticks, Max.Ticks));
}

internal sealed class MusicService
{
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(3) };
    private Manager? _manager;
    private Session? _manual;
    private bool _visible, _busy, _queued;
    private int _generation;
    private string? _coverId;
    public Player[] Players { get; private set; } = [];
    public Player? Selected { get; private set; }
    public bool Auto => _manual == null;
    internal bool CanShuffle { get; private set; }
    internal bool? Shuffled { get; private set; }
    internal bool ShuffleBusy { get; private set; }
    public Track? Current { get; private set; }
    public BitmapSource? Cover { get; private set; }
    public Color[] Swatches { get; private set; } = [];
    public string PlainText { get; private set; } = "";
    internal string LyricSource { get; private set; } = "";
    internal bool LoadingLyrics => _lookup != null;
    internal bool LyricError { get; private set; }
    private long _missingSince;
    private readonly LrcLib _library = new();
    private readonly Func<Song, CancellationToken, Task<SongText>> _lookupOnline;
    private CancellationTokenSource? _lookup;
    private Song? _requested;
    private bool _imported;
    private DateTime _retry;
    public Color Tint { get; private set; }
    public string Message { get; private set; } = "Подключение к Windows…";
    public string Feedback { get; private set; } = "";
    public Lyric[] Lines { get; private set; } = [];
    public event Action? Changed;

    private readonly string _lyricsFolder;
    public MusicService(string lyricsFolder, Func<Song, CancellationToken, Task<SongText>>? lookup = null)
    {
        _lyricsFolder = lyricsFolder;
        _lookupOnline = lookup ?? _library.Lookup;
        _timer.Tick += (_, _) => Read();
    }

    public void Show(bool visible, bool detailed = true)
    {
        _timer.Interval = TimeSpan.FromSeconds(detailed ? 3 : 12);
        if (_visible == visible) return;
        _visible = visible;
        _generation++;
        if (visible) { _timer.Start(); Read(); }
        else
        {
            _timer.Stop();
            CancelLookup();
            Watch(null);
            if (_manager != null)
            {
                _manager.SessionsChanged -= Sessions;
                _manager.CurrentSessionChanged -= Focus;
                _manager = null;
            }
        }
    }

    public void Stop()
    {
        Show(false);
        _manual = null;
        Players = [];
        _library.Clear();
        ResetTrack();
    }

    private void ResetTrack()
    {
        CancelLookup();
        LyricError = false;
        _imported = false;
        LyricSource = "";
        Current = null;
        CanShuffle = false;
        Shuffled = null;
        PlainText = "";
        Swatches = [];
        Lines = [];
        _coverId = null;
        Cover = null;
        Tint = Colors.Transparent;
        Feedback = "";
    }

    private void CancelLookup()
    {
        _lookup?.Cancel();
        _lookup = null;
        _requested = null;
        _retry = default;
    }

    internal void RetryLyrics()
    {
        if (!LyricError || _requested == null || LoadingLyrics) return;
        _retry = default;
        LoadLyrics(_requested);
        Changed?.Invoke();
    }

    internal async void LoadLyrics(Song song)
    {
        // ResetTrack owns document lifetime. Timeline jitter, hiding the window and
        // repeated metadata events must not discard an already resolved document.
        if (_imported || Lines.Length > 0 || PlainText.Length > 0) return;
        if (_requested is { } previous && (previous == song || song.Duration == 0) &&
            (_lookup != null || _retry > DateTime.UtcNow)) return;
        CancelLookup();
        LyricError = false;
        _requested = song;
        _retry = DateTime.MaxValue;
        using var request = new CancellationTokenSource();
        _lookup = request;
        LyricSource = "";
        try
        {
            var local = await Task.Run(() => Lyrics.Find(_lyricsFolder, song.Artist, song.Title), request.Token);
            if (request != _lookup) return;
            var found = local.Timed.Length > 0 || local.Plain.Length > 0
                ? new SongText(local.Timed, local.Plain, "Локальный файл")
                : await _lookupOnline(song, request.Token);
            if (request != _lookup) return;
            (Lines, PlainText, LyricSource) = found;
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { return; }
        catch (Exception)
        {
            if (request != _lookup) return;
            LyricSource = "LRCLIB недоступен";
            LyricError = true;
            _retry = DateTime.UtcNow.AddMinutes(1);
        }
        finally
        {
            if (request == _lookup)
            {
                _lookup = null;
                Changed?.Invoke();
            }
        }
    }

    private void Watch(Player? player)
    {
        var old = Selected?.Session;
        Selected = player;
        if (Equals(old, player?.Session)) return;
        if (old != null)
        {
            old.MediaPropertiesChanged -= Metadata;
            old.PlaybackInfoChanged -= Playback;
            old.TimelinePropertiesChanged -= Timeline;
        }
        if (player == null) return;
        player.Session.MediaPropertiesChanged += Metadata;
        player.Session.PlaybackInfoChanged += Playback;
        player.Session.TimelinePropertiesChanged += Timeline;
    }

    private void Schedule() => _dispatcher.InvokeAsync(Read, DispatcherPriority.Background);
    private void Sessions(Manager sender, SessionsChangedEventArgs args) => Schedule();
    private void Focus(Manager sender, CurrentSessionChangedEventArgs args) => Schedule();
    private void Metadata(Session sender, MediaPropertiesChangedEventArgs args) =>
        _dispatcher.InvokeAsync(() => { _coverId = null; Read(); });
    private void Playback(Session sender, PlaybackInfoChangedEventArgs args) => Schedule();
    private void Timeline(Session sender, TimelinePropertiesChangedEventArgs args) => Schedule();

    internal static bool IsYandex(string id, string? subtitle)
    {
        var key = id.ToLowerInvariant().Replace(" ", "").Replace(".", "");
        return key.Contains("yandexmusic") || key.Contains("яндексмузыка") || key.Contains("ruyandexdesktopmusic") ||
            subtitle?.Contains("music.yandex.", StringComparison.OrdinalIgnoreCase) == true ||
            subtitle is "Яндекс Музыка" or "Yandex Music";
    }

    internal static int Rank(bool yandex, bool playing, bool system) =>
        (yandex ? 4 : 0) + (playing ? 2 : 0) + (system ? 1 : 0);

    private bool HoldMissingMetadata()
    {
        if (Current == null) return false;
        if (_missingSince == 0) _missingSince = Environment.TickCount64;
        return Environment.TickCount64 - _missingSince < 3500;
    }

    private async void Read()
    {
        if (!_visible) return;
        if (_busy) { _queued = true; return; }
        _busy = true;
        int version = _generation;
        bool readingCover = false;
        try
        {
            if (_manager == null)
            {
                var manager = await Manager.RequestAsync();
                if (version != _generation) return;
                _manager = manager;
                manager.SessionsChanged += Sessions;
                manager.CurrentSessionChanged += Focus;
            }
            var system = _manager.GetCurrentSession();
            var options = new List<(Player Player, GlobalSystemMediaTransportControlsSessionMediaProperties? Meta)>();
            foreach (var session in _manager.GetSessions())
            {
                try
                {
                    var status = session.GetPlaybackInfo()?.PlaybackStatus;
                    if (status == Status.Closed) continue;
                    var id = session.SourceAppUserModelId;
                    var meta = await session.TryGetMediaPropertiesAsync();
                    if (version != _generation) return;
                    bool yandex = IsYandex(id, meta?.Subtitle);
                    var name = yandex ? "Яндекс Музыка" : id.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? id[..^4] : id;
                    options.Add((new(session, id, name, yandex, status == Status.Playing), meta));
                }
                catch (Exception) { /* Session closed between enumeration and metadata read. */ }
            }
            if (version != _generation) return;
            Players = options.Select(p => p.Player).ToArray();
            if (_manual != null && !Players.Any(p => Equals(p.Session, _manual))) _manual = null;
            var best = options.Where(x => _manual != null ? Equals(x.Player.Session, _manual) : x.Player.Yandex)
                .OrderByDescending(x => !string.IsNullOrWhiteSpace(x.Meta?.Title))
                .ThenByDescending(x => Rank(x.Player.Yandex, x.Player.Playing, Equals(x.Player.Session, system))).FirstOrDefault();
            if ((best.Player == null || string.IsNullOrWhiteSpace(best.Meta?.Title)) &&
                (best.Player == null || Equals(Selected?.Session, best.Player.Session)) && HoldMissingMetadata()) return;
            Watch(best.Player);
            if (best.Player == null || best.Meta == null || string.IsNullOrWhiteSpace(best.Meta.Title) ||
                best.Player.Session.GetPlaybackInfo()?.PlaybackStatus == Status.Stopped)
            {
                ResetTrack();
                Message = best.Player != null || YandexPlayer.Running(out _) ? "Нет активного трека" : "Открыть Яндекс Музыку";
                Changed?.Invoke();
                return;
            }
            var s = best.Player.Session;
            var m = best.Meta;
            var key = string.Join("\n", best.Player.Id, m.Title, m.Artist, m.AlbumTitle, m.TrackNumber);
            if (key != Current?.Id) ResetTrack();
            var info = s.GetPlaybackInfo();
            var c = info.Controls;
            CanShuffle = c.IsShuffleEnabled || IsYandex(best.Player.Id, null);
            Shuffled = c.IsShuffleEnabled ? info.IsShuffleActive : null;
            GlobalSystemMediaTransportControlsSessionTimelineProperties? t;
            try { t = s.GetTimelineProperties(); }
            catch (Exception) { t = null; }
            var old = Current;
            var start = t?.StartTime ?? old?.Start ?? TimeSpan.Zero;
            var end = t != null && t.EndTime > start ? t.EndTime : old?.End ?? start;
            bool missingPosition = t == null || (t.LastUpdatedTime <= DateTimeOffset.UnixEpoch && t.Position <= start);
            var pos = t?.Position ?? start;
            var stamp = t?.LastUpdatedTime ?? default;
            if (missingPosition && old != null)
            {
                var now = DateTimeOffset.UtcNow;
                pos = start + TimeSpan.FromSeconds(old.Seconds(now));
                stamp = old.Stamp > DateTimeOffset.UnixEpoch || pos > start ? now : default;
            }
            var min = t?.MinSeekTime ?? start;
            var max = t?.MaxSeekTime ?? end;
            if (max == TimeSpan.Zero && end > start) max = end;
            Current = new(key, m.Title, m.Artist, info.PlaybackStatus == Status.Playing,
                c.IsPlayEnabled || c.IsPlayPauseToggleEnabled, c.IsPauseEnabled || c.IsPlayPauseToggleEnabled, c.IsPreviousEnabled, c.IsNextEnabled,
                c.IsPlaybackPositionEnabled && end > start && min < end && max > start && max > min,
                start, end, pos, stamp, info.PlaybackRate ?? 1, min, max);
            _missingSince = 0;
            Message = "";
            LoadLyrics(new(m.Artist ?? "", m.Title, m.AlbumTitle ?? "", (int)Math.Round(Current.Duration)));
            Changed?.Invoke();
            if (_coverId != key && m.Thumbnail != null)
            {
                readingCover = true;
                using var stream = await m.Thumbnail.OpenReadAsync();
                if (version != _generation || stream.Size > 12_000_000) return;
                using var input = stream.AsStreamForRead();
                var result = await Task.Run(() => Artwork(input));
                if (version != _generation) return;
                (Cover, Tint, Swatches) = result;
                _coverId = key;
                Changed?.Invoke();
            }
        }
        catch (Exception ex)
        {
            if (version != _generation) return;
            if (!readingCover && HoldMissingMetadata()) return;
            if (!readingCover) { ResetTrack(); Message = "Медиаданные недоступны"; }
            else { _coverId = Current?.Id; Feedback = "Обложка недоступна"; }
            Diagnostics.Report(ex);
            Changed?.Invoke();
        }
        finally
        {
            _busy = false;
            if (_queued) { _queued = false; Schedule(); }
        }
    }

    internal static (BitmapSource, Color, Color[]) Artwork(Stream stream)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.DecodePixelWidth = 180;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        var pixels = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        var data = new byte[pixels.PixelWidth * pixels.PixelHeight * 4];
        pixels.CopyPixels(data, pixels.PixelWidth * 4, 0);
        var buckets = new Dictionary<int, (int R, int G, int B, int Count)>();
        long r = 0, g = 0, b = 0, n = 0;
        for (int i = 0; i < data.Length; i += 16)
        {
            if (data[i+3] < 128) continue;
            int bucket = (data[i+2] >> 5) * 64 + (data[i+1] >> 5) * 8 + (data[i] >> 5);
            var (red, green, blue, count) = buckets.GetValueOrDefault(bucket);
            buckets[bucket] = (red + data[i+2], green + data[i+1], blue + data[i], count + 1);
            b += data[i]; g += data[i+1]; r += data[i+2]; n++;
        }
        var palette = new List<Color>();
        foreach (var (red, green, blue, count) in buckets.Values.OrderByDescending(x => x.Count))
        {
            var color = Color.FromRgb((byte)(red/count), (byte)(green/count), (byte)(blue/count));
            if (palette.Any(c => Math.Abs(c.R-color.R) + Math.Abs(c.G-color.G) + Math.Abs(c.B-color.B) < 80)) continue;
            palette.Add(color);
            if (palette.Count == 3) break;
        }
        if (palette.Count == 1) palette.Add(Color.FromRgb((byte)(palette[0].R * .65),
            (byte)(palette[0].G * .65), (byte)(palette[0].B * .65)));
        return (image, n == 0 ? Colors.Transparent : Color.FromArgb(62, (byte)(r/n), (byte)(g/n), (byte)(b/n)), palette.ToArray());
    }

    public void Select(Player? player)
    {
        _manual = player?.Session;
        _generation++;
        Read();
    }

    internal void SeekLyric(long milliseconds)
    {
        if (Current is not { Seek: true, Duration: > 0 } track || milliseconds < 0 ||
            milliseconds >= track.Duration * 1000) return;
        Command("Seek", milliseconds / (track.Duration * 1000));
    }

    public async void Command(string action, double ratio = 0)
    {
        if (!_visible || Selected?.Session is not { } session || Current is not { } track) return;
        if (action == "Shuffle")
        {
            if (!CanShuffle || ShuffleBusy) return;
            ShuffleBusy = true;
            Changed?.Invoke();
            string message = "";
            try
            {
                var playback = session.GetPlaybackInfo();
                if (playback.Controls.IsShuffleEnabled)
                {
                    bool on = !(playback.IsShuffleActive ?? false);
                    message = await session.TryChangeShuffleActiveAsync(on) ? "" : "Плеер отклонил перемешивание";
                }
                else if (IsYandex(session.SourceAppUserModelId, null))
                {
                    var result = await Task.Run(() => YandexShuffle.Access(true));
                    message = !result.Available ? "Откройте плейлист в окне Яндекс Музыки" :
                        result.Active == null ? "Команда отправлена в Яндекс Музыку" :
                        result.Active.Value ? "Перемешивание включено" : "Перемешивание выключено";
                }
                else message = "Плеер не поддерживает перемешивание";
                if (Current?.Id == track.Id) Feedback = message;
            }
            catch (Exception) { if (Current?.Id == track.Id) Feedback = message = "Перемешивание недоступно"; }
            finally { ShuffleBusy = false; Changed?.Invoke(); Read(); }
            if (message.Length > 0)
            {
                await Task.Delay(3500);
                if (Current?.Id == track.Id && Feedback == message && !ShuffleBusy)
                {
                    Feedback = "";
                    Changed?.Invoke();
                }
            }
            return;
        }
        try
        {
            var info = session.GetPlaybackInfo();
            bool ok = action switch
            {
                "Play" when track.Play && !info.Controls.IsPlayEnabled && info.PlaybackStatus == Status.Paused
                    => await session.TryTogglePlayPauseAsync(),
                "Pause" when track.Pause && !info.Controls.IsPauseEnabled && info.PlaybackStatus == Status.Playing
                    => await session.TryTogglePlayPauseAsync(),
                "Play" when track.Play => await session.TryPlayAsync(),
                "Pause" when track.Pause => await session.TryPauseAsync(),
                "Next" when track.Next => await session.TrySkipNextAsync(),
                "Previous" when track.Previous => await session.TrySkipPreviousAsync(),
                "Seek" when track.Seek => await session.TryChangePlaybackPositionAsync(track.SeekTicks(ratio)),
                _ => false
            };
            Feedback = ok ? "" : "Плеер отклонил команду";
        }
        catch (Exception) { Feedback = "Сеанс завершён"; }
        Read();
    }

    public void Launch() { Feedback = YandexPlayer.Open(); Changed?.Invoke(); }

    public void Import(string path, string track)
    {
        if (track != Current?.Id) return;
        try
        {
            var lines = Lyrics.Load(path);
            CancelLookup();
            _imported = true;
            LyricError = false;
            Lines = lines;
            PlainText = Feedback = "";
            LyricSource = "Импорт LRC";
        }
        catch (Exception) { Feedback = "Нужен файл LRC с временными метками"; }
        Changed?.Invoke();
    }
}
