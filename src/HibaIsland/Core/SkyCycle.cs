using CosineKitty;

namespace HibaIsland.Core;

internal record Orb(double Altitude,double Azimuth,double X,double Height);
internal record SkyCycle(Orb Sun,Orb Moon,double Phase,double Fraction,DateTimeOffset? Rise,DateTimeOffset? Set,
    string Caption,string MoonCaption)
{
    internal static SkyCycle At(City city,DateTimeOffset utc)
    {
        var local = city.Local(utc);
        var observer = new Observer(city.Lat,city.Lon,0);
        var time = new AstroTime(utc.UtcDateTime);
        Orb Position(Body body)
        {
            var eq = Astronomy.Equator(body,time,observer,EquatorEpoch.OfDate,Aberration.Corrected);
            var horizon = Astronomy.Horizon(time,observer,eq.ra,eq.dec,Refraction.Normal);
            var angle = Astronomy.HourAngle(body,time,observer);
            var max = Math.Max(1,90-Math.Abs(city.Lat-eq.dec));
            var h = Math.Clamp(horizon.altitude/max,0,1);
            // Map the two halves of the diurnal arc to a stylised skyline.
            return new(horizon.altitude,horizon.azimuth,.5+(angle>12 ? -1 : 1)*.39*Math.Sqrt(1-h),h);
        }
        var sun = Position(Body.Sun);
        var moon = Position(Body.Moon);
        var zone = city.TimeZone;
        var start = local.Date;
        while (zone.IsInvalidTime(start)) start=start.AddMinutes(1);
        var midnight = new AstroTime(TimeZoneInfo.ConvertTimeToUtc(start,zone));
        DateTimeOffset? Event(Direction direction)
        {
            var eventTime = Astronomy.SearchRiseSet(Body.Sun,observer,direction,midnight,1.1);
            if (eventTime == null) return null;
            var at = city.Local(eventTime.ToUtcDateTime());
            return at.Date == local.Date ? at : null;
        }
        var rise=Event(Direction.Rise);
        var set=Event(Direction.Set);
        var phase = Astronomy.MoonPhase(time);
        var fraction = Astronomy.Illumination(Body.Moon,time).phase_fraction;
        string[] names = ["Новолуние","Растущий серп","Первая четверть","Растущая Луна","Полнолуние",
            "Убывающая Луна","Последняя четверть","Убывающий серп"];
        var moonCaption = $"{names[(int)((phase+22.5)/45)%8]} · {fraction*100:0}%";
        var next = new[]{rise,set}.Where(t => t>utc).Min();
        var caption = moonCaption;
        if (next != null)
        {
            var left = next.Value-utc;
            caption = (next==rise ? "До восхода " : "До заката ")+$"{(int)left.TotalHours} ч {left.Minutes} мин";
        }
        else if (rise == null && set == null) caption = sun.Altitude >= -.83 ? "Полярный день" : "Полярная ночь";
        else if (sun.Altitude < 0 && moon.Altitude < 0) caption = "Луна за горизонтом";
        return new(sun,moon,phase,fraction,rise,set,caption,moonCaption);
    }
}

internal static class NightVisit
{
    internal static bool TryStart(string folder,DateTimeOffset local,double altitude,bool motion,Func<double> random)
    {
        if (!motion || altitude >= -12 || random() >= .005) return false;
        var id = local.DateTime.AddHours(-12).ToString("yyyyMMdd",System.Globalization.CultureInfo.InvariantCulture);
        var path = Path.Combine(folder,"sky-night.txt");
        try
        {
            if (File.Exists(path) && string.CompareOrdinal(File.ReadAllText(path),id)>=0) return false;
            Directory.CreateDirectory(folder);
            File.WriteAllText(path,id);
            return true;
        }
        catch (Exception) { return false; }
    }
}
