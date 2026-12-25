using System.Windows.Input;
using static HibaIsland.Views.Palette;

namespace HibaIsland.Views;

internal sealed partial class Scenes
{
    private SystemModules Modules => vm.Systems!;
    private Action? _refresh;
    private string? _selected;
    private TextBlock _status = null!;

    public void DetachPanel()
    {
        if (_selected != null) Modules.Updated -= OnUpdate;
        _refresh = null;
        _selected = null;
    }

    private void OnUpdate(string id)
    {
        if (_selected == id) _refresh?.Invoke();
    }

    private static TextBlock Label(string value, double width, double size = 13, string brush = "Muted", bool bold = false)
    {
        var label = Text(value, size, brush, bold);
        label.Width = width;
        label.TextTrimming = TextTrimming.CharacterEllipsis;
        return label;
    }

    private static TextBox Input(double width, string tip, string value = "", double height = 32)
    {
        var box = new TextBox
        {
            Width = width, Height = height, Text = value, ToolTip = tip, Background = Brush("Editor"),
            BorderBrush = Brush("Edge"), Padding = new(8, 3, 8, 3), Foreground = Brush("Ink"),
            CaretBrush = Brush("Mint"), FontSize = 13, VerticalContentAlignment = VerticalAlignment.Center,
            MaxLength = 253, IsUndoEnabled = true, ContextMenu = null
        };
        System.Windows.Automation.AutomationProperties.SetName(box, tip);
        return box;
    }

    private Button ActionButton(string caption, Action handler, double width = 90, string ink = "Ink",
        string bg = "Chip", double height = 30)
    {
        var btn = Button(Center(Text(caption, 12, ink, true)), caption, () =>
        {
            try { handler(); }
            catch (Exception ex) { Diagnostics.Report(ex); _status.Text = "Не удалось выполнить действие"; }
        }, bg);
        btn.Width = width;
        btn.Height = height;
        return btn;
    }

    private static ScrollViewer Scroll(double width, double height, FrameworkElement child) => new()
    {
        Content = child, Width = width, Height = height,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        PanningMode = PanningMode.VerticalOnly, Focusable = false
    };

    private Scene SystemPanel(string id)
    {
        var tile = Modules[id].Descriptor;
        _selected = id;
        _status = Label("", 400, 12, "Mint");
        var body = id switch
        {
            "system" => ComputerPanel(),
            "sound" => SoundPanel(),
            "internet" => InternetPanel(),
            "power" => PowerPanel(),
            "notes" => Library(false),
            "clipboard" => Library(true),
            _ => throw new ArgumentOutOfRangeException(nameof(id))
        };
        Modules.Updated += OnUpdate;
        var back = ActionButton("Назад", vm.State.Dismiss, 78);
        var heading = Ends(Row(10, Icon(tile.Icon, tile.Accent), Text(tile.Title, 17, "Ink", true), _status), back);
        var page = Col(10, heading, body);
        page.Width = 750;
        return new(Center(page), 788, id switch
        {
            "power" => 190, "system" => 208, "internet" => 210, _ => 240
        }, 30);
    }

    private FrameworkElement ComputerPanel()
    {
        var content = new Grid { Height = 136 };
        _refresh = () =>
        {
            content.Children.Clear();
            if (Modules.Computer is not { } pc) { content.Children.Add(Center(Text("Ожидание показаний…"))); return; }
            static string P(int? value) => value == null ? "—" : $"{value}%";
            static Border Meter(string title, int? value, string subtitle) =>
                Box(Center(Col(7, Text(title, 13, "Muted", true), Text(P(value), 24, "Ink", true),
                    Bar((value ?? 0) / 100d, 126), Label(subtitle, 126, 12, "Muted"))), 150, 128, "Tile", 16);
            var drives = Col(9, Text("Накопители", 14, "Ink", true));
            foreach (string disk in pc.Disks) drives.Children.Add(new Border { Margin = new(0,7,0,0), Child = Text(disk, 12, "Muted") });
            if (pc.Disks.Length == 0) drives.Children.Add(Text("Нет данных", 12, "Muted"));
            content.Children.Add(Row(8,
                Meter("CPU", pc.Cpu, "Нет данных о °C"),
                Meter("GPU", pc.Gpu, pc.GpuTemperature is int temp ? $"Кристалл   {temp} °C" : "Нет данных о °C"),
                Meter("RAM", pc.Ram, pc.Ram == null ? "Недоступно" : $"{pc.UsedGb:N1} / {pc.TotalGb:N1} ГиБ"),
                Box(Center(Scroll(248, 108, drives)), 276, 128, "Tile", 16)));
        };
        _status.Text = "Загрузка и свободное место";
        _refresh();
        return content;
    }

    private FrameworkElement SoundPanel()
    {
        var devices = new StackPanel { Width = 351 };
        var apps = new StackPanel { Width = 345 };
        var list = Scroll(365, 136, apps);

        FrameworkElement Line(Endpoint endpoint, bool mic, MixerLine? session = null)
        {
            int value = session?.Level ?? endpoint.Level;
            bool muted = session?.Muted ?? endpoint.Muted;
            string name = session?.Name ?? endpoint.Name;
            var caption = Label((session != null ? "" : mic ? "Вход · " : "Выход · ") + name, 310, 12);
            caption.ToolTip = name;
            var level = Label($"{value}%", 42, 13, "Ink", true);
            var slider = new Slider
            {
                Minimum = 0, Maximum = 100, Value = value, TickFrequency = 1, Width = 188,
                Style = (Style)Application.Current.FindResource("LevelSlider"), Focusable = false
            };
            System.Windows.Automation.AutomationProperties.SetName(slider, name);
            slider.ValueChanged += (_, e) => level.Text = $"{e.NewValue:F0}%";
            slider.PreviewMouseLeftButtonUp += (_, _) =>
            {
                if ((int)slider.Value == value) return;
                int next = (int)slider.Value;
                slider.Dispatcher.InvokeAsync(() =>
                {
                    if (_selected != "sound") return;
                    try { Modules.Adjust(endpoint, mic, session?.Id, next, null); }
                    catch (Exception ex) { Diagnostics.Report(ex); _status.Text = "Устройство или сеанс изменились"; Modules.ReadAudio(); }
                });
            };
            var mute = ActionButton(muted ? "Включить" : "Отключить", () =>
                Modules.Adjust(endpoint, mic, session?.Id, null, !muted), 92, muted ? "Amber" : "Ink", height: 27);
            return new Border { Padding = new(4,4,0,8), Child = Col(3, caption, Row(7, slider, level, mute)) };
        }

        _refresh = () =>
        {
            if (devices.IsMouseCaptureWithin || list.IsMouseCaptureWithin) return;
            double offset = list.VerticalOffset;
            devices.Children.Clear();
            apps.Children.Clear();
            var sample = Modules.Sound;
            devices.Children.Add(sample?.Output is { } output ? Line(output, false) : Text("Выход недоступен"));
            devices.Children.Add(sample?.Input is { } input ? Line(input, true) : Text("Микрофон недоступен"));
            if (sample?.Output != null)
                foreach (var app in sample.Apps) apps.Children.Add(Line(sample.Output, false, app));
            if (apps.Children.Count == 0) apps.Children.Add(Text("Нет доступных аудиосеансов", 13, "Muted"));
            list.ScrollToVerticalOffset(offset);
        };
        _status.Text = "Устройства Windows и микшер приложений";
        _refresh();
        return Row(16, Box(Center(devices), 369, 166, "Tile", 16), Col(4, Text("Приложения", 13, "Mint", true), list));
    }

    private FrameworkElement InternetPanel()
    {
        var adapter = Label("", 290, 15, "Ink", true);
        var ip = Label("", 335);
        var speed = Label("", 350, 16, "Mint", true);
        var input = Input(232, "Имя узла или IP для разового ICMP-запроса");
        var result = Label("Введите свой узел для проверки", 350);
        var external = Label("Запрос не выполнялся", 180, 12);
        var next = ActionButton("⇄", () =>
        {
            var choices = Modules.Network?.Links.Select(x => x.Id).ToList() ?? [];
            choices.Insert(0, "");
            string id = choices[(choices.IndexOf(Modules.AdapterId ?? "") + 1) % choices.Count];
            Modules.SelectLink(id == "" ? null : id);
            adapter.Text = "Обновление…";
            ip.Text = speed.Text = external.Text = result.Text = "";
        }, 42);
        next.ToolTip = "Следующий адаптер или автовыбор";
        var ping = ActionButton("Пинг", async () =>
        {
            result.Text = "Проверка…";
            result.Text = await Modules.Request(input.Text);
        }, 92);
        var outside = ActionButton("Внешний IP · ipify.org", async () =>
        {
            external.Text = "Запрос…";
            external.Text = await Modules.Request(null);
        }, 158);
        outside.ToolTip = "Отправить HTTPS-запрос на api.ipify.org и показать внешний IP";
        _refresh = () =>
        {
            var n = Modules.Network;
            _status.Text = n?.Online switch { true => "Windows · есть доступ в интернет",
                false => "Windows · нет доступа в интернет", _ => "Windows · доступ не определён" };
            adapter.Text = (Modules.AdapterId == null ? "Авто · " : "") + (n?.Selected?.Name ?? "Нет адаптера");
            adapter.ToolTip = adapter.Text;
            ip.Text = $"IPv4   {n?.Selected?.LocalIp ?? "—"}     ·     {(n?.Selected?.Up == true ? "Подключён" : "Отключён")}";
            speed.Text = $"↓ {SystemModules.Rate(n?.Down)}      ↑ {SystemModules.Rate(n?.Up)}";
        };
        _refresh();
        return Row(16, Box(Center(Col(11, Row(8, adapter, next), ip, speed)), 376, 132, "Tile", 16),
            Col(9, Text("Пинг узла через сеть Windows", 12, "Muted"), Row(8, input, ping), result, Row(8, outside, external)));
    }

    private FrameworkElement PowerPanel()
    {
        var timer = Modules.Power;
        var body = new Grid { Height = 115 };
        var minutes = Input(74, "Минуты до действия, от 0 до 1440", "0");
        void Show(FrameworkElement child)
        {
            body.Children.Clear();
            body.Children.Add(Center(child));
        }
        void Confirm(PowerAction action)
        {
            if (!int.TryParse(minutes.Text, out int delay) || delay is < 0 or > 1440)
            {
                _status.Text = "Укажите от 0 до 1440 минут";
                return;
            }
            var request = timer.Prepare(action, delay);
            _status.Text = "Требуется подтверждение";
            var confirm = ActionButton("Подтвердить", async () => await timer.Confirm(request), 140, "Amber");
            confirm.IsEnabled = false;
            confirm.Dispatcher.InvokeAsync(async () =>
            {
                await System.Threading.Tasks.Task.Delay(450);
                confirm.IsEnabled = true;
            });
            var cancel = ActionButton("Отмена", timer.Cancel, 115);
            Show(Col(7, Center(Text(request.Title + (delay == 0 ? " сейчас?" : $" через {delay} мин?"), 18, "Ink", true)),
                Center(Text("Сохраните работу перед подтверждением.", 13, "Muted")), Center(Row(10, cancel, confirm))));
        }
        var sleep = ActionButton("Сон", () => Confirm(PowerAction.Sleep), 117);
        sleep.IsEnabled = timer.CanSleep;
        if (!sleep.IsEnabled) sleep.Opacity = .4;
        var options = Col(14,
            Center(Row(10, Text("Таймер, мин", 14, "Muted"), minutes, Text("0 — сразу после подтверждения", 13, "Muted"))),
            Center(Row(10, sleep, ActionButton("Перезагрузка", () => Confirm(PowerAction.Restart), 146),
                ActionButton("Выключение", () => Confirm(PowerAction.Shutdown), 146, "Amber"))));
        var countdown = Text("", 21, "Ink", true);
        var active = Col(10, Center(countdown), Center(ActionButton("Отменить таймер", timer.Cancel, 170, "Amber")));
        _refresh = () =>
        {
            _status.Text = timer.Status ?? "Таймер действует только при запущенной панели";
            if (timer.Pending != null) return;
            if (timer.Busy) { Show(Text("Выполняется…")); return; }
            if (timer.Scheduled != null)
            {
                countdown.Text = Modules["power"].Caption;
                if (active.Parent == null) Show(active);
            }
            else Show(options);
        };
        _refresh();
        return body;
    }
}
