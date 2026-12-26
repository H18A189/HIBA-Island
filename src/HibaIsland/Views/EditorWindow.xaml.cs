using System.Collections.ObjectModel;
using System.ComponentModel;

namespace HibaIsland.Views;

public sealed class TileEditor(TileChoice choice) : INotifyPropertyChanged
{
    public TileChoice Choice => choice;
    public string Title
    {
        get
        {
            var tile = Catalog.All.First(d => d.Id == Choice.Id);
            return tile.Title + (tile.Live ? "" : " · демо");
        }
    }
    public string SizeLabel => Choice.Size == TileSize.Large ? "Большой" : "Малый";
    public event PropertyChangedEventHandler? PropertyChanged;
    public void Resize()
    {
        Choice.Size = Choice.Size == TileSize.Small ? TileSize.Large : TileSize.Small;
        PropertyChanged?.Invoke(this, new(nameof(SizeLabel)));
    }
}

public sealed class EditorViewModel(Preferences initial, bool? startup) : INotifyPropertyChanged
{
    public Preferences Draft { get; } = initial.Copy();
    public ObservableCollection<TileEditor> Items { get; } = new(initial.Tiles.Select(t => new TileEditor(t.Copy())));
    public bool Startup { get; set; } = startup == true;
    public bool CanSetStartup => startup.HasValue;
    public string DisplayLabel => Draft.Monitor == "" ? "Основной монитор Windows" :
        Desktop.Displays().Find(s => s.Name == Draft.Monitor)?.Label ?? "Экран отключён · используется основной";
    public string ThemeLabel => Draft.Light ? "Светлая тема" : "Тёмная тема";
    public string PlacementLabel => Draft.AtBottom ? "Снизу" : "Сверху";
    public event PropertyChangedEventHandler? PropertyChanged;

    public void CycleMonitor()
    {
        var names = Desktop.Displays().Select(d => d.Name).Prepend("").ToList();
        Draft.Monitor = names[(names.IndexOf(Draft.Monitor) + 1) % names.Count];
        PropertyChanged?.Invoke(this, new(nameof(DisplayLabel)));
    }
    public void CycleTheme()
    {
        Draft.Light = !Draft.Light;
        PropertyChanged?.Invoke(this, new(nameof(ThemeLabel)));
    }
    public void CyclePlacement()
    {
        Draft.AtBottom = !Draft.AtBottom;
        PropertyChanged?.Invoke(this, new(nameof(PlacementLabel)));
    }
    public void Move(TileEditor item, int delta)
    {
        int i = Items.IndexOf(item);
        if (i >= 0 && i + delta >= 0 && i + delta < Items.Count) Items.Move(i, i + delta);
    }
    public Preferences Result()
    {
        Draft.Tiles = Items.Select(t => t.Choice.Copy()).ToList();
        Draft.Normalize();
        return Draft;
    }
}

public partial class EditorWindow : Window
{
    private EditorViewModel Model => (EditorViewModel)DataContext;
    private readonly Action<Preferences, bool?> _commit;
    private MusicService? _music;
    private Player? _choice;
    private bool _chosen;

    internal void BindPlayer(MusicService music)
    {
        _music = music;
        PlayerChoice.Visibility = Visibility.Visible;
        SetChoice(music.Auto ? null : music.Selected);
        _chosen = false;
    }

    private void SetChoice(Player? player)
    {
        _choice = player;
        _chosen = true;
        PlayerChoice.Content = "Плеер   ·   " + (player?.Name ?? "Авто · Яндекс Музыка") + "   ▾";
    }

    private void ChoosePlayer(object sender, RoutedEventArgs e)
    {
        if (_music == null) return;
        var menu = new ContextMenu { PlacementTarget = PlayerChoice };
        void Option(string caption, Player? player)
        {
            var item = new MenuItem { Header = caption, IsChecked = Equals(_choice?.Session, player?.Session) };
            item.Click += (_, _) => SetChoice(player);
            menu.Items.Add(item);
        }
        Option("Авто · Яндекс Музыка", null);
        foreach (var player in _music.Players)
            Option(player.Name + (player.Playing ? " · играет" : "") + "  " + player.Id, player);
        menu.IsOpen = true;
    }
    public EditorWindow(Preferences prefs, bool? startup, Action<Preferences, bool?> commit)
    {
        InitializeComponent();
        _commit = commit;
        DataContext = new EditorViewModel(prefs, startup);
        Width = Math.Min(Width, SystemParameters.WorkArea.Width - 24);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height - 24);
    }

    private static TileEditor Item(object sender) => (TileEditor)((Button)sender).DataContext;
    private void ChangeSize(object sender, RoutedEventArgs e) => Item(sender).Resize();
    private void MoveUp(object sender, RoutedEventArgs e) => Model.Move(Item(sender), -1);
    private void MoveDown(object sender, RoutedEventArgs e) => Model.Move(Item(sender), 1);
    private void ChangeEdge(object sender, RoutedEventArgs e) => Model.CyclePlacement();
    private void ChangeTheme(object sender, RoutedEventArgs e) => Model.CycleTheme();
    private void NextMonitor(object sender, RoutedEventArgs e) => Model.CycleMonitor();
    private void Reset(object sender, RoutedEventArgs e)
    {
        SetChoice(null);
        DataContext = new EditorViewModel(new(), Model.CanSetStartup ? Model.Startup : null);
    }
    private void Cancel(object sender, RoutedEventArgs e) => Close();

    private void Save(object sender, RoutedEventArgs e)
    {
        if (Model.Draft.IdleEnabled && !Preferences.ValidColor(Model.Draft.NotchColor))
        {
            MessageBox.Show(this, "Введите цвет брови в формате #RRGGBB, например #000000.",
                "HIBA Island", MessageBoxButton.OK, MessageBoxImage.Information);
            NotchColor.Focus();
            return;
        }
        try
        {
            _commit(Model.Result(), Model.CanSetStartup ? Model.Startup : null);
            if (_chosen) _music?.Select(_choice);
            Close();
        }
        catch (Exception ex)
        {
            Diagnostics.Report(ex);
            MessageBox.Show(this, "Не удалось сохранить настройки. Проверьте права на запись и параметр автозапуска.",
                "HIBA Island", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
