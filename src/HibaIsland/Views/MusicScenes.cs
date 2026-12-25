using System.Windows.Input;
using System.Windows.Media.Animation;
using Microsoft.Win32;
using static HibaIsland.Views.Palette;

namespace HibaIsland.Views;

internal sealed partial class Scenes
{
    private FrameworkElement MusicView(int width, bool tall, bool expanded)
    {
        var music = Modules.Music;
        var card = Box(null, width, expanded ? 212 : tall ? 156 : 74, "Tile", 16);
        card.BorderBrush = Brush("Edge");
        card.BorderThickness = new(1);
        var tint = new SolidColorBrush(Colors.Transparent);
        var surface = new Grid();
        card.Child = new Border { Background = tint, CornerRadius = new(16), Child = surface };
        var clock = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        double inner = expanded ? 310 : width - 26;
        var cover = Box(null, tall ? 60 : 42, tall ? 60 : 42, "Inset");
        var source = Label("", inner - cover.Width - 10, 11);
        var title = Label("", source.Width, 15, "Ink", true);
        var artist = Label("", source.Width, 12);
        var header = Row(10, cover, Col(1, source, title, artist));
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
        surface.Children.Add(Button(new Border(), "Музыкальный плеер", Open, null));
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
        var hint = Label("", 372, 12, "Mint");
        var verses = new StackPanel { Width = 382 };
        var karaoke = Scroll(388, 108, verses);
        int currentLine = -2;
        Lyric[] lastLines = [];
        string? lastPlain = null, lastTrack = null;
        bool wasLoading = false;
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
            var right = Col(8, hint, karaoke, Row(6, import,
                ActionButton("Текст в Яндекс Музыке", music.Launch, 174), back));
            surface.Children.Add(Center(Row(20, body, right)));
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
            var lines = music.Lines;
            int index = position ? Lyrics.Index(lines, seconds) : -1;
            hint.Text = music.Feedback != "" ? music.Feedback : music.LoadingLyrics ? "Поиск текста…" :
                music.PlainText.Length > 0 ? $"{music.LyricSource} · без синхронизации" :
                lines.Length == 0 ? (music.LyricSource == "" ? "Караоке · текст не найден" : music.LyricSource) :
                !position ? "Плеер не сообщает позицию" : $"Караоке · {music.LyricSource}";
            if (currentLine == index && ReferenceEquals(lastLines, lines) && lastPlain == music.PlainText &&
                lastTrack == track?.Id && wasLoading == music.LoadingLyrics) return;
            lastPlain = music.PlainText;
            lastTrack = track?.Id;
            wasLoading = music.LoadingLyrics;
            currentLine = index;
            lastLines = lines;
            verses.Children.Clear();
            if (music.LoadingLyrics) return;
            if (lines.Length == 0)
            {
                var text = Label(music.PlainText.Length > 0 ? music.PlainText : "Выберите LRC для текущего трека или откройте «Текст песни» в меню Яндекс Музыки.", 348, 14);
                text.TextWrapping = TextWrapping.Wrap;
                text.TextTrimming = TextTrimming.None;
                karaoke.ScrollToTop();
                verses.Children.Add(text);
                return;
            }
            foreach (var (line, i) in lines.Select((line, i) => (line, i)).Skip(Math.Max(index - 1, 0)).Take(4))
            {
                var text = Label(line.Text, 350, i == index ? 17 : 13, i == index ? "Mint" : "Muted", i == index);
                text.TextWrapping = TextWrapping.Wrap;
                text.Margin = new(0, 3, 0, 3);
                verses.Children.Add(text);
            }
            karaoke.ScrollToTop();
            verses.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(.65, 1, TimeSpan.FromMilliseconds(130)));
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
            clock.IsEnabled = track?.Playing == true && card.IsVisible;
        }
        clock.Tick += (_, _) => Tick();
        card.Loaded += (_, _) => { music.Changed += Refresh; Refresh(); };
        card.IsVisibleChanged += (_, _) => { if (card.IsVisible) Refresh(); else clock.Stop(); };
        card.Unloaded += (_, _) => { clock.Stop(); music.Changed -= Refresh; player.IsOpen = false; };
        return card;
    }
}
