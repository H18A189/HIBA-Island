namespace HibaIsland.Views;

internal sealed partial class Scenes
{
    private static TextBlock Short(string value, double width, double size, string color = "Ink", bool bold = false)
    {
        var label = Text(value, size, color, bold);
        label.Width = width;
        label.TextTrimming = TextTrimming.CharacterEllipsis;
        label.ToolTip = value;
        return label;
    }

    private void Observe(FrameworkElement element, Action update)
    {
        update();
        if (vm.Work is not { } work) return;
        element.Loaded += (_, _) => { work.Changed += update; update(); };
        element.Unloaded += (_, _) => work.Changed -= update;
    }

    private FrameworkElement ChatTile(Tile tile, int width, bool tall)
    {
        var state = Short("", width - 81, 12, "Muted");
        var ring = new WorkRing(32);
        var icon = new Grid { Children = { Icon("Stars", "Ink", 24), ring } };
        var head = Row(12, icon, Col(2, Text("ChatGPT", 16, "Ink", true), state));
        var button = Button(head, "ChatGPT и Codex", () => vm.Events.Post(Notice.For(tile)), tall ? null : "Tile");
        button.Height = tall ? 78 : 74;
        button.Padding = new(15,0,0,0);
        button.Width = width;
        Observe(button, () =>
        {
            var task = vm.Work?.Items.FirstOrDefault();
            ring.Visibility = task == null ? Visibility.Collapsed : Visibility.Visible;
            icon.Children[0].Visibility = task == null ? Visibility.Visible : Visibility.Collapsed;
            if (task != null) ring.Update(task, vm.Work!.Options);
            state.Text = task?.Status ?? "Быстрый доступ";
            state.ToolTip = state.Text;
        });
        if (!tall) return button;
        return Box(Col(6, button, Center(Row(8, Launch("Новый чат", ChatTarget.New, 100),
            Launch("Codex", ChatTarget.Codex, 100)))), width, 156, "Tile", 16);
    }

    private static Button Launch(string caption, ChatTarget target, double width, string? symbol = null)
    {
        var title = Text(caption, 13, "Ink", true);
        FrameworkElement content = title;
        if (symbol != null)
        {
            var glyph = Text(symbol, 21);
            glyph.FontFamily = new("Segoe MDL2 Assets");
            content = Col(5, Center(glyph), Center(title));
        }
        var result = Button(Center(content), caption, async () =>
        {
            string status = await ChatLauncher.Open(target);
            title.ToolTip = status;
            if (status.StartsWith("Не удалось") || status.StartsWith("Перейдите"))
            {
                title.Text = status;
                await System.Threading.Tasks.Task.Delay(2400);
                title.Text = caption;
            }
        }, "Inset");
        result.Width = width;
        result.Height = symbol == null ? 38 : 72;
        return result;
    }

    private Scene ChatPanel()
    {
        var monitor = vm.Work;
        var back = Button(Center(Text("‹   Назад", 13, "Ink", true)), "Назад", () =>
        {
            vm.State.Dismiss();
            if (vm.State.Mode is Mode.Compact or Mode.Idle) vm.State.Toggle();
        }, "Chip");
        back.Width = 86;
        back.Height = 36;
        var header = Ends(Row(10, Icon("Stars","Ink",26), Col(0, Text("ChatGPT",16,"Ink",true),
            Text("Быстрый доступ",12,"Muted"))), Row(10, Launch("Открыть ChatGPT  ↗", ChatTarget.ChatGPT,164), back));
        var actions = Row(10, Launch("Новый чат", ChatTarget.New,351,"\uE70F"),
            Launch("Открыть Codex", ChatTarget.Codex,351,"\uE756"));
        var ring = new WorkRing(64);
        var elapsed = Text("",14,"Muted",true);
        var status = Text("",14,"Mint",true);
        var project = Short("",418,15,"Ink",true);
        var title = Short("",515,13,"Muted");
        var stage = Short("",515,13);
        var detail = Col(4, Ends(project, elapsed),status,title,stage);
        var summary = Row(20,ring,detail);
        detail.Width = 515;
        var steps = new StackPanel();
        var scroll = Scroll(640,105,steps);
        var card = Box(Center(Col(10,summary,scroll)),712,132,"Inset",18);
        var tabs = new StackPanel { Orientation = Orientation.Horizontal };
        var chooser = new ScrollViewer { Width = 712, Height = 40, Content = tabs,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var column = Col(12,header,actions,card,chooser);
        var root = Box(Center(column),752,420,"Editor",26);
        if (monitor?.Options.Light == false)
        {
            root.Background = new SolidColorBrush(Palette.ColorOf("#111317"));
            card.Background = new SolidColorBrush(Palette.ColorOf("#202328"));
            foreach (Button action in actions.Children)
                action.Background = new SolidColorBrush(Palette.ColorOf("#25282E"));
        }
        string? selected = null;
        BackgroundWork? task = null;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        void Time()
        {
            if (task == null) { elapsed.Text = ""; return; }
            var end = task.Phase is WorkPhase.Done or WorkPhase.Failed ? task.Updated : DateTimeOffset.UtcNow;
            var span = end - task.Started;
            elapsed.Text = span < TimeSpan.Zero ? "" : $"{(int)span.TotalHours:00}:{span.Minutes:00}:{span.Seconds:00}";
        }
        timer.Tick += (_,_) => Time();
        void Refresh()
        {
            var all = monitor?.Items ?? [];
            var old = task;
            task = all.FirstOrDefault(w => w.Id == selected) ?? all.FirstOrDefault();
            ring.Update(task, monitor?.Options ?? new());
            Time();
            timer.IsEnabled = root.IsVisible && task?.Phase is WorkPhase.Running or WorkPhase.Waiting;
            project.Text = string.IsNullOrEmpty(task?.Project) ? "Codex" : "Codex   ·   " + task.Project;
            project.ToolTip = project.Text;
            status.Text = task?.Status ?? monitor?.Empty ?? "Мониторинг недоступен";
            status.Foreground = Palette.Brush(task?.Phase switch
            {
                null => "Muted", WorkPhase.Failed => "Pink", WorkPhase.Waiting => "Amber", _ => "Mint"
            });
            title.Text = string.IsNullOrEmpty(task?.Title) ? "" : "Беседа · " + task.Title;
            title.ToolTip = title.Text;
            title.Visibility = title.Text == "" ? Visibility.Collapsed : Visibility.Visible;
            stage.Text = task is { Phase: WorkPhase.Running, Stage.Length: > 0 }
                ? (task.Steps == null ? "Действие · " : "Этап · ") + task.Stage : "";
            stage.ToolTip = stage.Text;
            stage.Visibility = stage.Text == "" ? Visibility.Collapsed : Visibility.Visible;
            bool plan = task?.Steps is { Length: > 0 };
            scroll.Visibility = plan ? Visibility.Visible : Visibility.Collapsed;
            card.Height = plan ? 242 : 132;
            if (task?.Steps != old?.Steps && task?.Steps is { Length: > 0 } list)
            {
                steps.Children.Clear();
                steps.Children.Add(Text($"Прогресс плана  {list.Count(s => s.Done)} / {list.Length}   ·   без оценки времени",13,"Mint",true));
                foreach (var s in list)
                {
                    var row = Text((s.Done ? "✓  " : s.Current ? "›  " : "·  ") + s.Name,13,s.Current ? "Ink" : "Muted");
                    row.TextWrapping = TextWrapping.Wrap;
                    steps.Children.Add(row);
                }
                scroll.ScrollToTop();
            }
            chooser.Visibility = all.Length > 1 ? Visibility.Visible : Visibility.Collapsed;
            tabs.Children.Clear();
            if (all.Length > 1)
                foreach (var w in all)
                {
                    var name = Short(w.Project + " · " + (w.Title == "" ? w.Status : w.Title), 195,12);
                    var tab = Button(name,name.Text,() => { selected = w.Id; Refresh(); }, w == task ? "Tile" : null);
                    tab.Padding = new(12,3,12,3);
                    tabs.Children.Add(tab);
                }
        }
        root.IsVisibleChanged += (_,_) => { if (root.IsVisible) Refresh(); else timer.Stop(); };
        Observe(root,Refresh);
        var height = 328d;
        if (monitor?.Items.Any(t => t.Steps is { Length: > 0 }) == true) height += 110;
        if (monitor?.Items.Length > 1) height += 52;
        root.Height = height;
        return new(new Viewbox { Child = root },752 * MusicScale,height * MusicScale,26 * MusicScale);
    }

    internal const string BadgeLabel = "Открыть задачу Codex";
    private Button Badge(bool label, bool music)
    {
        var ring = new WorkRing(28);
        var stage = Short("",61,11,"Muted");
        stage.Foreground = Brushes.LightGray;
        var name = Text("Codex",12,"Ink",true);
        name.Foreground = Brushes.White;
        var content = Row(6,ring);
        if (label)
        {
            var copy = Col(0,name,stage);
            copy.Margin = new(7,0,0,0);
            content.Children.Add(copy);
        }
        if (music) content.Children.Add(new Border { Background = Brushes.DimGray, Width = 1, Height = 23, Margin = new(8,0,0,0) });
        var button = Button(content,BadgeLabel,() => vm.Events.Post(Notice.For(Catalog.All.Single(t => t.Id == "chat"))),null);
        button.HorizontalAlignment = HorizontalAlignment.Left;
        button.Margin = new(12,0,0,0);
        button.Height = 40;
        Observe(button,() =>
        {
            if (vm.CompactWork is not { } item) return;
            ring.Update(item,vm.Work!.Options);
            stage.Text = item.Caption;
            stage.ToolTip = button.ToolTip = string.Join("\n", new[] { item.Project,item.Title,item.Caption }.Where(s => s != ""));
        });
        return button;
    }
}
