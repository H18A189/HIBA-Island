namespace HibaIsland.Views;

internal sealed partial class Scenes
{
    private FrameworkElement Library(bool clips)
    {
        var history = Modules.History;
        var store = clips ? history.Store : Modules.Notes;
        if (!(clips ? history.Loaded : Modules.NotesReady))
            return Center(Text("Локальные данные недоступны. Исходный файл сохранён.", 14, "Amber"));

        var panel = new Grid { Height = 174 };
        var list = new StackPanel();
        var viewer = Scroll(300, 127, list);
        var search = Input(300, "Поиск по тексту");
        var editor = Input(428, clips ? "Текст записи" : "Введите текст заметки", height: 128);
        editor.AcceptsReturn = true;
        editor.TextWrapping = TextWrapping.Wrap;
        editor.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        editor.VerticalContentAlignment = VerticalAlignment.Top;
        editor.Padding = new(10, 7, 10, 7);
        editor.MaxLength = 100000;
        editor.IsReadOnly = clips;
        editor.IsUndoEnabled = false;
        Guid? selected = null;
        bool dirty = false;
        bool preferences = false;
        var tools = new Grid { Height = 32 };
        var heading = new Grid { Width = 300 };
        var searchField = new Grid { HorizontalAlignment = HorizontalAlignment.Left };
        searchField.Children.Add(search);
        var hint = Text("Поиск по тексту", 12, "Muted");
        hint.Margin = new(10,0,0,0);
        hint.IsHitTestVisible = false;
        search.TextChanged += (_, _) => hint.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        searchField.Children.Add(hint);
        var left = Col(9, heading, viewer);
        var main = Row(20, left, Col(9, editor, tools));

        void Choose(Entry? entry)
        {
            selected = entry?.Id;
            editor.Text = entry?.Text ?? "";
            editor.ScrollToHome();
            dirty = false;
            if (!clips)
            {
                Modules.NoteDraft = null;
                _status.Text = "На этом компьютере";
            }
            ShowTools();
        }

        void Confirm(string text, Action accept, Action? cancel = null)
        {
            tools.Children.Clear();
            tools.Children.Add(Row(7, Label(text, 217, 12, "Amber"),
                ActionButton("Отмена", cancel ?? ShowTools, 88),
                ActionButton("Подтвердить", accept, 109, "Amber")));
        }

        void Select(Entry? item)
        {
            if (dirty) Confirm("Отбросить изменения?", () => Choose(item));
            else Choose(item);
        }

        void ShowTools()
        {
            tools.Children.Clear();
            var entry = store.Items.FirstOrDefault(e => e.Id == selected);
            var pin = ActionButton(entry?.Pinned == true ? "Открепить" : "Закрепить", () =>
            {
                if (entry == null) return;
                store.Pin(entry.Id);
                ShowTools();
            }, 101);
            var remove = ActionButton("Удалить", () =>
            {
                if (entry != null) Confirm("Удалить эту запись?", () => { store.Remove(entry.Id); Choose(null); });
            }, 82, "Amber");
            if (entry == null)
            {
                pin.IsEnabled = remove.IsEnabled = false;
                pin.Opacity = remove.Opacity = .45;
            }
            if (clips)
            {
                var copy = ActionButton("Копировать", () =>
                {
                    if (entry == null) return;
                    Clipboard.SetText(entry.Text);
                    _status.Text = "Скопировано в буфер Windows";
                }, 103, "Mint");
                if (entry == null) { copy.IsEnabled = false; copy.Opacity = .45; }
                tools.Children.Add(Row(7, copy, pin, remove, ActionButton("Очистить всё", () =>
                    Confirm("Удалить всё, включая ◆?", () => { store.Clear(); Choose(null); }), 113, "Amber")));
            }
            else
            {
                var save = ActionButton("Сохранить", () =>
                {
                    if (string.IsNullOrWhiteSpace(editor.Text)) { _status.Text = "Введите текст заметки"; return; }
                    var id = store.Save(editor.Text, selected);
                    Choose(store.Items.First(e => e.Id == id));
                    _status.Text = "Сохранено на этом компьютере";
                }, 103, "Mint");
                tools.Children.Add(Row(7, save, ActionButton("+ Новая", () => Select(null), 88), pin, remove));
            }
        }

        void ListItems()
        {
            if (preferences) return;
            _status.Text = clips ? history.Error ?? Modules["clipboard"].Caption :
                dirty ? "Есть несохранённые изменения" : "На этом компьютере";
            list.Children.Clear();
            foreach (var item in store.Search(search.Text))
            {
                var line = Label(item.Summary, 245, 13, item.Pinned ? "Mint" : "Ink", item.Pinned);
                var b = Button(Center(line), "Открыть запись", () => Select(item));
                b.Height = 35;
                b.Margin = new(0, 0, 4, 5);
                list.Children.Add(b);
            }
            if (list.Children.Count == 0)
                list.Children.Add(Text(search.Text != "" ? "Ничего не найдено" :
                    clips ? "Нет записей" : "Новая заметка справа →", 13, "Muted"));
        }

        void Browse()
        {
            preferences = false;
            panel.Children.Clear();
            heading.Children.Clear();
            heading.Children.Add(searchField);
            if (clips)
            {
                search.Width = 174;
                search.HorizontalAlignment = HorizontalAlignment.Left;
                var settings = ActionButton("История", Configure, 116);
                settings.HorizontalAlignment = HorizontalAlignment.Right;
                heading.Children.Add(settings);
            }
            panel.Children.Add(main);
            ListItems();
            if (!clips && Modules.NoteDraft is { } draft)
            {
                selected = draft.Id;
                editor.Text = draft.Text;
                dirty = true;
                _status.Text = "Черновик · сохраните изменения";
                ShowTools();
            }
            else Choose(store.Items.FirstOrDefault());
        }

        void Configure()
        {
            preferences = true;
            panel.Children.Clear();
            _status.Text = "История только текстовых записей";
            var draft = history.Options;
            var excluded = Input(368, "Названия процессов через точку с запятой", draft.Exclusions);
            var mode = new Grid();
            var actions = new Grid();
            void Apply()
            {
                if (store.Items.Count(e => e.Pinned) > draft.Limit)
                {
                    _status.Text = "Сначала открепите лишние записи";
                    return;
                }
                history.Configure(draft with { Exclusions = excluded.Text });
                Modules.UpdateHistory();
                Browse();
            }
            void Render()
            {
                mode.Children.Clear();
                actions.Children.Clear();
                var enable = ActionButton(draft.Enabled ? "Запись включена" : "Запись выключена",
                    () => { draft = draft with { Enabled = !draft.Enabled }; Render(); }, 164, draft.Enabled ? "Mint" : "Ink");
                var pause = ActionButton(draft.Private ? "Приватный режим ✓" : "Приватный режим",
                    () => { draft = draft with { Private = !draft.Private }; Render(); }, 170, draft.Private ? "Mint" : "Ink");
                var storage = ActionButton(draft.Save ? "На диске · DPAPI" : "Только в памяти",
                    () => { draft = draft with { Save = !draft.Save }; Render(); }, 166, draft.Save ? "Amber" : "Ink");
                var limit = ActionButton($"Лимит   {draft.Limit}", () =>
                {
                    draft = draft with { Limit = draft.Limit switch { 10 => 25, 25 => 50, _ => 10 } };
                    Render();
                }, 112);
                mode.Children.Add(Col(9, Row(8, enable, pause), Row(8, storage, limit)));
                var apply = ActionButton("Применить", () =>
                {
                    if (draft.Limit < store.Items.Count || !draft.Save && history.Options.Save)
                    {
                        actions.Children.Clear();
                        actions.Children.Add(Row(7, Text("Удалить лишние данные?", 12, "Amber"),
                            ActionButton("Нет", Render, 60), ActionButton("Да", Apply, 60)));
                    }
                    else Apply();
                }, 115, "Mint");
                actions.Children.Add(Row(8, ActionButton("К списку", Browse, 105), apply));
            }

            Render();
            panel.Children.Add(Row(20,
                Col(9, mode, Text("Приватный режим приостанавливает запись.", 12, "Muted"),
                    Text("Отключение не очищает старые записи.", 12, "Muted")),
                Col(8, Text("Исключить приложения по имени процесса", 13, "Ink", true),
                    excluded, Text("Например, KeePassXC; Bitwarden; notepad", 12, "Muted"), actions)));
        }

        search.TextChanged += (_, _) => ListItems();
        editor.TextChanged += (_, _) =>
        {
            if (clips) return;
            dirty = true;
            Modules.NoteDraft = (selected, editor.Text);
            _status.Text = "Сохраните изменения перед выходом";
        };
        _refresh = ListItems;
        if (clips && (!history.Options.Enabled || history.Options.Private)) Configure();
        else Browse();
        return panel;
    }
}
