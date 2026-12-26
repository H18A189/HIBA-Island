using System.Diagnostics;
using NAudio.CoreAudioApi;

namespace HibaIsland.Platform;

internal record Endpoint(string Id, string Name, int Level, bool Muted);
internal record MixerLine(string Id, string Name, int Level, bool Muted, bool Active = true);
internal record AudioSample(Endpoint? Output, Endpoint? Input, List<MixerLine> Apps);

internal interface IAudio
{
    AudioSample Read(bool mixer);
    void Change(string deviceId, bool input, string? sessionId, int? level, bool? mute);
}

internal sealed class WindowsAudio : IAudio
{
    private static MMDevice? Default(MMDeviceEnumerator devices, bool input)
    {
        var flow = input ? DataFlow.Capture : DataFlow.Render;
        return devices.HasDefaultAudioEndpoint(flow, Role.Multimedia)
            ? devices.GetDefaultAudioEndpoint(flow, Role.Multimedia) : null;
    }

    private static int Level(float scalar) => (int)Math.Round(Math.Clamp(scalar, 0, 1) * 100);
    private static Endpoint? ReadEndpoint(MMDeviceEnumerator devices, bool input)
    {
        try
        {
            using var device = Default(devices, input);
            if (device == null) return null;
            var volume = device.AudioEndpointVolume;
            return new(device.ID, device.FriendlyName, Level(volume.MasterVolumeLevelScalar), volume.Mute);
        }
        catch (System.Runtime.InteropServices.COMException) { return null; }
    }

    public AudioSample Read(bool mixer)
    {
        using var devices = new MMDeviceEnumerator();
        var output = ReadEndpoint(devices, false);
        var input = ReadEndpoint(devices, true);
        var apps = new List<MixerLine>();
        if (mixer && output != null)
        {
            using var device = Default(devices, false);
            if (device?.ID == output.Id)
            {
                var sessions = device.AudioSessionManager.Sessions;
                for (int i = 0; i < sessions.Count; i++)
                {
                    try
                    {
                        using var session = sessions[i];
                        if (session.SimpleAudioVolume == null ||
                            session.State == NAudio.CoreAudioApi.Interfaces.AudioSessionState.AudioSessionStateExpired) continue;
                        string name = "Системные звуки";
                        if (!session.IsSystemSoundsSession)
                        {
                            using var process = Process.GetProcessById((int)session.GetProcessID);
                            name = process.ProcessName;
                        }
                        apps.Add(new(session.GetSessionInstanceIdentifier, name,
                            Level(session.SimpleAudioVolume.Volume), session.SimpleAudioVolume.Mute,
                            session.State == NAudio.CoreAudioApi.Interfaces.AudioSessionState.AudioSessionStateActive));
                    }
                    catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or
                        System.ComponentModel.Win32Exception or System.Runtime.InteropServices.COMException) { }
                }
            }
        }
        return new(output, input, apps);
    }

    public void Change(string deviceId, bool input, string? sessionId, int? level, bool? mute)
    {
        using var devices = new MMDeviceEnumerator();
        using var device = Default(devices, input);
        if (device == null || device.ID != deviceId) throw new InvalidOperationException();
        float value = Math.Clamp(level ?? 0, 0, 100) / 100f;
        if (sessionId == null)
        {
            var volume = device.AudioEndpointVolume;
            if (level != null) volume.MasterVolumeLevelScalar = value;
            if (mute.HasValue) volume.Mute = mute.Value;
            return;
        }
        var sessions = device.AudioSessionManager.Sessions;
        for (int i = 0; i < sessions.Count; i++)
        {
            using var session = sessions[i];
            if (session.GetSessionInstanceIdentifier != sessionId) continue;
            if (level != null) session.SimpleAudioVolume.Volume = value;
            if (mute.HasValue) session.SimpleAudioVolume.Mute = mute.Value;
            return;
        }
        throw new InvalidOperationException();
    }
}
