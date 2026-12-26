using System.IO;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using HibaIsland.Core;
using HibaIsland.Platform;
using HibaIsland.Views;

internal static partial class Program
{
    // Explicit online integration check. Never print or save song lyrics.
    private static async Task CheckLyrics(string[] args)
    {
        if (args.Contains("--catalog"))
        {
            var library = new LrcLib();
            foreach (var song in new Song[] { new("5opka, MellSher", "XXL", "", 153),
                new("Adele", "Hello", "25", 295), new("Coldplay", "Yellow", "Parachutes", 267) })
            {
                var result = await library.Lookup(song, CancellationToken.None);
                Console.WriteLine($"{song.Artist} / {song.Title} | {result.Source} | lines={result.Lines.Length} plain={result.Plain.Length}");
                Check(result != SongText.Empty, "Online catalog match");
                Check(ReferenceEquals(result, await library.Lookup(song, CancellationToken.None)), "Cache hit");
            }
            return;
        }
        var music = new MusicService(Path.Combine(Output, Guid.NewGuid().ToString()));
        try
        {
            music.Show(true);
            await Task.Delay(750);
            if (args.Contains("--browser"))
            {
                var browser = music.Players.FirstOrDefault(p => p.Id.Contains("browser", StringComparison.OrdinalIgnoreCase)
                    || p.Id.Contains("chrome", StringComparison.OrdinalIgnoreCase) || p.Id.Contains("msedge", StringComparison.OrdinalIgnoreCase));
                Check(browser != null, "Browser GSMTC session");
                music.Select(browser);
                await Task.Delay(500);
            }
            for (int i = 0; i < 240 && (music.Current == null || music.LoadingLyrics); i++) await Task.Delay(100);
            var t = music.Current ?? throw new InvalidOperationException("No GSMTC track");
            int Index() => Lyrics.Index(music.Lines, music.Current!.Seconds(DateTimeOffset.UtcNow));
            Console.WriteLine($"{music.Selected?.Id} | {t.Artist} / {t.Title} | {t.Duration:F1}s | {music.LyricSource} | lines={music.Lines.Length} plain={music.PlainText.Length} index={Index()}");
            Check(music.LyricSource.StartsWith("LRCLIB #") && (music.Lines.Length > 0 || music.PlainText.Length > 0),
                "Automatic lyrics via GSMTC without import");
            if (args.Contains("--watch"))
            {
                var oldLines = music.Lines;
                bool clear = false;
                music.Changed += () =>
                {
                    if (music.Current is { } next && next.Id != t.Id && music.LoadingLyrics)
                        clear |= music.Lines.Length == 0 && music.PlainText.Length == 0;
                };
                for (int i = 0; i < 1800 && (music.Current == null || music.Current.Id == t.Id ||
                    string.IsNullOrWhiteSpace(music.Current.Artist) || music.LoadingLyrics); i++)
                    await Task.Delay(100);
                Check(clear && !ReferenceEquals(oldLines, music.Lines), "Old lyrics cleared during track change");
                Console.WriteLine($"{music.Current?.Artist} / {music.Current?.Title} | {music.LyricSource} | lines={music.Lines.Length} plain={music.PlainText.Length}");
                Check(music.LyricSource.StartsWith("LRCLIB #"), "Second track loaded automatically");
            }
            if (args.Contains("--transport") && music.Current?.Id == t.Id && t.Playing && t.Pause && t.Play && t.Seek && music.Lines.Length > 5)
            {
                double resume = t.Seconds(DateTimeOffset.UtcNow);
                music.Command("Pause");
                try
                {
                    await Task.Delay(900);
                    int paused = Index();
                    if (music.Current is { Playing: false } stopped) resume = stopped.Seconds(DateTimeOffset.UtcNow);
                    await Task.Delay(1100);
                    Check(music.Current is { Playing: false } && Index() == paused, "Paused line stays fixed");
                    if (music.Current?.Id != t.Id) throw new InvalidOperationException("Track changed");
                    music.Command("Seek", .45);
                    await Task.Delay(1400);
                    Check(Math.Abs(music.Current.Seconds(DateTimeOffset.UtcNow) - t.Duration*.45) < 2 &&
                        Index() == Lyrics.Index(music.Lines, t.Duration*.45), $"Seek line {paused} -> {Index()}");
                }
                finally
                {
                    if (music.Current?.Id == t.Id)
                    {
                        music.Command("Seek", resume/t.Duration);
                        await Task.Delay(500);
                        music.Command("Play");
                        await Task.Delay(700);
                    }
                }
            }
        }
        finally { music.Stop(); }
    }

    private sealed class PlayerMixer : IAudio
    {
        public int Level = 65;
        public int Writes;
        public AudioSample Read(bool mixer) => new(new("device", "Output", 83, false), null,
            [new("player", "Яндекс Музыка", Level, false), new("other", "Other", 33, false)]);
        public void Change(string deviceId, bool input, string? sessionId, int? level, bool? mute)
        {
            if (input || deviceId != "device" || sessionId != "player" || mute != null) throw new InvalidOperationException();
            Writes++;
            Level = level!.Value;
        }
    }

    private static async Task CheckMusic()
    {
        CheckBarMotion();
        var state = new IslandState();
        state.ConfigureIdle(true);
        state.SetPlayback(true);
        Check(state.Mode == Mode.Compact, "Playback wakes idle notch");
        state.Toggle();
        state.Leave(true);
        state.Leave(true);
        Check(state.Mode == Mode.Compact, "Playback holds compact after panel collapse");
        state.SetPlayback(false);
        Check(state.Mode == Mode.Compact, "Pause waits for idle delay");
        state.Leave(true);
        Check(state.Mode == Mode.Idle, "Idle restored after pause");
        state.Notify(Notice.Example);
        state.SetPlayback(true);
        Check(state.Mode == Mode.Contextual, "Playback preserves notification");
        state.Dismiss();
        Check(state.Mode == Mode.Compact, "Notification returns to playing capsule");
        var lyrics = Lyrics.Parse("[offset:+100]\n[00:02.30][00:04.300]B\n[00:01.1]A");
        var song = new Song("A", "B", "C", 100);
        var exact = new LrcLib.Entry(1, "B", "A", "C", 100, "[00:01]a\n[00:02]b", null, false);
        Check(LrcLib.Match(song, [exact with { Duration = 105 }, exact with { ArtistName = "X" }]) == SongText.Empty,
            "Reject wrong version or artist");
        Check(LrcLib.Match(song, [exact with { AlbumName = "Z", Id = 2 }, exact]).Source == "LRCLIB #1",
            "Exact album priority");
        Check(LrcLib.Match(song, [exact with { SyncedLyrics = null, PlainLyrics = "abc" }]) is { Plain: "abc", Lines.Length: 0 },
            "Untimed response stays plain");
        Check(lyrics.Length == 3 && Lyrics.Index(lyrics, .9) == -1 && Lyrics.Index(lyrics, 1) == 0 &&
            Lyrics.Index(lyrics, 2.2) == 1 && Lyrics.Index(lyrics, 4.2) == 2, "LRC order, offset, fractions and repeated time stamps");
        Check(MusicService.IsYandex("Яндекс Музыка.exe", null) && MusicService.IsYandex("ru.yandex.desktop.music", null) &&
            !MusicService.IsYandex("browser.exe", null) && MusicService.IsYandex("browser.exe","music.yandex.ru"), "Source identification");
        Check(MusicService.Rank(true, true, false) > MusicService.Rank(false,true,true), "Yandex priority");
        var now = DateTimeOffset.UtcNow;
        var track = new Track("test","","",true,true,true,true,true,true,TimeSpan.Zero,TimeSpan.FromSeconds(60),
            TimeSpan.FromSeconds(5),now,1,TimeSpan.FromSeconds(1),TimeSpan.FromSeconds(58));
        Check(track.Seconds(now.AddSeconds(3)) == 8 && (track with { Playing = false }).Seconds(now.AddSeconds(3)) == 5 &&
            track.SeekTicks(1) == TimeSpan.FromSeconds(58).Ticks, "Playback interpolation and seek limits");

        var folder = Path.Combine(Output, "Lyrics");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "A - B.txt"), "plain");
        Check(Lyrics.Find(folder, "A", "B") is { Plain: "plain", Timed.Length: 0 } &&
            Lyrics.Find(folder, "..\\A", "B").Plain == "", "Local plain text and invalid path");
        File.WriteAllText(Path.Combine(folder, "A - C.lrc"), "[00:00.01]A");
        Check(Lyrics.Find(folder, "A", "C").Timed.Single().Time == 10, "Automatic LRC");
        Check(PlaybackMeter.Matches("ru.yandex.desktop.music", "Яндекс Музыка") &&
            !PlaybackMeter.Matches("chrome.exe", "chrome"), "Reject ambiguous browser peak");
        using var buffer = new MemoryStream();
        var png = new PngBitmapEncoder();
        byte[] rgb = Enumerable.Range(0, 180).SelectMany(i => i < 90 ? new byte[]{255,0,0} : new byte[]{0,0,255}).ToArray();
        png.Frames.Add(BitmapFrame.Create(BitmapSource.Create(180, 1, 96, 96, PixelFormats.Rgb24, null, rgb, 540)));
        png.Save(buffer);
        buffer.Position = 0;
        var (cover, _, colors) = MusicService.Artwork(buffer);
        Check(colors.Contains(Colors.Red) && colors.Contains(Colors.Blue), "Artwork palette");
        var edge = new MusicEdge();
        var settings = new Preferences();
        edge.Update(settings, true, true, null, cover, colors);
        edge.Measure(new(132, 16));
        edge.Arrange(new Rect(0, 0, 132, 16));
        await Task.Delay(650);
        Check(edge.Running && edge.Light > .45, "Playback activates glow");
        new RenderTargetBitmap(132, 16, 96, 96, PixelFormats.Pbgra32).Render(edge);
        edge.Update(settings, true, false, null, cover, colors);
        await Task.Delay(850);
        Check(!edge.Running && edge.Light == 0, "Pause fades and stops frame timer");
        settings.GlowEnabled = false;
        edge.Update(settings, false, true, null, cover, colors);
        Check(!edge.Running, "Disabled glow has no expanded animation");

        var vm = new IslandViewModel();
        var prefs = new Preferences { IdleEnabled = false, AtBottom = true, AutoCollapse = false, HideInFullscreen = false };
        var mixer = new PlayerMixer();
        using var services = new SystemModules(Path.Combine(Output, "music"), mixer, new PowerFake(), vm.Events);
        Check(services.PlayerAudio("unknown.exe") == null && services.PlayerAudio("ru.yandex.desktop.music")?.Session.Id == "player",
            "Music channel selects the player, never master audio");
        vm.Systems = services;
        using var manager = new ModuleManager(services.All, Errors.Add);
        var island = new IslandWindow(vm, prefs, manager);
        island.SourceInitialized += (_, _) => SetWindowLong(island.Handle, -20, GetWindowLong(island.Handle, -20) | 0x20);
        island.Start();
        await Task.Delay(350);
        // Live metadata can arrive during this fixture. Use a separate visual for the synthetic cover.
        var host = (Grid)island.Surface;
        var liveEdge = Descendants<MusicEdge>(host).Single();
        liveEdge.Visibility = Visibility.Hidden;
        var visual = new MusicEdge { Corners = new CornerRadius(22) };
        host.Children.Add(visual);
        prefs.GlowBrightness = 100;
        visual.Update(prefs, true, true, null, cover, colors);
        await Task.Delay(1250);
        Check(visual.Light == 1, "Maximum glow reaches full brightness");
        Save(island, "music-glow-fixture");
        visual.Stop();
        host.Children.Remove(visual);
        liveEdge.Visibility = Visibility.Visible;
        vm.State.Toggle();
        await Task.Delay(2200);
        var music = services.Music;
        var current = music.Current;
        Console.WriteLine($"Windows sessions={music.Players.Length} Yandex={music.Selected?.Yandex} browser={music.Players.Any(p => p.Id.Contains("browser", StringComparison.OrdinalIgnoreCase) || p.Id.Contains("chrome", StringComparison.OrdinalIgnoreCase) || p.Id.Contains("msedge", StringComparison.OrdinalIgnoreCase))}");
        Console.WriteLine($"title={current?.Title.Length > 0} artist={!string.IsNullOrEmpty(current?.Artist)} cover={music.Cover != null} duration={current?.Duration > 0} position={current?.Position.TotalSeconds > 0} playing={current?.Playing} play={current?.Play} pause={current?.Pause} prev={current?.Previous} next={current?.Next} seek={current?.Seek}");
        var stage = island.Surface;
        if (current != null)
        {
            using var meter = new PlaybackMeter();
            Console.WriteLine($"Session meter available={meter.Read(music.Selected?.Id).HasValue}");
            Check(Descendants<TextBlock>(stage).Any(b => b.Text == current.Title), "Live metadata bound to tile");
            Click(stage, "Яндекс Музыка");
            await Task.Delay(650);
            Check(vm.State.Current?.Panel == "music", "Player detail");
            var buttons = Descendants<Button>(stage).ToArray();
            var main = buttons.Single(b => b.IsVisible && AutomationProperties.GetName(b) is "Пауза" or "Воспроизвести");
            var level = Descendants<Slider>(stage).Single(s => AutomationProperties.GetName(s) == "Громкость плеера");
            Check(main.ActualWidth >= 50 && Math.Abs(main.PointToScreen(new(main.ActualWidth/2, 0)).X -
                level.PointToScreen(new(level.ActualWidth/2, 0)).X) < 2 &&
                level.PointToScreen(new()).Y > main.PointToScreen(new(0, main.ActualHeight)).Y, "Large centered controls above volume");
            Check(buttons.Any(b => AutomationProperties.GetName(b) == "Вперемешку") &&
                !buttons.Any(b => AutomationProperties.GetName(b) == "Выбрать плеер"), "Shuffle replaces settings in player");
            if (music.Selected != null && MusicService.IsYandex(music.Selected.Id, null))
            {
                Check(level.IsEnabled && level.Value == 65 && mixer.Writes == 0, "Opening player leaves volume unchanged");
                level.Value = 42;
                await Task.Delay(150);
                Check(mixer.Writes == 1 && mixer.Level == 42, "Volume slider writes only to fake player session");
            }
            for (int i = 0; i < 120 && music.LoadingLyrics; i++) await Task.Delay(100);
            if (music.LyricSource.StartsWith("LRCLIB #"))
            {
                var displayed = Descendants<TextBlock>(stage).Select(b => b.Text).ToHashSet();
                Check(displayed.Any(text => text.Contains(music.LyricSource)) &&
                    (music.Lines.Any(line => line.Text.Length > 0 && displayed.Contains(line.Text)) ||
                    music.PlainText.Length > 0 && displayed.Contains(music.PlainText)),
                    $"Automatic lyrics visible in player ({music.LyricSource}, timed={music.Lines.Length})");
                if (music.Current?.Playing == true && music.Lines.Length > 0)
                {
                    var live = Descendants<KaraokeView>(stage).Single();
                    var samples = new HashSet<(int Line, int Word)>();
                    for (int i = 0; i < 30 && music.Current?.Id == current.Id; i++)
                    {
                        await Task.Delay(100);
                        if (live.ActiveWord >= 0) samples.Add((live.Active, live.ActiveWord));
                    }
                    Console.WriteLine($"Live word positions in 3s: {samples.Count}");
                }
            }
            var sample = Path.Combine(Output, "timing.lrc");
            File.WriteAllText(sample, "[00:00.00]A\n[00:01.00]B\n[00:02.00]C");
            music.Import(sample, current.Id);
            Check(music.Lines.Length == 3, "Local LRC import");
            await Task.Delay(200);
            var viewport = Descendants<KaraokeView>(stage).Single();
            Check(!buttons.Any(b => AutomationProperties.GetName(b) is "Импорт LRC" or "Текст в Яндекс Музыке") &&
                viewport.Parent is Grid { ContextMenu.Items.Count: 2 } && viewport.ActualHeight >= 450,
                "Lyrics use freed space and reserve both actions for the context menu");
            var preview = new[] { "Проба звука", "Вступление", "Начинается новая часть",
                "Длинная строка переносится и оставляет место следующей", "Текущая строка по центру",
                "Здесь продолжается куплет", "Плавный переход", "Завершение" };
            viewport.Document(preview.Select((line, i) => new Lyric(i * 1000, line)).ToArray(), "");
            viewport.Sync(4.44);
            stage.UpdateLayout();
            Save(island, "karaoke-fixture");
            Click(stage,"Назад");
            await Task.Delay(520);
            Click(stage, "Яндекс Музыка");
            await Task.Delay(520);
            Check(ReferenceEquals(viewport, Descendants<KaraokeView>(stage).Single()) && viewport.Count == 3,
                "Reopening reuses karaoke scene and binds current document");
            Click(stage, "Назад");
        }
        else Check(Descendants<TextBlock>(stage).Any(b => b.Text == music.Message), "Empty state");
        await Task.Delay(450);
        if (music.Current?.Playing == true)
        {
            prefs.IdleEnabled = true;
            island.Apply(prefs);
            vm.State.Leave(true);
            await Task.Delay(prefs.IdleDelayMs + 500);
            if (music.Current?.Playing == true)
                Check(vm.State.Mode == Mode.Compact && island.Surface.ActualWidth == 260,
                    "Live playback keeps capsule after idle timeout");
        }
        prefs.Tiles.Single(t => t.Id == "music").Enabled = false;
        island.Apply(prefs);
        Check(!services["music"].Running && music.Current == null && music.Lines.Length == 0, "Disabled player releases data");
        island.Close();
        Check(Errors.Count == 0, "No module failures");
    }

    private static void CheckBarMotion()
    {
        var loud = new MusicEdge();
        var quiet = new MusicEdge();
        var low = Enumerable.Repeat(1d, 6).ToArray();
        var high = new double[6];
        for (int frame = 0; frame < 200; frame++)
        {
            var a = loud.UpdateBars(1, frame * .05);
            var b = quiet.UpdateBars(.01, frame * .05);
            if (frame < 20) continue;
            if (a.ToArray().Max() - a.ToArray().Min() < .09)
                throw new InvalidOperationException("Bars aligned at frame " + frame);
            for (int i = 0; i < a.Length; i++)
            {
                if (Math.Abs(a[i] - b[i]) > .001) throw new InvalidOperationException("Volume bias");
                low[i] = Math.Min(low[i], a[i]);
                high[i] = Math.Max(high[i], a[i]);
            }
        }
        Check(high.Max() < .7 && high.Zip(low, (h, l) => h - l).Min() > .25,
            $"Bars retain motion at 1% and 100% input, height range {(.16 + .84 * low.Min()):P0}–{(.16 + .84 * high.Max()):P0}");
        var steady = loud.UpdateBars(1, 10);
        var beat = quiet.UpdateBars(.04, 10);
        Check(beat[2] > steady[2] && beat[2] < .9, "Relative transient accents the bars without saturation");
    }
}
