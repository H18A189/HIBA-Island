using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using HibaIsland.Core;
using HibaIsland.Platform;
using HibaIsland.Views;

internal static partial class Program
{
    private static async Task CheckCodex(string[] args)
    {
        bool live = args.Contains("--live");
        if (live && args.Contains("--history"))
        {
            var home = Environment.GetEnvironmentVariable("CODEX_HOME") ??
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".codex");
            var log = new DirectoryInfo(Path.Combine(home,"sessions")).EnumerateFiles("rollout-*.jsonl",
                SearchOption.AllDirectories).MaxBy(f => f.LastWriteTimeUtc)!;
            using var reader = new StreamReader(new FileStream(log.FullName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite | FileShare.Delete));
            var cursor = new CodexSessions.Cursor();
            int completed = 0;
            while (reader.ReadLine() is { } line)
            {
                if (!line.AsSpan(0, Math.Min(120,line.Length)).Contains("\"event_msg\"",StringComparison.Ordinal)) continue;
                var state = cursor.Item?.Phase;
                cursor.Parse(line);
                if (state == WorkPhase.Running && cursor.Item?.Phase == WorkPhase.Done) completed++;
            }
            Check(completed > 0, $"Historical completions parsed: {completed}");
        }
        var root = Path.Combine(Output,Guid.NewGuid().ToString());
        var folder = Directory.CreateDirectory(Path.Combine(root,"sessions")).FullName;
        var path = Path.Combine(folder,"rollout-test.jsonl");
        string Record(object payload) => JsonSerializer.Serialize(new { timestamp = DateTimeOffset.UtcNow, type = "event_msg", payload }) + "\r\n";
        void Emit(object payload) => File.AppendAllText(path,Record(payload));
        var prefs = new Preferences { IdleEnabled = false, HideInFullscreen = false, AutoCollapse = false,
            CodexDoneSeconds = 5, CodexMotion = 80 };
        var store = new PreferencesStore(root,Errors.Add);
        store.Save(prefs);
        Check(store.Load() is { CodexMotion: 80, CodexDoneSeconds: 5 }, "Codex preferences round-trip");
        var vm = new IslandViewModel { Work = new(() => live ? CodexSessions.Local() : new CodexSessions(root)) };
        var alerts = new List<WorkPhase>();
        vm.Events.Activity += work => alerts.Add(work.Phase);
        using var services = new SystemModules(root, new PlayerMixer(), new PowerFake(), vm.Events);
        vm.Systems = services;
        bool weather = live && args.Contains("--weather-combo");
        if (weather) vm.Weather = new(root);
        foreach (var t in prefs.Tiles) t.Enabled = t.Id == "chat" || live && t.Id == "music" || weather && t.Id == "weather";
        using var manager = new ModuleManager(services.All,Errors.Add);
        var island = new IslandWindow(vm,prefs,manager);
        island.Start();
        var stage = island.Surface;
        async Task Wait(Func<bool> ready, string message)
        {
            for (int i = 0; i < 130 && !ready(); i++) await Task.Delay(80);
            Check(ready(),message);
            await Task.Delay(490);
        }
        await Wait(() => vm.Work.Empty != "Поиск задач…","Source initialized");
        if (!live)
        {
            Check(vm.Work.Items.Length == 0,"No active tasks");
            vm.State.Toggle();
            await Task.Delay(500);
            Click(stage,"ChatGPT и Codex");
            await Task.Delay(500);
            Save(island,"codex-idle");
            Click(stage,"Назад");
            await Task.Delay(500);
            vm.State.Toggle();
            await Task.Delay(490);
            var first = Record(new { type = "task_started", turn_id = "1" });
            File.WriteAllText(path, first[..^5]);
            await Task.Delay(650);
            Check(vm.Work.Items.Length == 0,"Partial JSON ignored");
            File.AppendAllText(path,first[^5..]);
            Emit(new { type = "plan_update", plan = new[] { new { step = "Сборка", status = "completed" },
                new { step = "Проверка интерфейса", status = "in_progress" }, new { step = "Документация", status = "pending" } } });
        }
        await Wait(() => vm.CompactWork != null,"Active task detected");
        var work = vm.CompactWork!;
        Console.WriteLine($"Live={live} phase={work.Phase} project={work.Project == "HIBA-Island"} title={work.Title.Length > 0} stage={work.Stage.Length > 0} progress={work.Progress} music={services.Music.Current?.Playing} cover={services.Music.Cover != null}");
        if (live) Check(work.Project == "HIBA-Island" && work.Phase == WorkPhase.Running && alerts.Count == 0,"Real Codex session, no historical notification");
        else Check(work.Progress == 33 && alerts.SequenceEqual(new[]{WorkPhase.Running}),"One notification and actual step ratio");
        foreach (var screen in Desktop.Displays())
        {
            prefs.Monitor = screen.Name;
            island.Apply(prefs);
            await Task.Delay(540);
            var clock = Descendants<TextBlock>(stage).First(b => b.Text == vm.Time);
            Check(Math.Abs(clock.PointToScreen(new(clock.ActualWidth/2,0)).X - screen.Work.Left - screen.Work.Width/2d) < 2,
                "Clock centered on " + screen.Name);
        }
        if (weather) await Wait(()=>vm.Weather?.Data != null,"Live forecast in Codex mode");
        Save(island,live ? "codex-live" : "codex-plan-fixture");
        if (live && services.Music.Current?.Playing == true)
        {
            Check(stage.ActualWidth == 410 || stage.ActualWidth == 286,"Real simultaneous playback");
            if (weather) Check(vm.Temperature=="","Music hides weather");
            Save(island,"codex-combined");
            prefs.CodexCompact = false;
            island.Apply(prefs);
            await Task.Delay(480);
            Check(stage.ActualWidth == 260 && vm.State.Playing, "Music stays active when compact badge disabled");
            Save(island,"codex-music-only");
            prefs.CodexCompact = true;
            prefs.Tiles.Single(t => t.Id == "music").Enabled = false;
            island.Apply(prefs);
            await Task.Delay(650);
            Save(island,"codex-only");
        }
        if (weather)
        {
            Check(vm.Temperature.Length>0 && vm.CompactWork != null,"Codex and next-hour weather");
            Save(island,"weather-codex");
        }
        Click(stage,Scenes.BadgeLabel);
        await Task.Delay(520);
        Check(vm.State.Current?.Panel == "chat","Badge opens directly");
        Save(island,live ? "codex-panel-live" : "codex-panel-fixture");
        if (!live)
        {
            Emit(new { type = "exec_approval_request" });
            await Wait(() => vm.CompactWork?.Phase == WorkPhase.Waiting,"Approval event");
            Save(island,"codex-wait-fixture");
            Emit(new { type = "task_complete", turn_id = "incorrect" });
            await Task.Delay(650);
            Check(vm.CompactWork?.Phase == WorkPhase.Waiting,"Unrelated completion ignored");
            Emit(new { type = "task_complete", turn_id = "1" });
            await Wait(() => vm.CompactWork?.Phase == WorkPhase.Done,"Completion");
            Save(island,"codex-done-fixture");
            Click(stage,"Назад");
            await Task.Delay(500);
            vm.State.Toggle();
            var widths = new HashSet<double>();
            for (int i=0; i<330; i++)
            {
                widths.Add(stage.ActualWidth);
                if (vm.CompactWork == null && !island.Animating) break;
                await Task.Delay(20);
            }
            Check(vm.CompactWork == null && (!SystemParameters.ClientAreaAnimation || widths.Count > 2),"Completion expires smoothly");
            Check(stage.ActualWidth == 260 && alerts.Count == 3,"Return to capsule without duplicate alerts");
            Emit(new { type = "task_started", turn_id = "2" });
            Emit(new { type = "error" });
            await Wait(() => vm.CompactWork?.Phase == WorkPhase.Failed,"Failure event");
            File.WriteAllText(Path.Combine(folder,"rollout-next.jsonl"),Record(new { type = "task_started", turn_id = "3" }));
            await Wait(() => vm.Work.Items.Length == 2 && vm.CompactWork?.Id == "3","Multiple tasks, running first");
            Directory.Move(folder,folder + "-offline");
            island.Apply(prefs);
            await Wait(() => vm.Work.Empty.Contains("недоступен"),"Unavailable source");
            prefs.CodexEnabled = false;
            island.Apply(prefs);
            Check(vm.Work.Items.Length == 0 && !vm.State.Tracking,"Disable monitoring");
        }
        island.Close();
        Check(Errors.Count == 0,"No integration errors");
        if (args.Contains("--launch"))
            foreach (var target in new[]{ ChatTarget.New, ChatTarget.ChatGPT, ChatTarget.Codex })
            {
                Console.WriteLine($"{target} {await ChatLauncher.Open(target)}");
                await Task.Delay(1300);
            }
    }
}
