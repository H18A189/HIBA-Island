using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Interop;
using System.Windows.Threading;
using HibaIsland;
using HibaIsland.Core;
using HibaIsland.Views;
using HibaIsland.Platform;

internal static partial class Program
{
    [DllImport("user32.dll")]
    private static extern nint WindowFromPoint(System.Drawing.Point point);
    [DllImport("user32.dll")]
    private static extern nint SendMessage(nint hwnd, int message, nint w, nint l);
    private static readonly string Output = Path.GetFullPath("artifacts/checks");
    private static readonly List<Exception> Errors = [];

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
        Console.WriteLine("OK  " + message);
    }

    [STAThread]
    public static int Main(string[] args)
    {
        Directory.CreateDirectory(Output);
        Diagnostics.DirectoryPath = Output;
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources = new ResourceDictionary { Source = new Uri("/HibaIsland;component/Views/Styles.xaml", UriKind.Relative) };
        // Dispatch without App.Run so the production startup path never touches user settings.
        var frame = new DispatcherFrame();
        int result = 1;
        Dispatcher.CurrentDispatcher.InvokeAsync(async () =>
        {
            try
            {
                if (args.Contains("--interactive")) await CheckPointer();
                else if (args.Contains("--player-probe"))
                {
                    var shuffle = await Task.Run(() => YandexShuffle.Access(false));
                    Console.WriteLine($"Yandex shuffle available={shuffle.Available}, state={shuffle.Active}");
                    var mixer = new WindowsAudio().Read(true);
                    Console.WriteLine($"Yandex audio sessions={mixer.Apps.Count(x => MusicService.IsYandex(x.Name, null))}");
                }
                else if (args.Contains("--weather")) await CheckWeather(args.Contains("--live"));
                else if (args.Contains("--switch-codex")) Console.WriteLine(await ChatLauncher.Open(ChatTarget.Codex));
                else if (args.Contains("--new-chat"))
                {
                    var status = await ChatLauncher.Open(ChatTarget.New);
                    Check(status == "Новый чат в приложении", status);
                }
                else if (args.Contains("--codex")) await CheckCodex(args);
                else if (args.Contains("--karaoke")) await CheckKaraoke(args);
                else if (args.Contains("--lyrics")) await CheckLyrics(args);
                else if (args.Contains("--music")) await CheckMusic();
                else if (args.Contains("--notch")) await CheckNotch();
                else if (args.Contains("--typing")) await CheckTyping();
                else if (args.Contains("--system")) await CheckSystem();
                else await Run();
                result = 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); }
            finally { frame.Continue = false; }
        });
        Dispatcher.PushFrame(frame);
        return result;
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(nint hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong(nint hwnd, int index, int style);

    // Expose the test copy in the taskbar for external pointer testing. Keep WS_EX_NOACTIVATE.
    private static async Task CheckPointer()
    {
        var prefs = new Preferences { Offset = 0, AutoCollapse = false, HideInFullscreen = false };
        var vm = new IslandViewModel();
        using var manager = new ModuleManager(Catalog.All.Select(t => new DemoModule(t)), Errors.Add);
        var window = new IslandWindow(vm, prefs, manager) { Title = "HIBA Island · Pointer test", ShowInTaskbar = true };
        window.SourceInitialized += (_, _) =>
            SetWindowLong(window.Handle, -20, (GetWindowLong(window.Handle, -20) & ~0x80) | 0x40000);
        int clicks = 0;
        window.PreviewMouseDown += (_, e) => { if (e.ChangedButton == System.Windows.Input.MouseButton.Left) clicks++; };
        var done = new TaskCompletionSource();
        var states = new List<Mode>();
        vm.State.Changed += () =>
        {
            states.Add(vm.State.Mode);
            Console.WriteLine($"Pointer {clicks}, {vm.State.Mode}");
            if (clicks >= 2 && vm.State.Mode == Mode.Compact) done.TrySetResult();
        };
        window.Start();
        await Task.WhenAny(done.Task, Task.Delay(120000));
        await Task.Delay(500);
        window.Close();
        Check(done.Task.IsCompleted && states.Contains(Mode.Expanded) && states.First() == Mode.Compact,
            "Pointer woke notch, expanded and collapsed");
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t) yield return t;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }

    private static void Click(FrameworkElement element, string name)
    {
        var all = Descendants<Button>(element).ToArray();
        var b = all.FirstOrDefault(b => AutomationProperties.GetName(b).StartsWith(name)) ??
            throw new InvalidOperationException(name + " missing among " + string.Join(", ", all.Select(AutomationProperties.GetName)));
        var peer = new ButtonAutomationPeer(b);
        ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)!).Invoke();
    }

    private sealed class FailingModule : IIslandModule
    {
        public Tile Descriptor => Catalog.All[0];
        public bool Stopped { get; private set; }
        public void Start() => throw new InvalidOperationException("test");
        public void Stop() => Stopped = true;
    }

    private static void CheckCore()
    {
        var broken = new FailingModule();
        int failures = 0;
        using var mgr = new ModuleManager([broken, new DemoModule(Catalog.All[1])], _ => failures++);
        var good = mgr.Apply(Catalog.Defaults());
        Check(good.Count == 1 && good[0].Tile.Id == "vpn" && failures == 1 && broken.Stopped, "Module failure isolated");
        var state = new IslandState();
        state.Notify(Notice.Example);
        state.Dismiss();
        Check(state.Mode == Mode.Compact, "Return to compact");
        var invalid = new Preferences { Scale = 800, Opacity = -10, Tiles = [new() { Id = "missing" }, new() { Id = "vpn" }, new() { Id = "vpn" }] };
        invalid.Normalize();
        Check(invalid.Scale == 150 && invalid.Opacity == 60 &&
            invalid.Tiles.Select(t => t.Id).Distinct().Count() == Catalog.All.Length, "Settings validation");
    }

    private static void Save(FrameworkElement element, string name)
    {
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth),
            (int)Math.Ceiling(element.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(64, 87, 111)), null,
                new(0, 0, bitmap.PixelWidth, bitmap.PixelHeight));
            dc.DrawRectangle(new VisualBrush(element) { ViewboxUnits = BrushMappingMode.Absolute,
                Viewbox = new(0, 0, element.ActualWidth, element.ActualHeight) }, null,
                new(0, 0, element.ActualWidth, element.ActualHeight));
        }
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(Path.Combine(Output, name + ".png"));
        encoder.Save(file);
    }

    private static async Task Run()
    {
        CheckCore();
        var prefs = new Preferences { IdleEnabled = false, AutoCollapse = false, HideInFullscreen = false };
        var vm = new IslandViewModel();
        using var manager = new ModuleManager(Catalog.All.Select(t => new DemoModule(t)), Errors.Add);
        var island = new IslandWindow(vm, prefs, manager);
        var focus = Desktop.GetForegroundWindow();
        island.Start();
        await Task.Delay(350);
        Console.WriteLine($"HWND island={island.Handle} initial={focus} shown={Desktop.GetForegroundWindow()}");
        var stage = island.Surface;
        double CenterX() => stage.PointToScreen(new(stage.ActualWidth / 2, 0)).X;
        var screen = Desktop.Resolve(prefs.Monitor);
        double expected = screen.Work.Left + screen.Work.Width / 2.0;
        Console.WriteLine($"{screen.Label}  DPI={Desktop.GetDpiForWindow(island.Handle)}  stage={stage.RenderSize}");
        Check(Math.Abs(CenterX() - expected) < 2, $"Centered at {CenterX()} / {expected}");
        Check(WindowFromPoint(new((int)expected, (int)stage.PointToScreen(new(0, 26)).Y)) == island.Handle, "Island hit test");
        var outside = stage.PointToScreen(new(-45, 24));
        Check(WindowFromPoint(new((int)outside.X, (int)outside.Y)) != island.Handle, "Transparent margins pass through");
        Check(SendMessage(island.Handle, 0x0021, 0, 0) == 3, "WM_MOUSEACTIVATE returns MA_NOACTIVATE");
        Save(island, "compact");
        double initial = stage.ActualWidth;
        Click(stage, "Раскрыть");
        var widths = new List<double>();
        var drift = new List<double>();
        for (int i = 0; i < 21; i++)
        {
            await Task.Delay(22);
            widths.Add(stage.ActualWidth);
            drift.Add(Math.Abs(CenterX() - expected));
        }
        Console.WriteLine(string.Join(" ", widths.Select(w => $"{w:F0}")));
        Check(vm.State.Mode == Mode.Expanded && stage.ActualWidth > initial && !island.Animating, "Expanded");
        Check(!SystemParameters.ClientAreaAnimation || widths.Distinct().Count() >= 3, "Intermediate frames or OS reduced motion");
        Check(drift.Max() < 2, $"Max center drift {drift.Max():F2} px");
        Console.WriteLine($"After click foreground={Desktop.GetForegroundWindow()}");
        Check(Desktop.GetForegroundWindow() != island.Handle, "Island did not activate");
        Save(island, "expanded");
        Click(stage, "Telegram");
        await Task.Delay(480);
        Check(vm.State.Current?.IsDetail == true, "Card detail");
        Save(island, "detail");
        vm.Events.Post(Notice.Example);
        Click(stage, "Вернуться");
        await Task.Delay(480);
        Check(vm.State.Current == Notice.Example, "Queued notice");
        Save(island, "event");
        await Task.Delay(4100);
        Check(vm.State.Mode == Mode.Expanded, "Auto return to expanded");
        Click(stage, "Свернуть");
        await Task.Delay(490);
        Check(vm.State.Mode == Mode.Compact && stage.ActualWidth == initial, "Collapse");
        foreach (var display in Desktop.Displays())
        {
            prefs.Monitor = display.Name;
            prefs.AtBottom = true;
            prefs.Scale = 125;
            prefs.Light = true;
            island.Apply(prefs);
            await Task.Delay(350);
            double dpi = Desktop.GetDpiForWindow(island.Handle) / 96d;
            double actual = stage.PointToScreen(new(stage.ActualWidth, 0)).X - stage.PointToScreen(new(0, 0)).X;
            Check(Math.Abs(CenterX() - (display.Work.Left + display.Work.Width / 2d)) < 2 &&
                Math.Abs(actual - initial * 1.25 * dpi) < 2, $"{display.Label} DPI={dpi * 96} scale=125%");
        }
        vm.State.Toggle();
        await Task.Delay(510);
        Save(island, "light");
        island.SetHidden(true);
        Check(!island.IsVisible, "Tray hide");
        island.SetHidden(false);
        Check(island.IsVisible, "Tray restore");
        prefs.AutoCollapse = true;
        prefs.Scale = 100;
        prefs.Light = prefs.AtBottom = false;
        island.Apply(prefs);
        await Task.Delay(3500);
        Check(vm.State.Mode == Mode.Compact || stage.IsMouseOver, "Auto-collapse outside");
        var store = new PreferencesStore(Output, Errors.Add);
        var editor = new EditorWindow(prefs, false, (p, _) => store.Save(p)) { ShowActivated = false };
        editor.Show();
        await Task.Delay(320);
        Save(editor, "editor");

        var buttons = Descendants<Button>(editor).ToArray();
        Button Find(string caption) => buttons.First(b => b.Content?.ToString() == caption);
        void Act(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Act(Find("Большой"));
        Act(Find("↓"));
        var weather = Descendants<CheckBox>(editor).First(c => c.DataContext is TileEditor t && t.Choice.Id == "weather");
        weather.SetCurrentValue(CheckBox.IsCheckedProperty, false);
        Act(Find("Тёмная тема"));
        Act(Find("Сверху"));
        var sliders = Descendants<Slider>(editor).ToArray();
        sliders[1].SetCurrentValue(Slider.ValueProperty, 135d);
        await Task.Delay(150);
        Check(Descendants<TextBlock>(editor).Any(t => t.Text == "135%"), "Slider label");
        Act(Find("Сохранить"));
        var saved = store.Load();
        Check(saved.Tiles[1].Id == "music" && saved.Tiles[1].Size == TileSize.Small &&
            !saved.Tiles.Single(t => t.Id == "weather").Enabled && saved.Light && saved.AtBottom &&
            saved.Scale == 135 && saved.Monitor == prefs.Monitor, "Editor persistence");
        Check(!prefs.Light && prefs.Tiles[0].Size == TileSize.Large && prefs.Tiles[0].Id == "music", "Editor isolated draft");
        foreach (var t in saved.Tiles) t.Size = TileSize.Large;
        island.Apply(saved);
        Check(vm.Pages.Count >= 2 && !vm.Enabled("weather"), "Paging and disabled block");
        if (vm.State.Mode != Mode.Expanded) vm.State.Toggle();
        await Task.Delay(560);
        Console.WriteLine($"Paging {vm.State.Mode} pages={vm.Pages.Count} visible={island.IsVisible} motion={island.Animating}");
        Save(island, "paged");
        int previous = vm.PageIndex;
        Click(stage, "Следующая страница");
        await Task.Delay(460);
        Check(vm.PageIndex != previous, "Page button");
        foreach (var t in saved.Tiles) t.Enabled = false;
        island.Apply(saved);
        Check(vm.Pages.Count == 1 && vm.Page.Columns.Count == 0, "Clock remains with no active modules");
        var cover = new Window { ShowActivated = false, WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, AllowsTransparency = true,
            Background = Brushes.Transparent, Width = 100, Height = 100 };
        cover.Show();
        var handle = new WindowInteropHelper(cover).Handle;
        var full = screen with { Work = screen.Bounds };
        Desktop.Place(handle, full, screen.Bounds.Width, screen.Bounds.Height, 0, false);
        Check(Desktop.IsFullscreen(screen, island.Handle, handle), "Fullscreen window detected");
        Desktop.Place(handle, full, 640, 480, 0, false);
        Check(!Desktop.IsFullscreen(screen, island.Handle, handle), "Windowed app excluded");
        cover.Close();
        island.Close();
        Check(Errors.Count == 0, "No module failures");
    }
}

