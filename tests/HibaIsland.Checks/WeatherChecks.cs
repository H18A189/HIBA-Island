using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using HibaIsland.Core;
using HibaIsland.Platform;
using HibaIsland.Views;

internal static partial class Program
{
    private static async Task CheckWeather(bool live)
    {
        var dir = Path.Combine(Output,Guid.NewGuid().ToString());
        var city = City.Default;
        var now = DateTimeOffset.UtcNow;
        var start = DateTimeOffset.FromUnixTimeSeconds(now.ToUnixTimeSeconds()/3600*3600);
        var hours = Enumerable.Range(0,49).Select(i=>start.AddHours(i).ToUnixTimeSeconds()).ToArray();
        var json = JsonSerializer.Serialize(new
        {
            current = new { time=now.ToUnixTimeSeconds(), temperature_2m=3, apparent_temperature=-1, weather_code=2 },
            hourly = new { time=hours,temperature_2m=Enumerable.Range(-3,49).ToArray(),
                weather_code=new int[49],precipitation_probability=new int[49] }
        });
        var sample = Forecast.Parse(city,json,now);
        Check(sample.Next(start).Length==24 && sample.Compact(now)==-2 &&
            Forecast.Degrees(-2)=="−2°" && Forecast.Degrees(0)=="0°" && Forecast.Degrees(2)=="+2°","Strictly future, 24 points, signed degrees");
        Check(sample.Compact(now.AddMinutes(50))==null && sample.Rain(now).Summary.Contains("Без осадков"),"Expired / dry");
        var wet = sample with { Hours=sample.Hours.ToArray() };
        wet.Hours[1]=wet.Hours[1] with { Chance=75,Code=71 };
        var alerts = new WeatherAlerts();
        Check(wet.Rain(now).Window.StartsWith("75%") && wet.Rain(now).Summary.Contains("Снег") &&
            alerts.Compare(null,wet,now)==null && alerts.Compare(sample,wet,now)!=null &&
            alerts.Compare(sample,wet,now)==null && new WeatherAlerts().Compare(sample,wet,now.AddHours(1))==null,"Hourly snow, initial silence, cooldown, stale");
        var missing = Forecast.Parse(city,json.Replace("\"weather_code\":[0,0,","\"weather_code\":[0,null,").Replace("[-3,-2,","[-3,null,"),now);
        Check(missing.Compact(now)==null && missing.Rain(now).Summary.Contains("Недостаточно"),"Missing point");
        var other=new City(498817,"Санкт-Петербург",59.94,30.31,"Europe/Moscow");
        var berlin=new City(1,"Берлин",52.52,13.4,"Europe/Berlin");
        var dst=DateTimeOffset.Parse("2026-10-25T00:00:00Z");
        Check(berlin.Local(dst).Hour==berlin.Local(dst.AddHours(1)).Hour && berlin.Local(dst).Offset!=berlin.Local(dst.AddHours(1)).Offset
            && city.Local(start.AddHours(24)).Day!=city.Local(start).Day,"DST repeat and local date");
        var polar = new City(2,"Тромсё",69.65,18.96,"Europe/Oslo");
        DateTimeOffset At(int month,int day,int hour) => new(2026,month,day,hour,0,0,TimeSpan.Zero);
        var noon=SkyCycle.At(city,At(6,21,9));
        Check(noon.Sun.Altitude>60 && noon.Rise<noon.Set && SkyCycle.At(polar,At(6,21,9)).Set==null &&
            SkyCycle.At(polar,At(12,21,9)).Rise==null,"Local sunrise, sunset and polar conditions");
        var cycle=Enumerable.Range(0,31).Select(i=>SkyCycle.At(city,At(1,1,10).AddDays(i))).ToArray();
        Check(cycle.Min(c=>c.Fraction)<.02 && cycle.Max(c=>c.Fraction)>.98 &&
            cycle.Any(c=>Math.Abs(c.Phase-90)<8) && cycle.Any(c=>Math.Abs(c.Phase-270)<8) &&
            cycle.Any(c=>c.Moon.Altitude>0) && cycle.Any(c=>c.Moon.Altitude<0),"Moon phase, quarters, daytime visibility");
        var day=Enumerable.Range(0,145).Select(i=>SkyCycle.At(city,At(12,24,0).AddMinutes(i*10))).ToArray();
        Check(day.Any(s=>s.Sun.Altitude is <0 and >-6) && day.Min(s=>s.Sun.Altitude)<-12 &&
            day.Zip(day.Skip(1),(a,b)=>Math.Abs(a.Sun.Altitude-b.Sun.Altitude)).Max()<3,"Twilight and continuous altitude");
        var night=At(1,1,23);
        Check(!NightVisit.TryStart(dir,night,5,true,()=>0) && !NightVisit.TryStart(dir,night,-30,true,()=>.005)
            && !NightVisit.TryStart(dir,night,-30,false,()=>0) && NightVisit.TryStart(dir,night,-30,true,()=>.004)
            && !NightVisit.TryStart(dir,night.AddHours(2),-30,true,()=>0),"Night probability, reduced motion and midnight guard");
        var prefs=new Preferences { IdleEnabled=false, AutoCollapse=false, HideInFullscreen=false };
        var pending=new TaskCompletionSource<Forecast>();
        bool cancelled=false;
        using (var probe=new WeatherService(dir,(c,ct)=>
        {
            if(c==city) { ct.Register(()=>cancelled=true); return pending.Task; }
            return Task.FromResult(sample with { City=c });
        }))
        {
            probe.Configure(prefs,true);
            prefs.WeatherCity=other;
            probe.Configure(prefs,true);
            pending.SetResult(sample);
            await Task.Delay(200);
            Check(cancelled && probe.Data?.City==other,"Cancellation and late response");
        }
        using (var offline=new WeatherService(dir,(_,_)=>throw new IOException()))
        {
            offline.Configure(prefs,true);
            await Task.Delay(200);
            Check(offline.Data?.City==other,"Offline disk cache");
            await offline.Refresh(false);
            Check(offline.Failed && offline.Data!=null,"Network failure keeps forecast");
        }
        prefs.WeatherCity=city;
        using (var timeout=new WeatherService(dir,(_,_)=>throw new TaskCanceledException()))
        {
            timeout.Configure(prefs,true);
            Check(timeout.Failed && timeout.Data==null,"Timeout without cache");
        }
        if(!live) return;
        var real = await Meteo.Get(city,default);
        other=(await Meteo.Find("Санкт-Петербург",default)).First(c=>c.Id==498817);
        var second=await Meteo.Get(other,default);
        foreach (var f in new[]{real,second})
        {
            Console.WriteLine($"{f.City.Name} {f.City.Local(f.Loaded):dd.MM HH:mm zzz} current={f.Current.Temp} next={f.Compact(f.Loaded)} hours={f.Next(f.Loaded).Length}");
            Check(f.Next(f.Loaded).Length==24 && f.Compact(f.Loaded)!=null && f.Range(f.Loaded).High!=null,"Real Open-Meteo data");
        }
        var store=new PreferencesStore(dir,Errors.Add);
        store.Save(new Preferences { WeatherCity=other, WeatherMotion=false, WeatherAlerts=false });
        var saved=store.Load();
        Check(saved.WeatherCity==other && !saved.WeatherMotion && !saved.WeatherAlerts,"Weather settings persisted");
        var vm = new IslandViewModel { Weather=new(Path.Combine(dir,"live"),(c,_)=>Task.FromResult(c==city ? real : second)) };
        vm.SelectCity = c => {prefs.WeatherCity=c; vm.Weather.Configure(prefs,true);};
        foreach(var tile in prefs.Tiles) tile.Enabled=tile.Id is "weather" or "chat";
        using var manager = new ModuleManager(Catalog.All.Select(t=>new DemoModule(t)),Errors.Add);
        var island = new IslandWindow(vm,prefs,manager);
        island.Start();
        await Task.Delay(600);
        var stage=island.Surface;
        Check(Descendants<TextBlock>(stage).Any(b=>b.Text==Forecast.Degrees(real.Compact(DateTimeOffset.UtcNow))),"Rendered next hour");
        Save(island,"weather-compact");
        vm.State.Toggle(); await Task.Delay(500);
        Save(island,"weather-tile");
        Click(stage,"Погода"); await Task.Delay(600);
        Check(vm.State.Current?.Panel=="weather","Weather opens on click");
        Save(island,"weather-panel");
        var plot=Descendants<WeatherGraph>(stage).Single();
        Check(plot.Inspect(31+630*7.1/23)==real.Next(DateTimeOffset.UtcNow)[7],"Nearest exact forecast point");
        await Task.Delay(130);
        Save(island,"weather-point");
        var sky=Descendants<SkyArt>(stage).Single(s=>s.ActualHeight==160);
        foreach(var hour in new[]{5,9,14,21})
        {
            sky.Update(city,At(12,24,hour),0,false);
            await Task.Delay(100);
            Save(sky,"sky-fixture-"+hour);
        }
        sky.PreviewVisit(5);
        await Task.Delay(100);
        Save(sky,"sky-visit-fixture");
        sky.Update(city,now,real.Current.Code,false);
        Click(stage,"Выбрать город"); await Task.Delay(150);
        var query=Descendants<TextBox>(stage).Single();
        query.Text="Санкт-Петербург";
        Click(stage,"Найти");
        for (int i=0;i<140 && !Descendants<Button>(stage).Any(b=>b.ToolTip?.ToString()?.StartsWith("Санкт-Петербург")==true);i++) await Task.Delay(100);
        Save(island,"weather-search");
        Click(stage,"Санкт-Петербург");
        await Task.Delay(700);
        Save(island,"weather-petersburg");
        Check(Descendants<TextBlock>(stage).Any(t=>t.Text.Contains(other.Name)),"City changed");
        foreach(var display in Desktop.Displays())
        {
            prefs.Monitor=display.Name; prefs.Scale=125;
            island.Apply(prefs); await Task.Delay(600);
            Check(Math.Abs(stage.PointToScreen(new(stage.ActualWidth/2,0)).X-display.Work.Left-display.Work.Width/2d)<2,
                "Weather centered 125% "+display.Name);
        }
        var art=Descendants<SkyArt>(stage).Single(s=>s.ActualHeight==138);
        art.Hover(true);
        Check(!SystemParameters.ClientAreaAnimation || art.Running,"Hover animation started");
        island.SetHidden(true);
        await Task.Delay(100);
        Check(!art.Running,"Hidden timers stopped");
        island.SetHidden(false);
        Click(stage,"Назад"); await Task.Delay(500);
        Check(vm.State.Mode==Mode.Expanded,"Return to horizontal layout");
        island.Close();
    }
}
