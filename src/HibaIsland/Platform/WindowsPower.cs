using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace HibaIsland.Platform;

internal enum PowerAction { Sleep, Shutdown, Restart }

internal interface IPower
{
    bool CanSleep { get; }
    Task Execute(PowerAction action);
}

internal sealed class WindowsPower : IPower
{
    [DllImport("powrprof.dll")] private static extern byte IsPwrSuspendAllowed();
    public bool CanSleep => IsPwrSuspendAllowed() != 0;

    public async Task Execute(PowerAction action)
    {
        if (action == PowerAction.Sleep)
        {
            if (!CanSleep || !System.Windows.Forms.Application.SetSuspendState(
                System.Windows.Forms.PowerState.Suspend, false, false)) throw new InvalidOperationException();
            return;
        }

        string flag = action switch
        {
            PowerAction.Shutdown => "/s",
            PowerAction.Restart => "/r",
            _ => throw new ArgumentOutOfRangeException(nameof(action))
        };
        using var process = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "shutdown.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true, ArgumentList = { flag, "/t", "0" }
        }) ?? throw new InvalidOperationException();
        await process.WaitForExitAsync();
        if (process.ExitCode != 0) throw new InvalidOperationException();
    }
}
