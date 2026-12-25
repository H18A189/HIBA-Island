using System.Diagnostics;
using System.Runtime.InteropServices;

namespace HibaIsland.Platform;

internal static class YandexPlayer
{
    private static readonly string Exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Programs", "YandexMusic", "Яндекс Музыка.exe");
    private static long _launch;
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(nint hwnd, int command);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint hwnd);

    public static bool Running(out nint hwnd)
    {
        hwnd = 0;
        bool found = false;
        using var self = Process.GetCurrentProcess();
        int session = self.SessionId;
        foreach (var name in new[] { "Яндекс Музыка", "Yandex Music", "YandexMusic" })
        {
            foreach (var process in Process.GetProcessesByName(name))
            {
                using (process)
                {
                    if (process.SessionId != session) continue;
                    found = true;
                    if (process.MainWindowHandle != 0) hwnd = process.MainWindowHandle;
                }
            }
        }
        return found;
    }

    public static string Open()
    {
        try
        {
            if (Running(out var hwnd))
            {
                if (hwnd == 0) return "Откройте плеер из трея";
                ShowWindowAsync(hwnd, IsIconic(hwnd) ? 9 : 5);
                Desktop.SetForegroundWindow(hwnd);
                return "В плеере выберите «Текст песни»";
            }
            if (_launch != 0 && Stopwatch.GetElapsedTime(_launch).TotalSeconds < 6) return "Запускается…";
            if (!File.Exists(Exe)) return "Приложение не найдено";
            using var child = Process.Start(new ProcessStartInfo(Exe) { UseShellExecute = true });
            _launch = Stopwatch.GetTimestamp();
            return "Запускается…";
        }
        catch (Exception ex) { Diagnostics.Report(ex); return "Не удалось открыть приложение"; }
    }
}
