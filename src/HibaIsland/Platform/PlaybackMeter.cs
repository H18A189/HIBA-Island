using System.Diagnostics;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace HibaIsland.Platform;

// The session peak is available before process loopback was introduced in build 20348.
internal sealed class PlaybackMeter : IDisposable
{
    private MMDevice? _device;
    private AudioSessionControl? _session;
    private string? _id;
    private long _next;

    internal static bool Matches(string id, string process) =>
        MusicService.IsYandex(id, null) ? MusicService.IsYandex(process, null) :
        id.Equals(process + ".exe", StringComparison.OrdinalIgnoreCase) &&
        process.ToLowerInvariant() is not ("chrome" or "msedge" or "firefox" or "browser" or "brave" or "opera" or "vivaldi");

    public double? Read(string? id)
    {
        if (id == null) return null;
        try
        {
            if (_id != id || Environment.TickCount64 >= _next)
            {
                Dispose();
                _id = id;
                _next = Environment.TickCount64 + 5000;
                using var devices = new MMDeviceEnumerator();
                if (!devices.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia)) return null;
                _device = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                var sessions = _device.AudioSessionManager.Sessions;
                for (int i = 0; i < sessions.Count; i++)
                {
                    var item = sessions[i];
                    try
                    {
                        if (item.IsSystemSoundsSession || item.State != AudioSessionState.AudioSessionStateActive) continue;
                        using var process = Process.GetProcessById((int)item.GetProcessID);
                        if (!Matches(id, process.ProcessName)) continue;
                        _session = item;
                        break;
                    }
                    catch (Exception e) when (e is ArgumentException or System.ComponentModel.Win32Exception) { }
                    finally { if (item != _session) item.Dispose(); }
                }
            }
            return _session?.AudioMeterInformation.MasterPeakValue;
        }
        catch (Exception)
        {
            Dispose();
            _id = id;
            _next = Environment.TickCount64 + 5000;
            return null;
        }
    }

    public void Dispose()
    {
        _session?.Dispose();
        _device?.Dispose();
        _session = null;
        _device = null;
        _id = null;
    }
}
