using System.Windows.Input;
using Microsoft.Win32;
using static HibaIsland.Views.Palette;

namespace HibaIsland.Views;

internal sealed partial class Scenes
{
    private FrameworkElement MusicView(int width, bool tall, bool expanded)
    {
        var music = Modules.Music;
        var card = Box(null, width, expanded ? 516 : tall ? 156 : 74, "Tile", 16);
        card.BorderBrush = Brush("Edge");
        card.BorderThickness = new(1);
        var tint = new SolidColorBrush(Colors.Transparent);
        var backdrop = new LinearGradientBrush(Color.FromRgb(28, 43, 62), Color.FromRgb(15, 20, 32), 30);
        var surface = new Grid();
        card.Child = new Border { Background = expanded ? backdrop : tint, CornerRadius = new(expanded ? 25 : 16), Child = surface };
        var clock = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        double inner = expanded ? 264 : width - 26;
        var cover = Box(null, tall ? 60 : 42, tall ? 60 : 42, "Inset");
        var source = Label("", inner - cover.Width - 10, 11);
        var title = Label("", source.Width, 15, "Ink", true);
        var artist = Label("", source.Width, 12);
        FrameworkElement header;
        if (expanded)
        {
            cover.Width = cover.Height = 248;
            cover.CornerRadius = new(17);
            source.Width = title.Width = artist.Width = inner;
            title.FontSize = 21;
            artist.FontSize = 15;
            title.Foreground = Brushes.White;
            source.Foreground = artist.Foreground = Brushes.WhiteSmoke;
            source.Opacity = .68;
            artist.Opacity = .8;
            header = Col(8, Center(cover), Col(4, source, title, artist));
        }
        else header = Row(10, cover, Col(1, source, title, artist));
        var player = new ContextMenu();
        player.Opened += (_, _) => vm.SetPlayerPicker(true);
        player.Closed += (_, _) => vm.SetPlayerPicker(false);
        void OpenChooser()
        {
            player.Items.Clear();
            void Option(string caption, Player? item, bool selected)
            {
                var choice = new MenuItem { Header = caption, IsChecked = selected };
                choice.Click += (_, _) => music.Select(item);
                player.Items.Add(choice);
            }
            Option("Авто · Яндекс Музыка", null, music.Auto);
            foreach (var item in music.Players)
                Option(item.Name + (item.Playing ? " · играет" : "") + "  " + item.Id, item,
                    !music.Auto && item == music.Selected);
            var open = new MenuItem { Header = "Открыть Яндекс Музыку" };
            open.Click += (_, _) => music.Launch();
            player.Items.Add(open);
            player.PlacementTarget = card;
            player.IsOpen = true;
        }

        void Open()
        {
            if (expanded) { OpenChooser(); return; }
            if (music.Current == null && !music.Auto) { OpenChooser(); return; }
            if (music.Current == null) { music.Launch(); return; }
            vm.Events.Post(Notice.For(Modules["music"].Descriptor));
        }
        if (!expanded) surface.Children.Add(Button(new Border(), "Музыкальный плеер", Open, null));
        var top = Button(header, expanded ? "Выбрать плеер" : "Яндекс Музыка", Open, null);
        top.Width = inner;
        var select = Mini("Sliders", "Выбрать плеер", OpenChooser, 30);
        var progress = Box(null, inner, 5, "Bar", 3);
        var fill = Box(null, inner, 5, "Fill", 3);
        var transform = new ScaleTransform(0, 1);
        fill.RenderTransform = transform;
        progress.Child = fill;
        var seek = new Border { Width = inner, Height = 14, Child = progress, Background = Brushes.Transparent };
        seek.MouseLeftButtonDown += (_, e) =>
        {
            if (music.Current?.Seek != true) return;
            e.Handled = true;
            music.Command("Seek", e.GetPosition(seek).X / seek.ActualWidth);
        };
        var time = Text("", 11, "Muted");
        time.IsHitTestVisible = false;
        if (expanded)
        {
            time.Foreground = Brushes.WhiteSmoke;
            progress.Background = new SolidColorBrush(Color.FromArgb(56, 255, 255, 255));
            fill.Background = Brushes.White;
        }
        Button Command(string name, string label)
        {
            var b = Mini(name, label, () => music.Command(name), 30);
            b.IsEnabledChanged += (_, _) => b.Opacity = b.IsEnabled ? 1 : .35;
            return b;
        }
        var prev = Command("Previous", "Предыдущий трек");
        var play = Command("Play", "Воспроизвести");
        var pause = Command("Pause", "Пауза");
        var next = Command("Next", "Следующий трек");
        var controls = Row(6, prev, new Grid { Children = { play, pause } }, next, select);
        var transport = Ends(controls, time);
        transport.Width = inner;
        var body = tall ? Col(8, top, seek, transport) : Col(0, top);
        if (!tall)
        {
            top.Width = inner - 36;
            foreach (var label in new[] { source, title, artist }) label.Width -= 36;
            body = Col(0, Row(6, top, select));
        }
        var hint = Label("", 492, 13, "Mint", true);
        var karaoke = expanded ? new KaraokeView() : null;
        var message = Text("", 21, "Ink", true);
        var retry = ActionButton("Повторить", music.RetryLyrics, 110);
        var status = Center(Col(14, Center(message), Center(retry)));
        void Import()
        {
            if (music.Current is not { } track) return;
            var dialog = new OpenFileDialog { Filter = "Синхронный текст (*.lrc)|*.lrc", CheckFileExists = true };
            if (dialog.ShowDialog(Window.GetWindow(card)) == true) music.Import(dialog.FileName, track.Id);
        }
        var import = ActionButton("Импорт LRC", Import, 112);
        if (expanded)
        {
            var back = ActionButton("Назад", vm.State.Dismiss, 74);
            hint.Foreground = message.Foreground = Brushes.WhiteSmoke;
            hint.Opacity = .82;
            var lyrics = new Grid { Width = KaraokeView.ViewWidth, Height = KaraokeView.ViewHeight };
            lyrics.Children.Add(karaoke!);
            lyrics.Children.Add(status);
            var heading = Ends(hint, back);
            var right = Col(7, heading, lyrics, Row(8, import,
                ActionButton("Текст в Яндекс Музыке", music.Launch, 174)));
            var left = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(64, 0, 0, 0)),
                CornerRadius = new(22), Width = 308, Height = 484, Child = Center(body)
            };
            surface.Children.Add(Center(Row(36, left, right)));
        }
        else surface.Children.Add(Center(body));

        static string Format(double value) => TimeSpan.FromSeconds(value).ToString(
            value >= 3600 ? @"h\:mm\:ss" : @"m\:ss");

        void Tick()
        {
            var track = music.Current;
            bool position = track != null && (track.Stamp > DateTimeOffset.UnixEpoch || track.Position > TimeSpan.Zero);
            double seconds = position ? track!.Seconds(DateTimeOffset.UtcNow) : 0;
            double length = track?.Duration ?? 0;
            transform.ScaleX = length > 0 ? Math.Clamp(seconds / length, 0, 1) : 0;
            time.Text = track == null ? "" : (position ? Format(seconds) : "—") + " / " + (length > 0 ? Format(length) : "—");
            if (!expanded) return;
            karaoke!.Sync(position ? seconds : null, length);
        }

        void Refresh()
        {
            var track = music.Current;
            var name = music.Selected?.Name ?? "Яндекс Музыка";
            source.Text = name + (track is { Playing: false } ? " · пауза" : "");
            source.ToolTip = source.Text;
            title.Text = track?.Title ?? music.Message;
            title.ToolTip = title.Text;
            artist.Text = !expanded && music.Feedback.Length > 0 ? music.Feedback : track?.Artist ?? music.Feedback;
            artist.ToolTip = artist.Text;
            cover.Child = music.Cover == null ? Icon("Music", "Pink", 26) : null;
            cover.Background = music.Cover != null ? new ImageBrush(music.Cover) { Stretch = Stretch.UniformToFill } : Brush("Inset");
            tint.Color = music.Tint;
            if (expanded)
            {
                static Color Shade(Color c, double f) => Color.FromRgb((byte)(13 + c.R*f),
                    (byte)(17 + c.G*f), (byte)(25 + c.B*f));
                var palette = music.Swatches;
                var fallback = Color.FromRgb(66, 104, 151);
                backdrop.GradientStops[0].Color = Shade(palette.FirstOrDefault(fallback), .32);
                backdrop.GradientStops[1].Color = Shade(palette.Skip(1).FirstOrDefault(fallback), .11);
                karaoke!.Document(music.Lines, music.PlainText);
                bool hasText = karaoke.Count > 0 || karaoke.Plain;
                status.Visibility = hasText ? Visibility.Collapsed : Visibility.Visible;
                retry.Visibility = music.LyricError ? Visibility.Visible : Visibility.Collapsed;
                message.Text = track == null ? "Нет активного трека" : music.LoadingLyrics ? "Загрузка текста…" :
                    music.LyricError ? "Не удалось загрузить текст" : "Текст не найден";
                hint.Text = music.Feedback != "" ? music.Feedback : !hasText ? "Текст песни" :
                    karaoke.Plain ? $"Текст без синхронизации   ·   {music.LyricSource}" :
                    $"Караоке   ·   {music.LyricSource}" + (music.Lines.Any(l => l.Words == null &&
                        !string.IsNullOrWhiteSpace(l.Text)) ? "   ·   примерный ритм" : "   ·   по словам");
            }
            import.IsEnabled = track != null;
            prev.IsEnabled = track?.Previous == true;
            next.IsEnabled = track?.Next == true;
            play.Visibility = track?.Playing == true ? Visibility.Collapsed : Visibility.Visible;
            pause.Visibility = track?.Playing == true ? Visibility.Visible : Visibility.Collapsed;
            play.IsEnabled = track?.Play == true;
            pause.IsEnabled = track?.Pause == true;
            seek.Cursor = track?.Seek == true ? Cursors.Hand : Cursors.Arrow;
            seek.ToolTip = track?.Seek == true ? "Перемотать" : "Перемотка недоступна";
            Tick();
            var interval = TimeSpan.FromMilliseconds(expanded && music.Lines.Length > 0 ? 50 : 250);
            if (clock.Interval != interval) clock.Interval = interval;
            clock.IsEnabled = track?.Playing == true && card.IsLoaded && card.IsVisible;
        }
        clock.Tick += (_, _) => Tick();
        card.Loaded += (_, _) => { music.Changed += Refresh; Refresh(); };
        card.IsVisibleChanged += (_, _) => { if (card.IsVisible) Refresh(); else clock.Stop(); };
        card.Unloaded += (_, _) => { clock.Stop(); music.Changed -= Refresh; player.IsOpen = false; };
        return card;
    }
}
