using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows;
using System.Windows.Controls;
using HibaIsland.Core;
using HibaIsland.Platform;
using HibaIsland.Views;

internal static partial class Program
{
    private static async Task CheckMusic()
    {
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
        using var services = new SystemModules(Path.Combine(Output, "music"), new Mixer(), new PowerFake(), vm.Events);
        vm.Systems = services;
        using var manager = new ModuleManager(services.All, Errors.Add);
        var island = new IslandWindow(vm, prefs, manager);
        island.SourceInitialized += (_, _) => SetWindowLong(island.Handle, -20, GetWindowLong(island.Handle, -20) | 0x20);
        island.Start();
        await Task.Delay(350);
        var visual = Descendants<MusicEdge>(island.Surface).Single();
        prefs.GlowBrightness = 100;
        visual.Update(prefs, true, true, null, cover, colors);
        await Task.Delay(1250);
        Check(visual.Light == 1, "Maximum glow reaches full brightness");
        Save(island, "music-glow-fixture");
        visual.Stop();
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
            var sample = Path.Combine(Output, "timing.lrc");
            File.WriteAllText(sample, "[00:00.00]A\n[00:01.00]B\n[00:02.00]C");
            music.Import(sample, current.Id);
            Check(music.Lines.Length == 3, "Local LRC import");
            await Task.Delay(200);
            Click(stage,"Назад");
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
}
