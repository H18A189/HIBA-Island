using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace HibaIsland.Platform;

internal record Link(string Id, string Name, string? LocalIp, bool Up, long Received, long Sent);
internal record NetworkSample(Link? Selected, Link[] Links, bool? Online, double? Down, double? Up);

internal sealed class NetworkMetrics
{
    private Link? _previous;
    private long _time;

    public static double? Mbps(long before, long after, double seconds) =>
        seconds > 0 && after >= before && before >= 0 ? (after - before) * 8d / seconds / 1e6 : null;

    private static bool? Online()
    {
        object? manager = null;
        try
        {
            var type = Type.GetTypeFromCLSID(new Guid("DCB00C01-570F-4A9B-8D69-199FDBA5723B"));
            manager = Activator.CreateInstance(type!);
            int flags = (int)((dynamic)manager!).GetConnectivity();
            return (flags & (0x40 | 0x400)) != 0;
        }
        catch (Exception) { return null; }
        finally { if (manager != null) Marshal.ReleaseComObject(manager); }
    }

    public NetworkSample Read(string? preferred)
    {
        var links = new List<(Link Link, int Weight)>();
        foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (adapter.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
            try
            {
                var props = adapter.GetIPProperties();
                var stats = adapter.GetIPStatistics();
                var address = props.UnicastAddresses.Select(a => a.Address)
                    .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
                bool up = adapter.OperationalStatus == OperationalStatus.Up;
                int weight = (up ? 16 : 0) + (props.GatewayAddresses.Count > 0 ? 4 : 0) +
                    (adapter.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211 ? 2 : 0)
                    + (address != null ? 1 : 0);
                links.Add((new(adapter.Id, adapter.Name, address?.ToString(), up, stats.BytesReceived, stats.BytesSent), weight));
            }
            catch (NetworkInformationException) { }
        }
        var sorted = links.OrderByDescending(x => x.Weight).Select(x => x.Link).ToArray();
        var link = string.IsNullOrEmpty(preferred) ? sorted.FirstOrDefault() : sorted.FirstOrDefault(x => x.Id == preferred);
        long now = Stopwatch.GetTimestamp();
        double? down = null, upRate = null;
        if (link is { Up: true } && _previous is { Up: true } && _previous.Id == link.Id)
        {
            double elapsed = Stopwatch.GetElapsedTime(_time, now).TotalSeconds;
            down = Mbps(_previous.Received, link.Received, elapsed);
            upRate = Mbps(_previous.Sent, link.Sent, elapsed);
        }
        (_previous, _time) = (link, now);
        return new(link, sorted, Online(), down, upRate);
    }

    public static async Task<string> PingHost(string host, CancellationToken token)
    {
        if (host.Length is 0 or > 253 || Uri.CheckHostName(host) == UriHostNameType.Unknown)
            return "Введите имя узла или IP";
        using var ping = new Ping();
        var result = await ping.SendPingAsync(host, TimeSpan.FromSeconds(3), cancellationToken: token);
        return result.Status == IPStatus.Success ? $"{result.RoundtripTime} мс" : "Нет ответа ICMP";
    }

    public static async Task<string> ExternalIp(CancellationToken token)
    {
        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
            { Timeout = TimeSpan.FromSeconds(6), MaxResponseContentBufferSize = 128 };
        var body = await client.GetStringAsync("https://api.ipify.org/", token);
        return IPAddress.TryParse(body.Trim(), out var ip) ? ip.ToString() : "Адрес недоступен";
    }
}
