using System.Threading;
using HibaIsland.Views;

namespace HibaIsland;

public partial class App : Application
{
    private Mutex? _instance;
    private ModuleManager? _modules;
    private SystemModules? _systems;
    private Tray? _tray;
    private IslandWindow? _island;
    private EditorWindow? _editor;
    private PreferencesStore _store = null!;
    private Preferences _current = new();
    private readonly IslandViewModel _vm = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        _instance = new Mutex(false, @"Local\HibaIsland.Foundation", out bool created);
        if (!created) { Shutdown(); return; }
        DispatcherUnhandledException += (_, args) =>
        {
            Diagnostics.Report(args.Exception);
            args.Handled = true;
            MessageBox.Show("Не удалось выполнить действие. Подробности в diagnostics.log.", "HIBA Island",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        };
        try
        {
            _store = new(Diagnostics.DirectoryPath, Diagnostics.Report);
            _current = _store.Load();
            _systems = new(Diagnostics.DirectoryPath, new WindowsAudio(), new WindowsPower(), _vm.Events);
            _vm.Systems = _systems;
            _vm.Work = new(CodexSessions.Local);
            _vm.Weather = new(Diagnostics.DirectoryPath);
            _vm.SelectCity = city =>
            {
                var prefs = _current.Copy();
                prefs.WeatherCity = city;
                _store.Save(prefs);
                _current.WeatherCity = city;
                _vm.Weather.Configure(_current,_vm.Enabled("weather"));
            };
            _modules = new(_systems.All, Diagnostics.Report);
            _island = new(_vm, _current, _modules);
            MainWindow = _island;
            _island.Closed += (_, _) => Shutdown();
            _island.Start();
            _tray = new Tray(() => { SetHidden(false); _vm.State.Toggle(); },
                () => SetHidden(!_island.ManuallyHidden), _vm.Events, Shutdown, _systems.Power);
            _vm.Events.Posted += _ => SetHidden(false);
            _vm.Events.SettingsRequested += ShowEditor;
        }
        catch (Exception ex)
        {
            Diagnostics.Report(ex);
            MessageBox.Show("Не удалось запустить HIBA Island. См. diagnostics.log в папке приложения.",
                "HIBA Island", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private void SetHidden(bool hidden)
    {
        _island!.SetHidden(hidden);
        _tray?.SetHidden(hidden);
    }

    private void ShowEditor()
    {
        if (_editor != null)
        {
            if (_editor.WindowState == WindowState.Minimized) _editor.WindowState = WindowState.Normal;
            _editor.Activate();
            return;
        }
        bool? startup = null;
        try { startup = Desktop.StartupEnabled; }
        catch (Exception ex) { Diagnostics.Report(ex); }
        _editor = new EditorWindow(_current, startup, (prefs, run) =>
        {
            bool changeStartup = run.HasValue && run != startup;
            if (changeStartup) Desktop.SetStartup(run == true);
            try { _store.Save(prefs); }
            catch
            {
                if (changeStartup) Desktop.SetStartup(startup == true);
                throw;
            }
            _current = prefs;
            if (_vm.State.Current != null) _vm.State.Reset();
            _island!.Apply(prefs);
        });
        _editor.BindPlayer(_systems!.Music);
        _island!.SetSettingsOpen(true);
        _editor.Closed += (_, _) =>
        {
            _editor = null;
            _island.SetSettingsOpen(false);
        };
        _editor.Show();
        _editor.Activate();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _tray?.Dispose();
        _modules?.Dispose();
        _systems?.Dispose();
        _instance?.Dispose();
        base.OnExit(e);
    }
}
