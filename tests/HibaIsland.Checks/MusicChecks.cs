using System.IO;
using System.Windows;
using System.Windows.Controls;
using HibaIsland.Core;
using HibaIsland.Platform;
using HibaIsland.Views;

internal static partial class Program
{
    private static async Task CheckMusic()
    {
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

        var vm = new IslandViewModel();
        var prefs = new Preferences { IdleEnabled = false, AtBottom = true, AutoCollapse = false, HideInFullscreen = false };
        using var services = new SystemModules(Path.Combine(Output, "music"), new Mixer(), new PowerFake(), vm.Events);
        vm.Systems = services;
        using var manager = new ModuleManager(services.All, Errors.Add);
        var island = new IslandWindow(vm, prefs, manager);
        island.SourceInitialized += (_, _) => SetWindowLong(island.Handle, -20, GetWindowLong(island.Handle, -20) | 0x20);
        island.Start();
        vm.State.Toggle();
        await Task.Delay(2200);
        var music = services.Music;
        var current = music.Current;
        Console.WriteLine($"Windows sessions={music.Players.Length} Yandex={music.Selected?.Yandex} browser={music.Players.Any(p => p.Id.Contains("browser", StringComparison.OrdinalIgnoreCase) || p.Id.Contains("chrome", StringComparison.OrdinalIgnoreCase) || p.Id.Contains("msedge", StringComparison.OrdinalIgnoreCase))}");
        Console.WriteLine($"title={current?.Title.Length > 0} artist={!string.IsNullOrEmpty(current?.Artist)} cover={music.Cover != null} duration={current?.Duration > 0} position={current?.Position.TotalSeconds > 0} playing={current?.Playing} play={current?.Play} pause={current?.Pause} prev={current?.Previous} next={current?.Next} seek={current?.Seek}");
        var stage = island.Surface;
        if (current != null)
        {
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
        prefs.Tiles.Single(t => t.Id == "music").Enabled = false;
        island.Apply(prefs);
        Check(!services["music"].Running && music.Current == null && music.Lines.Length == 0, "Disabled player releases data");
        island.Close();
        Check(Errors.Count == 0, "No module failures");
    }
}
