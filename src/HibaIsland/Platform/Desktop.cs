using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Interop;
using Forms = System.Windows.Forms;
using Microsoft.Win32;

namespace HibaIsland.Platform;

public record Display(string Name, System.Drawing.Rectangle Work, System.Drawing.Rectangle Bounds, bool Primary)
{
    public string Label => $"{Name.Replace(@"\\.\DISPLAY", "Монитор ")}   ·   {Bounds.Width} × {Bounds.Height}" +
        (Primary ? "   ·   основной" : "");
}

public static class Desktop
{
    private const int ExStyle = -20, NoActivate = 0x08000000, ToolWindow = 0x80;
    private const uint SwpNoActivate = 0x0010, SwpNoZOrder = 0x0004;
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppName = "HIBA Island";

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(nint hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    private static extern int SetWindowLong(nint hwnd, int index, int value);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll")]
    internal static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32.dll")]
    internal static extern nint GetForegroundWindow();
    [DllImport("user32.dll")]
    private static extern nint GetShellWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(nint hwnd, StringBuilder name, int capacity);
    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint hwnd, out NativeRect rect);
    [DllImport("user32.dll")]
    private static extern bool IsIconic(nint hwnd);

    [StructLayout(LayoutKind.Sequential)]
    internal struct NativeRect { public int Left, Top, Right, Bottom; }

    public static List<Display> Displays() => Forms.Screen.AllScreens.Select(s =>
        new Display(s.DeviceName, s.WorkingArea, s.Bounds, s.Primary)).ToList();

    public static Display Resolve(string name)
    {
        var all = Displays();
        return all.Find(s => s.Name == name) ?? all.FirstOrDefault(s => s.Primary) ?? all.First();
    }

    public static void PreventActivation(nint hwnd)
    {
        int style = GetWindowLong(hwnd, ExStyle);
        if (SetWindowLong(hwnd, ExStyle, style | NoActivate | ToolWindow) == 0 && Marshal.GetLastWin32Error() != 0)
            throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    [DllImport("user32.dll")]
    internal static extern bool SetForegroundWindow(nint hwnd);

    public static void AllowTextInput(nint hwnd) =>
        SetWindowLong(hwnd, ExStyle, GetWindowLong(hwnd, ExStyle) & ~NoActivate);

    // Work area and SetWindowPos use physical pixels under PerMonitorV2.
    public static void Place(nint hwnd, Display display, int width, int height, int inset, bool bottom)
    {
        var work = display.Work;
        width = Math.Min(width, work.Width);
        height = Math.Min(height, work.Height);
        inset = Math.Min(inset, work.Height - height);
        int x = work.Left + (work.Width - width) / 2;
        int y = bottom ? work.Bottom - height - inset : work.Top + inset;
        if (!SetWindowPos(hwnd, 0, x, y, width, height, SwpNoActivate | SwpNoZOrder))
            throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    public static bool IsFullscreen(Display display, nint excluded, nint foreground)
    {
        if (foreground == 0 || foreground == excluded || foreground == GetShellWindow() ||
            IsIconic(foreground) || !GetWindowRect(foreground, out var r)) return false;
        var b = display.Bounds;
        if (r.Left > b.Left || r.Top > b.Top || r.Right < b.Right || r.Bottom < b.Bottom) return false;
        var name = new StringBuilder(128);
        GetClassName(foreground, name, name.Capacity);
        return name.ToString() is not ("WorkerW" or "Progman" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd");
    }

    public static bool StartupEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(AppName) is string;
        }
    }

    public static void SetStartup(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled)
            key.SetValue(AppName, $"\"{Environment.ProcessPath ?? throw new InvalidOperationException()}\"");
        else key.DeleteValue(AppName, false);
    }

    private const int Transparent = 0x20;

    internal static void PassThrough(nint handle, bool enabled)
    {
        int style = GetWindowLong(handle, ExStyle);
        SetWindowLong(handle, ExStyle, enabled ? style | Transparent : style & ~Transparent);
    }

    internal static bool TabStripAt(Point point)
    {
        var hwnd = GetForegroundWindow();
        if (!GetWindowRect(hwnd, out var r) || point.X < r.Left || point.X >= r.Right ||
            point.Y < r.Top || point.Y > r.Top + GetDpiForWindow(hwnd) * .65) return false;
        var name = new StringBuilder(80);
        GetClassName(hwnd, name, name.Capacity);
        return name.ToString() is "Chrome_WidgetWin_1" or "MozillaWindowClass" or "ApplicationFrameWindow";
    }
}
