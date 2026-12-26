using System.Windows.Automation;

namespace HibaIsland.Platform;

internal static class YandexShuffle
{
    // Called on a worker only, scoped to the installed client's player region.
    internal static (bool Available, bool? Active) Access(bool invoke)
    {
        try
        {
            if (!YandexPlayer.Running(out var hwnd) || hwnd == 0) return default;
            var root = AutomationElement.FromHandle(hwnd);
            static PropertyCondition Name(string name) => new(AutomationElement.NameProperty, name);
            var document = root.FindFirst(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document));
            // Electron exposes the playback region at the end of the document,
            // behind layout wrappers. Avoid enumerating the playlist itself.
            var player = document;
            for (int i = 0; i < 7 && player != null; i++)
            {
                if (player.Current.Name is "Плеер" or "Player") break;
                player = TreeWalker.RawViewWalker.GetLastChild(player);
            }
            if (player == null || player.Current.Name is not ("Плеер" or "Player")) return default;
            var button = player.FindFirst(TreeScope.Descendants, new AndCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
                new OrCondition(Name("В случайном порядке"), Name("Перемешать"), Name("Shuffle"),
                    Name("Включить случайный порядок"), Name("Выключить случайный порядок"))));
            if (button == null || !button.Current.IsEnabled) return default;
            if (button.TryGetCurrentPattern(TogglePattern.Pattern, out var toggle))
            {
                var control = (TogglePattern)toggle;
                if (invoke) control.Toggle();
                return (true, control.Current.ToggleState == ToggleState.On);
            }
            if (!button.TryGetCurrentPattern(InvokePattern.Pattern, out var action)) return default;
            if (invoke) ((InvokePattern)action).Invoke();
            return (true, null);
        }
        catch (Exception) { return default; }
    }
}
