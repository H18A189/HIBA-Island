using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using HibaIsland.Core;
using HibaIsland.Platform;
using HibaIsland.Views;

internal static partial class Program
{
    private static async Task CheckNotch()
    {
        var dir = Path.Combine(Output, "notch");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "settings.json"), """{"Offset":0,"Opacity":95,"HideInFullscreen":false}""");
        var store = new PreferencesStore(dir, Errors.Add);
        var prefs = store.Load();
        Check(prefs.IdleEnabled && prefs.Offset == 0 && prefs.Opacity == 95 && prefs.Tiles.Count == 12, "V0.2 settings migration");
        var bad = new Preferences { NotchHeight = -1, NotchWidth = 5000, NotchColor = "ABC",
            HoverDelayMs = 0, GlowBrightness = 101, GlowSpeed = 0, AnimationMs = -1, IdleDelayMs = 0 };
        bad.Normalize();
        Check(bad.NotchHeight == 8 && bad.NotchWidth == 240 && bad.NotchColor == "#000000" &&
            bad.HoverDelayMs == 60 && bad.GlowBrightness == 100 && bad.GlowSpeed == 25 && bad.AnimationMs == 100 && bad.IdleDelayMs == 200, "Notch limits");
        var vm = new IslandViewModel();
        using var services = new SystemModules(dir, new Mixer(), new PowerFake(), vm.Events);
        vm.Systems = services;
        // Keep the original layout without monitoring live playback during Idle tests.
        using var manager = new ModuleManager(services.All.Select(m => m.Descriptor.Id == "music"
            ? new DemoModule(m.Descriptor) : m), Errors.Add);
        var island = new IslandWindow(vm, prefs, manager) { TabStripAt = _ => false };
        // Keep real desktop input out of deterministic timing tests.
        island.SourceInitialized += (_, _) => SetWindowLong(island.Handle, -20, GetWindowLong(island.Handle, -20) | 0x20);
        island.Start();
        await Task.Delay(250);
        var stage = island.Surface;
        var hit = (Grid)island.FindName("HitZone");
        var notch = (Border)island.FindName("Notch");
        var glass = (Border)island.FindName("Glass");
        var shadow = (Border)island.FindName("Shadow");
        var screen = Desktop.Resolve(prefs.Monitor);
        var scale = Desktop.GetDpiForWindow(island.Handle) / 96d;
        Point Top() => stage.PointToScreen(new(stage.ActualWidth / 2, 0));
        void Pointer(bool enter)
        {
            hit.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0)
                { RoutedEvent = enter ? Mouse.MouseEnterEvent : Mouse.MouseLeaveEvent });
            if (enter) island.TrackHover(new(stage.ActualWidth/2, 1));
        }
        void Press() => hit.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
            { RoutedEvent = Mouse.PreviewMouseDownEvent });
        Check(vm.State.Mode == Mode.Idle && stage.ActualWidth == 132 && stage.ActualHeight == 16 &&
            Math.Abs(Top().Y - screen.Bounds.Top) < 1 && Math.Abs(Top().X - (screen.Work.Left + screen.Work.Width / 2d)) < 1,
            "Default notch centred and flush with top edge");
        Check(Descendants<TextBlock>(stage).Single(t => t.Text.Length > 0).Text == vm.Time && !Descendants<Button>(stage).Any() &&
            ((SolidColorBrush)notch.Background).Color == Colors.Black && notch.Opacity == 1 &&
            shadow.Opacity == 0 && glass.Opacity == 0 && notch.CornerRadius.TopLeft == 0 &&
            notch.CornerRadius.BottomLeft > 0, "Solid black, bottom corners only, center clock only");
        Save(island, "notch-idle");
        vm.SetForecast(7, DateTime.Now.AddHours(1));
        Check(Descendants<TextBlock>(stage).Any(t => t.Text == "7°"), "Only valid forecast shown");
        vm.SetForecast(7, DateTime.Now.AddMinutes(-1));
        Check(vm.Temperature == "", "Expired forecast hidden");
        Check(IslandWindow.InHoverZone(new(66, 0), stage.RenderSize, false, true) &&
            !IslandWindow.InHoverZone(new(66, 6), stage.RenderSize, false, true) &&
            !IslandWindow.InHoverZone(new(66, -100), stage.RenderSize, false, false) &&
            IslandWindow.InHoverZone(new(66, 15), stage.RenderSize, true, false), "Tab strip, outside monitor and mirrored edge");
        island.TrackHover(new(2, 1));
        await Task.Delay(240);
        Check(vm.State.Mode == Mode.Idle, "Outer edge ignores hover");
        Pointer(true);
        await Task.Delay(75);
        Pointer(false);
        await Task.Delay(210);
        Check(vm.State.Mode == Mode.Idle, "Brief tab crossing cancelled");
        Pointer(true);
        await Task.Delay(prefs.HoverDelayMs + 155);
        if (SystemParameters.ClientAreaAnimation)
            Check(island.Animating && stage.ActualWidth > 132 && stage.ActualWidth < 320, "Intermediate hover geometry");
        await Task.Delay(300);
        Check(vm.State.Mode == Mode.Compact && stage.ActualWidth == 260 && notch.Opacity == 0, "Hover wakes compact pill");
        Save(island, "notch-hover");
        Pointer(false);
        await Task.Delay(300);
        Check(vm.State.Mode == Mode.Compact, "No premature collapse");
        Pointer(true);
        await Task.Delay(1100);
        Check(vm.State.Mode == Mode.Compact, "Re-entry cancels pending timer");
        Pointer(false);
        await Task.Delay(1460);
        Check(vm.State.Mode == Mode.Idle && !island.Animating, "Delayed return from compact");
        Pointer(true);
        Press();
        await Task.Delay(490);
        Check(vm.State.Mode == Mode.Expanded && stage.ActualWidth == 1314, "Click during wake opens original panel");
        island.SetSettingsOpen(true);
        Pointer(false);
        await Task.Delay(1140);
        Check(vm.State.Mode == Mode.Expanded, "Editor holds panel");
        var editor = new EditorWindow(prefs, false, (p, _) => store.Save(p)) { ShowActivated = false };
        editor.BindPlayer(services.Music);
        editor.Show();
        await Task.Delay(250);
        Check(((Button)editor.FindName("PlayerChoice")).IsVisible, "Player selection in editor");
        Save(editor, "notch-editor");
        void Adjust(string name, double value) => Descendants<Slider>(editor)
            .Single(s => AutomationProperties.GetName(s) == name).SetCurrentValue(Slider.ValueProperty, value);
        Adjust("Ширина брови", 158);
        Adjust("Высота брови", 20);
        Adjust("Длительность анимации", 150);
        Adjust("Задержка Idle", 400);
        Adjust("Наведение", 100);
        Adjust("Яркость", 40);
        Adjust("Скорость", 125);
        Adjust("Отступ", 18);
        ((TextBox)editor.FindName("NotchColor")).Text = "#191F28";
        await Task.Delay(100);
        Descendants<Button>(editor).Single(b => b.Content?.ToString() == "Сохранить")
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var custom = store.Load();
        Check(custom.NotchWidth == 158 && custom.NotchHeight == 20 && custom.AnimationMs == 150 &&
            custom.IdleDelayMs == 400 && custom.NotchColor == "#191F28" && custom.Opacity == 95 &&
            custom.GlowBrightness == 40 && custom.GlowSpeed == 125 && custom.HoverDelayMs == 100 && custom.Offset == 18, "Editor saves notch settings without changing opacity");
        island.Apply(custom);
        island.SetSettingsOpen(false);
        Click(stage, "Система");
        await Task.Delay(820);
        Check(vm.State.Current?.Panel == "system", "Open module protected beyond timeout");
        Click(stage, "Назад");
        await Task.Delay(270);
        Check(vm.State.Mode == Mode.Expanded && !island.Animating, "Custom animation speed and return from module");
        await Task.Delay(450);
        Check(vm.State.Mode == Mode.Idle && stage.ActualWidth == 158 && Math.Abs(Top().Y - screen.Bounds.Top) < 1,
            "Expanded collapses to resized notch without inset");
        vm.Events.Post(Notice.Example);
        vm.Events.Post(Notice.Example);
        await Task.Delay(630);
        Check(vm.State.Mode == Mode.Contextual && Math.Abs(Top().Y - screen.Work.Top - 18 * scale) < 1.1,
            "Event wakes automatically and restores active inset");
        vm.State.Dismiss();
        Check(vm.State.Current != null, "Next notification stays open");
        vm.State.Dismiss();
        await Task.Delay(300);
        Check(vm.State.Mode == Mode.Idle, "Notifications restore idle");
        Pointer(true);
        await Task.Delay(300);
        Check(vm.State.Mode == Mode.Compact && Math.Abs(Top().Y - screen.Work.Top - 18 * scale) < 1.1,
            "Active pill respects saved offset");
        custom.AutoCollapse = false;
        island.Apply(custom);
        Press();
        Pointer(false);
        await Task.Delay(640);
        Check(vm.State.Mode == Mode.Expanded, "Pinned expanded panel stays open");
        vm.State.Toggle();
        await Task.Delay(660);
        custom.AtBottom = true;
        custom.Scale = 125;
        island.Apply(custom);
        await Task.Delay(200);
        Check(vm.State.Mode == Mode.Idle && Math.Abs(stage.PointToScreen(new(0, stage.ActualHeight)).Y - screen.Work.Bottom) < 1.1 &&
            notch.CornerRadius.BottomLeft == 0 && notch.CornerRadius.TopLeft > 0, "Bottom setting mirrors edge at 125%");
        custom.IdleEnabled = false;
        island.Apply(custom);
        Pointer(false);
        await Task.Delay(650);
        Check(vm.State.Mode == Mode.Compact && notch.Opacity == 0 && !island.Animating, "Opt-out restores compact mode");
        island.Close();
        Check(Errors.Count == 0, "No module failures");
    }
}
