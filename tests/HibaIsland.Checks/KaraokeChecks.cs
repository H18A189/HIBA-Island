using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HibaIsland.Core;
using HibaIsland.Platform;
using HibaIsland.Views;

internal static partial class Program
{
    private static void ClickLyric(TextBlock label) =>
        label.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
            { RoutedEvent = UIElement.MouseLeftButtonDownEvent });

    private static async Task CheckKaraoke(string[] args)
    {
        var view = new KaraokeView();
        var host = new Window { Width = view.Width, Height = view.Height, Content = view,
            ShowInTaskbar = false, ShowActivated = false, Left = -30000, Top = -30000, WindowStyle = WindowStyle.None };
        host.Show();
        void Arrange()
        {
            view.Measure(new(view.Width, view.Height));
            view.Arrange(new Rect(0, 0, view.Width, view.Height));
            view.UpdateLayout();
        }
        view.Document(Enumerable.Range(0, 60).Select(i => new Lyric(i * 2000, "Bright test")).ToArray(), "");
        Arrange();
        async Task<int> Peak(int line)
        {
            view.Sync(line * 2 + .3);
            await Task.Delay(420);
            Arrange();
            var frame = new RenderTargetBitmap((int)view.Width, (int)view.Height, 96, 96, PixelFormats.Pbgra32);
            frame.Render(view);
            var pixels = new byte[120 * 38 * 4];
            frame.CopyPixels(new Int32Rect(0, (int)view.Height / 2 - 19, 120, 38), pixels, 120 * 4, 0);
            return pixels.Where((_, i) => i % 4 == 2).Max();
        }
        var peaks = new[] { await Peak(0), await Peak(1), await Peak(30), await Peak(58), await Peak(59) };
        Check(peaks.Min() >= 250 && peaks.Max() - peaks.Min() <= 2,
            "Active word brightness across the song: " + string.Join(", ", peaks));
        Lyric[] lines = [new(0, "A"), new(1000, "B"), new(2000, ""), new(3000, ""),
            new(4000, new string('W', 94)), new(5000, "D"), new(6000, "E"), new(7000, "F")];
        view.Document(lines, "");
        Arrange();
        view.Sync(0);
        await Task.Delay(420);
        double initial = view.Offset;
        var labels = Descendants<TextBlock>(view).Where(t => t.Text.Length > 0 && t.Effect == null).ToArray();
        Check(labels.Length == 6 && labels[2].ActualHeight > labels[1].ActualHeight * 2, "Wrapped full document");
        view.Sync(1);
        await Task.Delay(130);
        double middle = view.Offset;
        await Task.Delay(360);
        Check(view.Offset < initial && (!SystemParameters.ClientAreaAnimation || middle < initial && middle > view.Offset),
            $"Smooth movement between adjacent lines ({initial:F1}, {middle:F1}, {view.Offset:F1})");
        double held = view.Offset;
        Check(view.ActiveWord == 0 && labels.All(t => t.Effect == null) && labels[1].Opacity < .7,
            "Word glow separate from dim line");
        view.Sync(null);
        view.Sync(3.2);
        await Task.Delay(400);
        Check(view.Active == 1 && held == view.Offset && labels[1].Opacity > .5 && view.ActiveWord == -1,
            "Missing time and blank stamps keep context without highlighting a silent gap");
        view.Sync(7);
        Check(view.Active == 5 && view.Offset < held - 150 && view.ActiveWord == 0, "Large seek moves highlight immediately");
        for (int i = 0; i < 5000; i++) { view.Document(lines, ""); view.Sync(7); }
        Check(labels.SequenceEqual(Descendants<TextBlock>(view).Where(t => t.Text.Length > 0 && t.Effect == null)), "5000 ticks reuse all labels");
        view.Sync(0);
        Check(Math.Abs(view.Offset - initial) < .1, "Backward seek");
        long requested = -1;
        view.SeekRequested += milliseconds => requested = milliseconds;
        ClickLyric(labels[2]);
        Check(requested == -1, "Unsupported session ignores lyric clicks");
        view.CanSeek = true;
        view.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, -240)
            { RoutedEvent = UIElement.PreviewMouseWheelEvent });
        await Task.Delay(420);
        var scrolled = view.Offset;
        view.Sync(1.1);
        await Task.Delay(420);
        Check(scrolled != initial && view.Offset == scrolled, "Reading position survives a line change");
        ClickLyric(labels[2]);
        Check(requested == 4000, "Wrapped line after blank timestamps seeks to exact time");
        view.Sync(4);
        await Task.Delay(420);
        Check(view.Active == 2 && Math.Abs(view.Offset - scrolled) > 1, "Following resumes on seek confirmation");
        view.Document([new(0, "One two three"), new(3000, "")], "");
        view.Sync(.1);
        Check(view.ActiveWord == 0, "Estimated first word");
        view.Sync(1.35);
        view.Sync(null);
        Check(view.ActiveWord == 1, "Estimated second word and hold on position loss");
        view.Sync(2.85);
        Check(view.ActiveWord == 2, "Estimated last word");
        view.Sync(.2);
        Check(view.ActiveWord == 0, "Backward seek within the line");
        const string yaml = """
            version: '1.0'
            lines:
              - text: "One two"
                start_ms: 100
                end_ms: 4000
                words:
                  - text: One
                    start_ms: 100
                    end_ms: 250
                  - text: two
                    start_ms: 450
            """;
        var exact = LrcLib.Match(new Song("A", "B", "C", 100), [
            new(1, "B", "A", "C", 100, "[00:00]fallback", null, false, true, yaml)]);
        Check(exact.Lines.Single().Words?.Length == 2, "Parse LRCLIB word timestamps");
        view.Document(exact.Lines, "");
        view.Sync(.3);
        Check(view.ActiveWord == -1, "No word in explicit gap");
        view.Sync(.46);
        Check(view.ActiveWord == 1, "Exact timing overrides estimate");
        view.Sync(4.01);
        Check(view.ActiveWord == -1, "Clear on exact line end");
        string plain = string.Join("\n", Enumerable.Repeat("plain", 90));
        view.Document([], plain);
        Arrange();
        var scroll = Descendants<ScrollViewer>(view).Single();
        scroll.ScrollToVerticalOffset(240);
        Arrange();
        view.Sync(100);
        Check(view.Plain && view.Count == 0 && scroll.VerticalOffset > 0 &&
            !Descendants<ScrollBar>(view).Any(b => b.Visibility == Visibility.Visible), "Plain manual scroll without visible scrollbar");
        view.Document([], "");
        Check(!view.Plain && view.Count == 0, "Track change clears old text");
        await CheckLookupLifetime();
        if (args.Contains("--live-seek")) await CheckPausedSeek(view);
        if (!args.Contains("--soak")) { host.Close(); return; }

        // Timed playback of online documents without recording audio or storing lyrics.
        var library = new LrcLib();
        Song[] songs = [new("DEAD BLONDE", "Пионерка", "", 165), new("Coldplay", "Yellow", "Parachutes", 267),
            new("Adele", "Hello", "25", 295)];
        foreach (var song in songs)
        {
            var result = await library.Lookup(song, CancellationToken.None);
            Check(result.Lines.Length > 5, $"Online {song.Title}, {result.Source}, count={result.Lines.Length}");
            view.Document(result.Lines, "");
            Arrange();
            var items = Descendants<TextBlock>(view).Where(t => t.Text.Length > 0 && t.Effect == null).ToArray();
            var timer = Stopwatch.StartNew();
            int samples = 0;
            var bitmap = new RenderTargetBitmap((int)view.Width, (int)view.Height, 96, 96, PixelFormats.Pbgra32);
            while (timer.Elapsed.TotalSeconds < 60)
            {
                double elapsed = timer.Elapsed.TotalSeconds;
                double time = elapsed < 20 ? elapsed : elapsed < 25 ? 20 : elapsed < 45 ? song.Duration*.6 + elapsed-25 : elapsed-35;
                view.Document(result.Lines, "");
                view.Sync(samples % 27 == 24 ? null : time);
                Arrange();
                bitmap.Clear();
                bitmap.Render(view);
                if (view.Count != items.Length || !items.Any(t => t.TranslatePoint(new Point(0,t.ActualHeight/2), view).Y is > 10 and < 404))
                    throw new InvalidOperationException($"Blank viewport at sample {samples}");
                samples++;
                await Task.Delay(250);
            }
            Check(items.SequenceEqual(Descendants<TextBlock>(view).Where(t => t.Text.Length > 0 && t.Effect == null)), $"{samples} rendered samples, stable labels");
        }
        host.Close();
    }

    private static async Task CheckLookupLifetime()
    {
        var old = new TaskCompletionSource<SongText>();
        var started = new TaskCompletionSource();
        int calls = 0;
        var service = new MusicService(Path.Combine(Output, Guid.NewGuid().ToString()), (song, token) =>
        {
            calls++;
            if (song.Title == "old") { started.SetResult(); return old.Task; }
            if (calls == 2) throw new IOException("fixture");
            return Task.FromResult(new SongText([new(0, "B")], "", "fixture"));
        });
        async Task AwaitResult()
        {
            for (int i = 0; i < 200 && service.LoadingLyrics; i++) await Task.Delay(10);
            Check(!service.LoadingLyrics, "Lookup completed");
        }
        var next = new Song("test", "new", "", 180);
        service.LoadLyrics(next with { Title = "old" });
        await started.Task.WaitAsync(TimeSpan.FromSeconds(3));
        service.Stop();
        service.LoadLyrics(next);
        await AwaitResult();
        Check(service.LyricError && service.Lines.Length == 0, "Error state separate from no lyrics");
        service.RetryLyrics();
        await AwaitResult();
        var document = service.Lines;
        old.SetResult(new SongText([new(0, "A")], "", "old"));
        await Task.Delay(50);
        service.LoadLyrics(next with { Duration = 0 });
        service.LoadLyrics(next with { Duration = 181 });
        Check(!service.LyricError && !service.LoadingLyrics && calls == 3 && service.Lines == document &&
            document.Single().Text == "B", "Retry resolves, stale response ignored, duration jitter preserves document");
        service.Stop();
    }

    private static async Task CheckPausedSeek(KaraokeView view)
    {
        var music = new MusicService(Path.Combine(Output, Guid.NewGuid().ToString()));
        music.Show(true);
        try
        {
            for (int i = 0; i < 150 && (music.Current == null || music.LoadingLyrics); i++) await Task.Delay(100);
            if (music.Current is not { Playing: false, Seek: true } track || music.Lines.Length < 4)
                throw new InvalidOperationException("Needs a paused seekable session with lyrics");
            var document = music.Lines;
            double prior = track.Seconds(DateTimeOffset.UtcNow);
            view.Document(document, "");
            view.Sync(prior);
            try
            {
                var rows = document.Where(line => !string.IsNullOrWhiteSpace(line.Text)).ToArray();
                double wanted = track.Duration * (prior > track.Duration / 2 ? .25 : .75);
                int index = Enumerable.Range(0, rows.Length).MinBy(i => Math.Abs(rows[i].Time / 1000d - wanted));
                double target = rows[index].Time / 1000d;
                view.CanSeek = true;
                view.SeekRequested += music.SeekLyric;
                ClickLyric(Descendants<TextBlock>(view).Where(t => t.Text.Length > 0 && t.Effect == null).ElementAt(index));
                await Task.Delay(1550);
                var paused = music.Current!;
                double current = paused.Seconds(DateTimeOffset.UtcNow);
                view.Sync(current);
                Check(!paused.Playing && Math.Abs(current - target) < 2 && ReferenceEquals(document, music.Lines),
                    $"Live paused seek {prior:F1}s -> {current:F1}s, {music.LyricSource}");
                await Task.Delay(2000);
                Check(music.Current!.Seconds(DateTimeOffset.UtcNow) == current, "Stable paused position");
            }
            finally
            {
                if (music.Current?.Id == track.Id && !music.Current.Playing)
                {
                    music.Command("Seek", prior / track.Duration);
                    await Task.Delay(1400);
                    Check(Math.Abs(music.Current!.Seconds(DateTimeOffset.UtcNow) - prior) < 2, "Original position restored");
                }
            }
        }
        finally { music.Stop(); }
    }
}
