using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace HibaIsland.Platform;

internal enum ChatTarget { ChatGPT, New, Codex }
internal static class ChatLauncher
{
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(nint hwnd, int command);

    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);

    private static async Task<bool> SwitchToCodex(nint hwnd)
    {
        for (int i = 0; i < 12 && Desktop.GetForegroundWindow() != hwnd; i++) await Task.Delay(50);
        if (Desktop.GetForegroundWindow() != hwnd || IsIconic(hwnd) ||
            new[] { 16,17,18,91,92 }.Any(key => GetAsyncKeyState(key) < 0)) return false;
        // Documented Windows shortcut. Never type a prompt or submit a chat.
        System.Windows.Forms.SendKeys.SendWait("%3");
        return true;
    }

    internal static async Task<string> Open(ChatTarget target)
    {
        const string family = "OpenAI.Codex_2p2nqsd0c76g0";
        if (target == ChatTarget.New)
        {
            // The unified ChatGPT app retains the codex: protocol. Never send a prompt.
            try
            {
                var options = new Windows.System.LauncherOptions { TargetApplicationPackageFamilyName = family };
                if (await Windows.System.Launcher.LaunchUriAsync(new Uri("codex://threads/new"), options))
                    return "Новый чат в приложении";
            }
            catch (Exception) { /* Fall back to the website if protocol activation fails. */ }
        }
        else
        {
            try
            {
                foreach (var name in new[] { "ChatGPT" })
                {
                    foreach (var p in Process.GetProcessesByName(name))
                    {
                        using (p)
                        {
                            if (p.MainWindowHandle == 0 || p.MainModule?.FileName is not string path ||
                                !path.Contains(@"\WindowsApps\OpenAI.", StringComparison.OrdinalIgnoreCase)) continue;
                            if (target == ChatTarget.Codex && !path.Contains("OpenAI.Codex_", StringComparison.OrdinalIgnoreCase)) continue;
                            var hwnd = p.MainWindowHandle;
                            if (IsIconic(hwnd)) ShowWindowAsync(hwnd, 9);
                            bool focused = SetForegroundWindow(hwnd);
                            if (target != ChatTarget.Codex) return focused ? "Клиент открыт" : "Перейдите в окно ChatGPT";
                            if (await SwitchToCodex(hwnd)) return "Команда Codex отправлена";
                            return await Web(target);
                        }
                    }
                }
                const string appId = family + "!App";
                var app = Windows.ApplicationModel.AppInfo.GetFromAppUserModelId(appId);
                if (app != null)
                {
                    var entries = await app.Package.GetAppListEntriesAsync();
                    var entry = entries.FirstOrDefault(e => e.AppUserModelId == appId);
                    if (entry != null && await entry.LaunchAsync())
                    {
                        if (target != ChatTarget.Codex) return "Клиент открыт";
                        for (int i = 0; i < 24; i++)
                        {
                            await Task.Delay(250);
                            foreach (var window in Process.GetProcessesByName("ChatGPT"))
                            {
                                using (window)
                                    if (window.MainWindowHandle != 0 && window.MainWindowHandle == Desktop.GetForegroundWindow()
                                        && window.MainModule?.FileName.Contains(@"\WindowsApps\OpenAI.Codex_",StringComparison.OrdinalIgnoreCase) == true
                                        && await SwitchToCodex(window.MainWindowHandle)) return "Команда Codex отправлена";
                            }
                        }
                    }
                }
            }
            catch (Exception) { /* Package absent or inaccessible. */ }
        }
        return await Web(target);
    }

    private static async Task<string> Web(ChatTarget target)
    {
        try
        {
            var url = target == ChatTarget.Codex ? "https://chatgpt.com/codex" : "https://chatgpt.com/";
            if (await Windows.System.Launcher.LaunchUriAsync(new Uri(url))) return "Открыто в браузере";
        }
        catch (Exception) { }
        return "Не удалось открыть ChatGPT";
    }
}
