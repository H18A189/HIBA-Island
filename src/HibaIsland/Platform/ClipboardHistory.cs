using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace HibaIsland.Platform;

internal sealed class ClipboardHistory(string directory)
{
    private readonly string _settings = Path.Combine(directory, "history-options.json");
    public TextStore Store { get; } = new(Path.Combine(directory, "history.bin"), true);
    public HistoryOptions Options { get; private set; } = new();
    public bool Listening { get; private set; }
    public bool Loaded { get; private set; }
    public string? Error { get; private set; }
    private HwndSource? _source;
    private uint _sequence;
    private readonly DispatcherTimer _retry = new() { Interval = TimeSpan.FromMilliseconds(85) };
    private int _attempts;

    [DllImport("user32.dll")] private static extern bool AddClipboardFormatListener(nint hwnd);
    [DllImport("user32.dll")] private static extern bool RemoveClipboardFormatListener(nint hwnd);
    [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] private static extern nint GetClipboardOwner();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint id);
    [DllImport("user32.dll")] private static extern bool OpenClipboard(nint hwnd);
    [DllImport("user32.dll")] private static extern bool CloseClipboard();
    [DllImport("user32.dll")] private static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("user32.dll")] private static extern nint GetClipboardData(uint format);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterClipboardFormat(string format);
    [DllImport("kernel32.dll")] private static extern nint GlobalLock(nint handle);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(nint handle);
    [DllImport("kernel32.dll")] private static extern nuint GlobalSize(nint handle);

    private static readonly uint Exclude = RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");
    private static readonly uint Allow = RegisterClipboardFormat("CanIncludeInClipboardHistory");

    public void Start(nint hwnd)
    {
        _source = HwndSource.FromHwnd(hwnd);
        _retry.Tick -= Read;
        _retry.Tick += Read;
        try
        {
            if (!Loaded)
            {
                var options = LocalData.Read<HistoryOptions>(_settings);
                if (options.Limit is not (10 or 25 or 50) || options.Exclusions == null) throw new InvalidDataException();
                Store.Load(options.Save, options.Limit);
                Loaded = true;
                Options = options;
            }
            Subscribe();
        }
        catch (Exception ex) { Fail(ex); }
    }

    public void Stop()
    {
        Unsubscribe();
        _source = null;
        _retry.Tick -= Read;
    }

    public void Configure(HistoryOptions options)
    {
        if (!Loaded || options.Limit is not (10 or 25 or 50)) throw new InvalidOperationException();
        Unsubscribe();
        try
        {
            if (Options.Save != options.Save || Options.Limit != options.Limit)
                Store.Configure(options.Save, options.Limit);
            LocalData.Write(_settings, options);
            Options = options;
            Error = null;
            Subscribe();
        }
        catch (Exception ex) { Fail(ex); throw; }
    }

    private void Fail(Exception ex)
    {
        Unsubscribe();
        Error = "История остановлена. Проверьте локальное хранилище.";
        Diagnostics.Report(ex);
    }

    private void Subscribe()
    {
        if (!Options.Enabled || Options.Private || _source == null || Listening) return;
        _sequence = GetClipboardSequenceNumber();
        if (!AddClipboardFormatListener(_source.Handle)) throw new InvalidOperationException();
        _source.AddHook(Message);
        Listening = true;
        Error = null;
    }

    private void Unsubscribe()
    {
        _retry.Stop();
        if (Listening && _source is { IsDisposed: false })
        {
            _source.RemoveHook(Message);
            RemoveClipboardFormatListener(_source.Handle);
        }
        Listening = false;
    }

    private nint Message(nint hwnd, int message, nint w, nint l, ref bool handled)
    {
        if (message == 0x031D && Listening)
        {
            _retry.Stop();
            _attempts = 0;
            _retry.Start();
        }
        return 0;
    }

    private static bool ExcludedOwner(nint window, HistoryOptions options)
    {
        if (window == 0 || GetWindowThreadProcessId(window, out uint id) == 0 || id == Environment.ProcessId) return true;
        using var process = Process.GetProcessById((int)id);
        return options.Excluded(process.ProcessName);
    }

    private static string? ReadText()
    {
        const uint unicode = 13;
        if (Exclude == 0 || Allow == 0 || !IsClipboardFormatAvailable(unicode) ||
            IsClipboardFormatAvailable(Exclude)) return null;
        if (IsClipboardFormatAvailable(Allow))
        {
            nint marker = GetClipboardData(Allow);
            if (GlobalSize(marker) < 4) return null;
            nint ptr = GlobalLock(marker);
            if (ptr == 0) return null;
            try { if (Marshal.ReadInt32(ptr) != 1) return null; }
            finally { GlobalUnlock(marker); }
        }
        nint data = GetClipboardData(unicode);
        nuint bytes = GlobalSize(data);
        if (bytes < 4 || bytes > 32770) return null;
        nint chars = GlobalLock(data);
        if (chars == 0) return null;
        try { return Marshal.PtrToStringUni(chars, (int)bytes / 2)?.Split('\0', 2)[0]; }
        finally { GlobalUnlock(data); }
    }

    private void Read(object? sender, EventArgs e)
    {
        _retry.Stop();
        if (!Listening || _source == null || GetClipboardSequenceNumber() == _sequence) return;
        if (!OpenClipboard(_source.Handle))
        {
            if (++_attempts < 4) _retry.Start();
            return;
        }
        string? text = null;
        try
        {
            _sequence = GetClipboardSequenceNumber();
            if (!ExcludedOwner(GetClipboardOwner(), Options)) text = ReadText();
        }
        catch (Exception) { /* Unknown or protected owner. Ignore the item. */ }
        finally { CloseClipboard(); }
        if (string.IsNullOrWhiteSpace(text)) return;
        try { Store.Save(text); }
        catch (Exception ex) { Fail(ex); }
    }
}
