using System.Globalization;
using System.Text.Json;

namespace HibaIsland.Core;

public record City(int Id, string Name, double Lat, double Lon, string Zone, string Region = "")
{
    public static City Default => new(693805,"Симферополь",44.95719,34.11079,"Europe/Simferopol");
    internal TimeZoneInfo TimeZone => TimeZoneInfo.FindSystemTimeZoneById(Zone);
    internal DateTimeOffset Local(DateTimeOffset utc) => TimeZoneInfo.ConvertTime(utc,TimeZone);
    internal bool Valid()
    {
        try { return Id > 0 && !string.IsNullOrWhiteSpace(Name) && Math.Abs(Lat)<=90 && Math.Abs(Lon)<=180 && TimeZone != null; }
        catch (Exception) { return false; }
    }
    internal string Yandex => FormattableString.Invariant($"https://yandex.ru/pogoda/?lat={Lat}&lon={Lon}");
}

internal record Hour(DateTimeOffset Time, double? Temp, int? Chance, int? Code)
{
    internal string? Wet => Code switch
    {
        51 or 53 or 55 or 56 or 57 => "Морось",
        61 or 63 or 65 or 66 or 67 or 80 or 81 or 82 => "Дождь",
        71 or 73 or 75 or 77 or 85 or 86 => "Снег",
        95 or 96 or 99 => "Гроза",
        _ => null
    };
    internal string Condition => Wet ?? (Code switch
    {
        0 => "Ясно", 1 => "Малооблачно", 2 => "Переменная облачность", 3 => "Пасмурно",
        45 or 48 => "Туман", _ => "Нет данных"
    });
}

internal record Forecast(City City, DateTimeOffset Loaded, Hour Current, double? Feels, Hour[] Hours)
{
    internal static string Degrees(double? value) => value.HasValue ?
        Math.Round(value.Value,MidpointRounding.AwayFromZero).ToString("+0;−0;0",CultureInfo.InvariantCulture)+"°" : "—";

    internal bool Fresh(DateTimeOffset now) => now >= Loaded && now - Loaded < TimeSpan.FromMinutes(45)
        && Current.Time <= now.AddMinutes(15) && now - Current.Time < TimeSpan.FromMinutes(65);
    internal Hour[] Next(DateTimeOffset now) => Hours.Where(h => h.Time > now).Take(24).ToArray();
    internal double? Compact(DateTimeOffset now) => Fresh(now) && Next(now).FirstOrDefault() is { } first
        && first.Time <= now.AddHours(1) ? first.Temp : null;

    internal (double? Low,double? High) Range(DateTimeOffset now)
    {
        var zone = City.TimeZone;
        var date = City.Local(now).Date;
        var today = Hours.Where(h => TimeZoneInfo.ConvertTime(h.Time,zone).Date == date).ToArray();
        if (today.Length < 23 || today.Any(h => h.Temp == null)) return (null,null);
        return (today.Min(h => h.Temp),today.Max(h => h.Temp));
    }

    internal (string Window,string Summary) Rain(DateTimeOffset now)
    {
        var hours = Next(now);
        var wet = hours.FirstOrDefault(h => h.Wet != null && h.Chance is not 0);
        var point = wet ?? hours.FirstOrDefault();
        if (point == null) return ("Нет данных","");
        var from = City.Local(point.Time.AddHours(-1));
        var to = City.Local(point.Time);
        string label = $"{from:HH:mm}–{to:HH:mm}" + (from.Date > City.Local(now).Date ? " завтра" : "");
        var summary = wet != null ? wet.Wet + (Current.Wet == wet.Wet ? " сейчас" : " · ожидается") :
            hours.Length < 6 || hours.Take(6).Any(h => h.Code == null || h.Chance == null || h.Chance >= 50 || h.Wet != null)
            ? "Недостаточно данных" : "Без осадков в ближайшие часы";
        if (wet == null && Current.Wet != null) summary = Current.Wet+" сейчас";
        return ((point.Chance is int n ? $"{n}%" : "—") + "   ·   "+label,summary);
    }

    internal static Forecast Parse(City city,string json,DateTimeOffset now)
    {
        using var doc = JsonDocument.Parse(json);
        var current = doc.RootElement.GetProperty("current");
        var data = doc.RootElement.GetProperty("hourly");
        var times = data.GetProperty("time");
        static double? Value(JsonElement obj,string key,int index = -1)
        {
            if (!obj.TryGetProperty(key,out var v)) return null;
            if (index >= 0)
            {
                if (v.ValueKind != JsonValueKind.Array || index >= v.GetArrayLength()) return null;
                v = v[index];
            }
            return v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var n) && double.IsFinite(n) ? n : null;
        }
        static DateTimeOffset Stamp(JsonElement t) => DateTimeOffset.FromUnixTimeSeconds(t.GetInt64());
        var hours = new SortedDictionary<DateTimeOffset,Hour>();
        int i = -1;
        foreach (var t in times.EnumerateArray())
        {
            i++;
            if (t.ValueKind != JsonValueKind.Number) continue;
            var at = Stamp(t);
            var chance = Value(data,"precipitation_probability",i);
            hours[at] = new(at,Value(data,"temperature_2m",i),chance is >=0 and <=100 ? (int)chance : null,
                (int?)Value(data,"weather_code",i));
        }
        var actual = new Hour(Stamp(current.GetProperty("time")),Value(current,"temperature_2m"),null,(int?)Value(current,"weather_code"));
        if (hours.Count == 0 || hours.Last().Key <= now || hours.Values.All(h => h.Temp == null)) throw new InvalidDataException();
        return new(city,now,actual,Value(current,"apparent_temperature"),hours.Values.ToArray());
    }
}

internal sealed class WeatherAlerts
{
    private readonly Dictionary<string,DateTimeOffset> _last = [];
    internal string? Compare(Forecast? old,Forecast next,DateTimeOffset now)
    {
        if (old == null || old.City != next.City || !old.Fresh(now) || !next.Fresh(now)) return null;
        var before = old.Next(now);
        foreach (var h in next.Next(now).Where(h => h.Time <= now.AddHours(3)))
        {
            var prior = before.FirstOrDefault(p => p.Time == h.Time);
            if (prior == null) continue;
            string? type = h.Wet != null && h.Chance >= 60 && prior.Chance < 60 && next.Current.Wet == null ? h.Wet :
                h.Temp <= 0 && prior.Temp > 0 && next.Current.Temp > 0 ? "Заморозок" :
                h.Temp is double t && prior.Temp is double p && Math.Abs(t-p)>=6 ? "Перепад температуры" : null;
            if (type == null) continue;
            string key = next.City.Id + type;
            if (now - _last.GetValueOrDefault(key) < TimeSpan.FromHours(6)) continue;
            _last[key] = now;
            return $"{type} по прогнозу · до {next.City.Local(h.Time):HH:mm}";
        }
        return null;
    }
}
