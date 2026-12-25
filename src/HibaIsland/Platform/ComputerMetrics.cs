using System.Runtime.InteropServices;

namespace HibaIsland.Platform;

internal record ComputerSample(int? Cpu, int? Gpu, int? Ram, double UsedGb, double TotalGb,
    int? GpuTemperature, string[] Disks);

internal sealed class ComputerMetrics : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Memory
    {
        public uint Size, Load;
        public ulong Total, Available, Page, AvailablePage, Virtual, AvailableVirtual, Extended;
    }

    [DllImport("kernel32")]
    private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    [DllImport("kernel32")]
    private static extern bool GlobalMemoryStatusEx(ref Memory state);

    private long _total, _idle;
    private GpuEngines? _engines;
    private AmdThermal? _thermal;

    internal static int? CpuLoad(long total, long idle) => total <= 0 || idle < 0 || idle > total
        ? null : (int)Math.Round(100d * (total - idle) / total);

    public ComputerSample Read(bool details)
    {
        int? cpu = null;
        if (GetSystemTimes(out var idle, out var kernel, out var user))
        {
            long total = kernel + user;
            if (_total > 0) cpu = CpuLoad(total - _total, idle - _idle);
            (_total, _idle) = (total, idle);
        }
        var ram = new Memory { Size = (uint)Marshal.SizeOf<Memory>() };
        int? load = GlobalMemoryStatusEx(ref ram) ? (int)ram.Load : null;
        var disks = new List<string>();
        const double gb = 1073741824d;
        if (details)
        {
            foreach (var disk in DriveInfo.GetDrives())
            {
                try
                {
                    if (disk.DriveType != DriveType.Fixed || !disk.IsReady) continue;
                    disks.Add($"{disk.Name[..2]}   {disk.AvailableFreeSpace / gb:N1} из {disk.TotalSize / gb:N1} ГиБ свободно");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
        _engines ??= new();
        if (details) _thermal ??= new();
        return new(cpu, _engines.Read(), load, (ram.Total - ram.Available) / gb, ram.Total / gb,
            details ? _thermal?.Read() : null, disks.ToArray());
    }

    public void Dispose()
    {
        _engines?.Dispose();
        _thermal?.Dispose();
    }
}

// Sum processes on the same adapter/engine, then take the busiest engine.
internal sealed class GpuEngines : IDisposable
{
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhOpenQuery(string? source, nuint data, out nint query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhAddEnglishCounter(nint query, string path, nuint data, out nint counter);
    [DllImport("pdh.dll")]
    private static extern uint PdhCollectQueryData(nint query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhGetFormattedCounterArray(nint counter, uint format, ref uint size, out uint count, nint items);
    [DllImport("pdh.dll")]
    private static extern uint PdhCloseQuery(nint query);
    [StructLayout(LayoutKind.Sequential)]
    private struct Item { public nint Name; public uint Status; public double Value; }

    private nint _query, _counter;
    public GpuEngines()
    {
        if (PdhOpenQuery(null, 0, out _query) != 0) return;
        if (PdhAddEnglishCounter(_query, @"\GPU Engine(*)\Utilization Percentage", 0, out _counter) != 0)
            Dispose();
    }

    public int? Read()
    {
        if (_query == 0 || PdhCollectQueryData(_query) != 0) return null;
        uint bytes = 0;
        const uint asDouble = 0x200;
        var status = PdhGetFormattedCounterArray(_counter, asDouble, ref bytes, out _, 0);
        if (status != 0x800007d2 || bytes == 0 || bytes > 16_777_216) return null;
        var buffer = Marshal.AllocHGlobal((int)bytes);
        try
        {
            if (PdhGetFormattedCounterArray(_counter, asDouble, ref bytes, out uint count, buffer) != 0) return null;
            var engines = new Dictionary<string, double>();
            int stride = Marshal.SizeOf<Item>();
            for (int i = 0; i < count; i++)
            {
                var item = Marshal.PtrToStructure<Item>(buffer + stride * i);
                if (item.Status > 1 || !double.IsFinite(item.Value)) continue;
                string name = Marshal.PtrToStringUni(item.Name) ?? "";
                int index = name.IndexOf("luid_", StringComparison.OrdinalIgnoreCase);
                if (index < 0) continue;
                string engine = name[index..].Split('#')[0];
                engines[engine] = engines.GetValueOrDefault(engine) + item.Value;
            }
            return engines.Count == 0 ? null : (int)Math.Clamp(Math.Round(engines.Values.Max()), 0, 100);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    public void Dispose()
    {
        if (_query != 0) PdhCloseQuery(_query);
        _query = 0;
    }
}

// The driver is optional. Only import the public ADL query API from System32.
internal sealed class AmdThermal : IDisposable
{
    private const string Library = "atiadlxx.dll";
    private delegate nint Allocator(int size);
    private static readonly Allocator Allocate = size => Marshal.AllocHGlobal(size);
    // ADLPMLogDataOutput: size followed by 256 (supported, value) pairs.
    private readonly int[] _data = new int[1 + 256 * 2];
    [DllImport(Library), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int ADL2_Main_Control_Create(Allocator allocate, int connected, out nint context);
    [DllImport(Library), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int ADL2_Main_Control_Destroy(nint context);
    [DllImport(Library), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int ADL2_Adapter_NumberOfAdapters_Get(nint context, out int count);
    [DllImport(Library), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int ADL2_Adapter_Active_Get(nint context, int index, out int active);
    [DllImport(Library), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int ADL2_New_QueryPMLogData_Get(nint context, int index, [In, Out] int[] data);

    private nint _context;
    private int _index = -1;
    public AmdThermal()
    {
        if (!Environment.Is64BitProcess || !File.Exists(Path.Combine(Environment.SystemDirectory, Library))) return;
        try
        {
            if (ADL2_Main_Control_Create(Allocate, 1, out var handle) != 0) return;
            _context = handle;
            if (ADL2_Adapter_NumberOfAdapters_Get(handle, out int count) != 0) return;
            for (int i = 0; i < count; i++)
            {
                if (ADL2_Adapter_Active_Get(handle, i, out int active) != 0 || active == 0) continue;
                _index = i;
                if (Read() != null) return;
                _index = -1;
            }
        }
        catch (Exception ex) { Diagnostics.Report(ex); _index = -1; }
    }

    public int? Read()
    {
        const int edge = 1 + 8 * 2; // ADL_PMLOG_TEMPERATURE_EDGE (°C)
        Array.Clear(_data);
        _data[0] = sizeof(int) * _data.Length;
        if (_index < 0 || ADL2_New_QueryPMLogData_Get(_context, _index, _data) != 0 ||
            _data[edge] == 0 || _data[edge + 1] is < 1 or > 150) return null;
        return _data[edge + 1];
    }

    public void Dispose()
    {
        if (_context != 0) ADL2_Main_Control_Destroy(_context);
        _context = 0;
    }
}
