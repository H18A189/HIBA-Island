using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using HibaIsland.Core;
using HibaIsland.Views;
using HibaIsland.Platform;

internal static partial class Program
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }
    private sealed class PowerFake : IPower
    {
        public bool CanSleep => true;
        public List<PowerAction> Calls { get; } = [];
        public Task Execute(PowerAction action) { Calls.Add(action); return Task.CompletedTask; }
    }

    private sealed class Mixer : IAudio
    {
        public int Writes;
        public AudioSample Read(bool mixer) => new(new("out","Наушники (Test Audio)",48,false),
            new("in","Тестовый микрофон",70,true), mixer ?
                [new("a","Player",75,false),new("b","Application",48,true),new("c","System",50,false)] : []);
        public void Change(string device, bool input, string? session, int? level, bool? mute) => Writes++;
    }

    private static async Task CheckTyping()
    {
        var vm = new IslandViewModel();
        using var services = new SystemModules(Path.Combine(Output, "typing-" + Guid.NewGuid().ToString("N")),
            new Mixer(), new PowerFake(), vm.Events);
        vm.Systems = services;
        using var manager = new ModuleManager(services.All, Errors.Add);
        var prefs = new Preferences { IdleEnabled = false, AutoCollapse = false, HideInFullscreen = false, AtBottom = true };
        var window = new IslandWindow(vm, prefs, manager) { Title = "HIBA Island · Notes test", ShowInTaskbar = true };
        window.SourceInitialized += (_, _) =>
            SetWindowLong(window.Handle, -20, (GetWindowLong(window.Handle, -20) & ~0x80) | 0x40000);
        window.Start();
        vm.Events.Post(Notice.For(Catalog.All.Single(t => t.Id == "notes")));
        var saved = new TaskCompletionSource();
        services.Notes.Changed += () => { if (services.Notes.Items.Count > 0) saved.TrySetResult(); };
        await Task.WhenAny(saved.Task, Task.Delay(105000));
        await Task.Delay(1200);
        window.Close();
        Check(saved.Task.IsCompleted, "Keyboard input saved");
    }

    private static async Task CheckSystem()
    {
        var clock = new Clock();
        var mock = new PowerFake();
        var timer = new PowerTimer(mock, clock);
        var request = timer.Prepare(PowerAction.Shutdown, 0);
        await timer.Confirm(new(PowerAction.Shutdown, 0));
        timer.Cancel();
        await timer.Confirm(request);
        Check(mock.Calls.Count == 0, "No unconfirmed shutdown");
        await timer.Confirm(timer.Prepare(PowerAction.Restart, 5));
        timer.Cancel();
        clock.Now = clock.Now.AddMinutes(5);
        await timer.CheckDue();
        Check(mock.Calls.Count == 0, "Cancelled timer stays cancelled");
        await timer.Confirm(timer.Prepare(PowerAction.Sleep, 2));
        clock.Now = clock.Now.AddMinutes(2);
        await timer.CheckDue();
        await timer.CheckDue();
        Check(mock.Calls.SequenceEqual([PowerAction.Sleep]), "Confirmed timer executes once on fake");
        await timer.Confirm(timer.Prepare(PowerAction.Shutdown, 3));
        clock.Now = clock.Now.AddMinutes(4);
        await timer.CheckDue();
        Check(mock.Calls.Count == 1, "Late timer suppressed");
        Check(ComputerMetrics.CpuLoad(500, 300) == 40 && ComputerMetrics.CpuLoad(0, 0) == null, "CPU intervals");
        Check(NetworkMetrics.Mbps(100, 1_000_100, 2) == 4 && NetworkMetrics.Mbps(12, 0, 1) == null, "Rate and counter reset");
        var legacy = new Preferences { Tiles = Catalog.Defaults().Take(8).Reverse().ToList() };
        legacy.Tiles[0].Enabled = false;
        legacy.Normalize();
        Check(legacy.Tiles.Count == 12 && legacy.Tiles[0].Id == "sound" && !legacy.Tiles[0].Enabled &&
            legacy.Tiles[8].Id == "internet", "V0.1 order and opt-outs retained");
        Check((await NetworkMetrics.PingHost("127.0.0.1", default)).EndsWith("мс"), "ICMP loopback only");
        var audio = new WindowsAudio().Read(true);
        Console.WriteLine($"Real Core Audio read only: output={audio.Output != null}, mic={audio.Input != null}, apps={audio.Apps.Count}");
        string dir = Path.Combine(Output, "system-" + Guid.NewGuid().ToString("N"));
        string file = Path.Combine(dir, "sample.bin");
        var store = new TextStore(file, true);
        store.Load(false, 10);
        var id = store.Save("private-sample");
        store.Pin(id);
        for (int i = 0; i < 13; i++) store.Save("item" + i);
        store.Save("item12");
        Check(!File.Exists(file) && store.Items.Count == 10 && store.Items[0].Id == id &&
            store.Search("ITEM12").Count() == 1, "Memory history, search, pins, dedup and trimming");
        store.Configure(true, 10);
        Check(!Encoding.UTF8.GetString(File.ReadAllBytes(file)).Contains("private-sample"), "No plaintext");
        var history = new TextStore(file, true);
        history.Load(true, 10);
        Check(history.Items[0].Text == "private-sample", "DPAPI current user round trip");
        history.Clear();
        Check(!File.Exists(file) && history.Items.Count == 0, "Cleared history");
        var config = new HistoryOptions();
        Check(!config.Enabled && !config.Save && config.Excluded("keepassxc") &&
            (config with { Exclusions = "One.exe; two" }).Excluded("ONE"), "Privacy defaults and exclusions");

        var vm = new IslandViewModel();
        var mixer = new Mixer();
        var power = new PowerFake();
        using var services = new SystemModules(dir, mixer, power, vm.Events);
        vm.Systems = services;
        using var manager = new ModuleManager(services.All, Errors.Add);
        var prefs = new Preferences { IdleEnabled = false, AutoCollapse = false, HideInFullscreen = false, AtBottom = true };
        var island = new IslandWindow(vm, prefs, manager);
        island.Start();
        SetWindowLong(island.Handle, -20, GetWindowLong(island.Handle, -20) | 0x20); // Let physical input pass through the automated test.
        var stage = island.Surface;
        async Task Press(string name, int ms = 475) { Click(stage, name); await Task.Delay(ms); }
        await Task.Delay(320);
        Check(!services.History.Listening && services.NotesReady, "No clipboard monitoring by default");
        await Press("Раскрыть");
        await Task.Delay(2130);
        Save(island, "v02-home");
        await Press("Система", 2550);
        Save(island, "v02-system");
        Check(vm.State.Current?.Panel == "system" && services.Computer?.Ram is > 0 &&
            services.Computer.Disks.Length > 0, "System panel live data");
        Console.WriteLine($"CPU {services.Computer?.Cpu}, GPU {services.Computer?.Gpu}, temperature {services.Computer?.GpuTemperature}");
        await Press("Назад");
        await Press("Звук");
        Save(island, "v02-sound");
        Check(mixer.Writes == 0 && Descendants<Slider>(stage).Count() >= 4, "Mixer read without writes");
        await Press("Отключить", 100);
        Check(mixer.Writes == 1, "Mute command targets fake endpoint");
        await Press("Назад");
        await Press("Следующая страница");
        Save(island, "v02-tools");
        await Press("Интернет", 2350);
        Check(services.Network?.Links.Length > 0, "Local interfaces");
        Console.WriteLine($"Rate available {services.Network?.Down != null}, connectivity={services.Network?.Online}");
        await Press("Назад");
        await Press("Питание");
        Save(island, "v02-power");
        Descendants<TextBox>(stage).Single().Text = "5";
        await Press("Выключение", 530);
        Check(power.Calls.Count == 0 && services.Power.Pending != null, "Explicit prompt");
        await Press("Подтвердить", 150);
        Check(power.Calls.Count == 0 && services.Power.Scheduled != null, "Timer armed in memory");
        await Press("Отменить таймер", 120);
        Check(services.Power.Scheduled == null, "Cancel from panel");
        await Press("Назад");
        await Press("Заметки");
        var note = Descendants<TextBox>(stage).Single(b => b.AcceptsReturn);
        note.Text = "Локальная заметка\nПроверить настройки панели";
        await Press("Сохранить", 120);
        await Press("Закрепить", 120);
        note.Text += " и таймер";
        await Press("Сохранить", 120);
        services.Notes.Load();
        await Task.Delay(150);
        Check(services.Notes.Items.Single().Pinned && services.Notes.Items[0].Text.EndsWith("таймер"), "Notes save, edit, pin and reload");
        Save(island, "v02-notes");
        note.Text = "Черновик";
        await Press("Назад");
        await Press("Заметки");
        Check(Descendants<TextBox>(stage).Single(t => t.AcceptsReturn).Text == "Черновик", "Unsaved draft retained");
        await Press("Назад");
        await Press("Буфер обмена");
        Save(island, "v02-history");
        await Press("Приватный режим", 100);
        await Press("Запись выключена", 100);
        await Press("Применить", 100);
        Check(!services.History.Listening && services.History.Options.Private && services.History.Options.Enabled,
            "Private mode does not subscribe");
        services.History.Store.Save("Пробная запись");
        await Task.Delay(100);
        Save(island, "v02-history-list");
        await Press("Очистить всё", 100);
        await Press("Подтвердить", 100);
        Check(services.History.Store.Items.Count == 0, "Clear through UI");
        await Press("Назад");
        prefs.Tiles.ForEach(t => t.Enabled = false);
        island.Apply(prefs);
        Check(!services["system"].Running && !services.History.Listening && !services["sound"].Running, "Disabled lifecycle");
        island.Close();
        Check(Errors.Count == 0 && power.Calls.Count == 0 && !File.Exists(Path.Combine(dir,"diagnostics.log")), "No power actions and no errors");
    }
}
