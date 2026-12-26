using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace HibaIsland.Platform;

internal static class Meteo
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(12) };
    internal static async Task<Forecast> Get(City city,CancellationToken cancel)
    {
        var url = FormattableString.Invariant($"https://api.open-meteo.com/v1/forecast?latitude={city.Lat}&longitude={city.Lon}") +
            "&timeformat=unixtime&timezone=GMT&past_days=1&forecast_days=3&current=temperature_2m,apparent_temperature,weather_code" +
            "&hourly=temperature_2m,weather_code,precipitation_probability";
        var json = await Http.GetStringAsync(url,cancel).ConfigureAwait(false);
        return Forecast.Parse(city,json,DateTimeOffset.UtcNow);
    }

    internal static async Task<City[]> Find(string name,CancellationToken cancel)
    {
        var url = "https://geocoding-api.open-meteo.com/v1/search?language=ru&count=12&name="+Uri.EscapeDataString(name.Trim());
        using var doc = JsonDocument.Parse(await Http.GetStringAsync(url,cancel).ConfigureAwait(false));
        if (!doc.RootElement.TryGetProperty("results",out var items)) return [];
        static string Read(JsonElement e,string key) => e.TryGetProperty(key,out var s) ? s.GetString() ?? "" : "";
        return items.EnumerateArray().Select(e => new City(e.GetProperty("id").GetInt32(),Read(e,"name"),
            e.GetProperty("latitude").GetDouble(),e.GetProperty("longitude").GetDouble(),Read(e,"timezone"),
            string.Join(", ",new[]{Read(e,"admin1"),Read(e,"country")}.Where(s => s != ""))))
            .Where(c => c.Valid()).ToArray();
    }
}

internal sealed class WeatherService(string directory, Func<City,CancellationToken,Task<Forecast>>? fetch = null) : IDisposable
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMinutes(1) };
    private readonly WeatherAlerts _alerts = new();
    private CancellationTokenSource? _request;
    private DateTimeOffset _due;
    private int _failures;
    private bool _notify;
    internal City City { get; private set; } = City.Default;
    internal Forecast? Data { get; private set; }
    internal bool Loading { get; private set; }
    internal bool Failed { get; private set; }
    internal event Action? Changed;
    internal event Action<string>? Alert;
    internal DateTimeOffset Now => DateTimeOffset.UtcNow;
    internal void Configure(Preferences prefs,bool enabled)
    {
        _notify = prefs.WeatherAlerts;
        if (!enabled) { Dispose(); return; }
        if (_timer.IsEnabled && City == prefs.WeatherCity) return;
        Dispose();
        City = prefs.WeatherCity;
        _timer.Tick += Tick;
        _timer.Start();
        _ = Refresh(true);
    }

    private void Tick(object? sender,EventArgs e)
    {
        Changed?.Invoke();
        if (!Loading && Now >= _due) _ = Refresh(false);
    }

    internal async Task Refresh(bool initial)
    {
        if (Loading || !_timer.IsEnabled) return;
        using var request = new CancellationTokenSource();
        _request = request;
        var city = City;
        var path = Path.Combine(directory,"weather",city.Id+".json");
        Loading = true;
        Changed?.Invoke();
        try
        {
            if (initial && File.Exists(path))
            {
                try
                {
                    var cached = JsonSerializer.Deserialize<Forecast>(await File.ReadAllTextAsync(path,request.Token));
                    if (request.IsCancellationRequested) return;
                    if (cached?.City == city && cached.Hours is { Length: >0 } && cached.Current != null &&
                        cached.Hours.All(h => h != null) && Now >= cached.Loaded)
                    {
                        Data = cached;
                        Changed?.Invoke();
                        _due = cached.Loaded.AddMinutes(20);
                        if (_due > Now && cached.Fresh(Now)) return;
                    }
                }
                catch (Exception) when (!request.IsCancellationRequested) { /* Ignore broken cache. */ }
            }
            var next = await (fetch ?? Meteo.Get)(city,request.Token);
            if (request.IsCancellationRequested || next.City != city) return;
            if (!initial && _notify && _alerts.Compare(Data,next,Now) is string message) Alert?.Invoke(message);
            Data = next;
            _failures = 0;
            Failed = false;
            _due = Now.AddMinutes(20);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                await File.WriteAllTextAsync(path+".tmp",JsonSerializer.Serialize(next),request.Token);
                if (!request.IsCancellationRequested) File.Move(path+".tmp",path,true);
            }
            catch (Exception) { /* Cache is optional. */ }
        }
        catch (Exception)
        {
            if (request.IsCancellationRequested) return;
            Failed = true;
            _due = Now.AddMinutes(Math.Min(30,2 << Math.Min(_failures++,4)));
        }
        finally
        {
            if (_request == request) { _request = null; Loading = false; Changed?.Invoke(); }
        }
    }

    public void Dispose()
    {
        _timer.Stop();
        _timer.Tick -= Tick;
        _request?.Cancel();
        _request = null;
        Loading = Failed = false;
        _failures = 0;
        Data = null;
    }
}
