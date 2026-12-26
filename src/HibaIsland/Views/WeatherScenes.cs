using System.Threading;
using System.Windows.Input;

namespace HibaIsland.Views;

internal sealed partial class Scenes
{
    private Notice? _lastWeather;
    internal double WeatherScale { get; set; } = 1;
    private static SolidColorBrush Paint(string hex) => new(Palette.ColorOf(hex));
    private static TextBlock WeatherText(string value,double size,bool strong=false,double width=0)
    {
        var t = Text(value,size,"Ink",strong);
        t.Foreground = strong ? Brushes.AliceBlue : Paint("#D4E5F0");
        if (width > 0) { t.Width=width; t.TextTrimming=TextTrimming.CharacterEllipsis; }
        return t;
    }

    private static void WatchWeather(FrameworkElement host,WeatherService service,Action refresh)
    {
        host.Loaded += (_,_) => { service.Changed += refresh; refresh(); };
        host.Unloaded += (_,_) => service.Changed -= refresh;
    }

    private FrameworkElement WeatherHero(WeatherService service,double w,double h,bool large)
    {
        var art = new SkyArt(false) { Width=w, Height=h };
        double space = w*(large ? .61 : .58);
        var city = WeatherText("",large ? 14 : 11,false,space);
        var degrees = WeatherText("",large ? 40 : h>100 ? 34 : 24,true,space);
        var state = WeatherText("",large ? 16 : 11,true,space);
        var range = WeatherText("",13);
        var copy = large ? Col(0,city,degrees,state,range) : Col(0,city,degrees,state);
        copy.HorizontalAlignment = HorizontalAlignment.Left;
        copy.Margin = new(large ? 22 : 14,0,0,0);
        var grid = new Grid { Width=w, Height=h, Children={art,copy} };
        grid.MouseEnter += (_,_) => art.Hover(true);
        grid.MouseLeave += (_,_) => art.Hover(false);
        WatchWeather(grid,service,() =>
        {
            var data = service.Data;
            var now = service.Now;
            var stale = data != null && !data.Fresh(now);
            city.Text = large ? stale ? "Последний прогноз" : "Сейчас" : service.City.Name;
            degrees.Text = data?.Current.Temp is double t ? Forecast.Degrees(t) : "—";
            state.Text = data?.Current.Condition ?? (service.Loading ? "Загрузка…" : "Нет данных");
            if (!large && stale) state.Text = "Устарело";
            if (!large && state.Text == "Переменная облачность") state.Text = "Облачно";
            var extremes = data?.Range(now);
            range.Text = data == null ? "" : $"Ощущается {Forecast.Degrees(data.Feels)}      ↑ {Forecast.Degrees(extremes?.High)}      ↓ {Forecast.Degrees(extremes?.Low)}";
            art.Update(service.City,now,data?.Current.Code,vm.WeatherMotion);
        });
        return grid;
    }

    private FrameworkElement WeatherTile(Tile tile,int w,bool tall,WeatherService service)
    {
        var hero = WeatherHero(service,w,tall ? 156 : 74,false);
        return Button(hero,"Погода",()=>vm.Events.Post(Notice.For(tile)),null);
    }

    private Scene WeatherPanel(WeatherService service)
    {
        var back = Button(WeatherText("‹  Назад",14),"Назад",vm.State.Dismiss,null);
        var city = WeatherText("",16,true,280);
        city.TextAlignment = TextAlignment.Center;
        var picker = CityPicker(service);
        picker.VerticalAlignment = VerticalAlignment.Top;
        var choose = Button(city,"Выбрать город",()=>picker.Visibility =
            picker.IsVisible ? Visibility.Collapsed : Visibility.Visible,null);
        var freshness = WeatherText("",11);
        var refresh = Button(freshness,"Обновить прогноз",async ()=>await service.Refresh(false),null);
        var header = Ends(back,refresh);
        header.Children.Add(Center(choose));
        header.Height = 34;
        header.Width = 674;
        var graph = new WeatherGraph();
        Border Panel(FrameworkElement child,double w,double h)
        {
            var box = Box(child,w,h,"Tile",18);
            box.Background = Paint("#243544");
            return box;
        }
        var chance = WeatherText("",18,true);
        var rain = WeatherText("",13);
        var precip = Panel(Col(3,WeatherText("Осадки",14,true),chance,rain),341,94);
        precip.Padding = new(17,0,0,0);
        var mark = Box(Center(WeatherText("Я",25,true)),46,46,"Tile",13);
        mark.Background = Paint("#994837");
        var link = Button(Center(Row(13,mark,Col(3,WeatherText("Яндекс Погода",16,true),
            WeatherText("Подробный прогноз",12)),WeatherText("    ↗",22,true))),"Яндекс Погода",async () =>
        {
            try { if (await Windows.System.Launcher.LaunchUriAsync(new Uri(service.City.Yandex))) return; }
            catch (Exception) { }
            freshness.Text="Не удалось открыть сайт";
        },null);
        link.Width=341; link.Height=94; link.Background=Paint("#2D404F");
        var sky = new SkyArt(true) { Width=692,Height=160,AllowVisit=!ReferenceEquals(vm.State.Current,_lastWeather) };
        _lastWeather=vm.State.Current;
        var sun = WeatherText("",16,true);
        var set = WeatherText("",16,true);
        var countdown = WeatherText("",12);
        var clock = WeatherText("",13);
        var skyHeader = Ends(WeatherText("Солнце и луна",14,true),clock);
        skyHeader.VerticalAlignment=VerticalAlignment.Top;
        skyHeader.Margin=new(17,9,17,0);
        var footer = Ends(Col(0,WeatherText("Восход",11),sun),Col(0,WeatherText("Закат",11),set));
        footer.Children.Add(Center(countdown));
        footer.VerticalAlignment=VerticalAlignment.Bottom;
        footer.Margin=new(17,0,17,9);
        var landscape = new Grid { Children={sky,skyHeader,footer} };
        var body = Col(9,WeatherHero(service,692,138,true),Panel(graph,692,148),Row(10,precip,link),landscape);
        var stack = Col(5,Center(header),new Grid { Children={body,picker} });
        var root = Box(Center(stack),720,630,"Editor",28);
        root.Background = Paint("#172530");
        root.BorderBrush=Paint("#456073"); root.BorderThickness=new(1);
        WatchWeather(root,service,() =>
        {
            var place = service.City;
            var now = service.Now;
            var data = service.Data;
            city.Text=place.Name+"  ﹀";
            choose.ToolTip=place.Name+"  "+place.Region;
            var stamp = data == null ? "" : place.Local(data.Loaded).ToString("HH:mm");
            freshness.Text = (service.Loading ? "Обновление…" : data == null ? "Нет данных" :
                !data.Fresh(now) ? "Устарело "+stamp : service.Failed ? "Кэш "+stamp : "● "+stamp)+"  ·  Open-Meteo";
            freshness.Foreground = data?.Fresh(now)==true && !service.Failed ? Paint("#A6E5CB") : Paint("#FFD499");
            graph.Update(place,data?.Next(now) ?? []);
            var info = data?.Rain(now);
            chance.Text = info?.Window ?? "Нет данных";
            rain.Text = info?.Summary ?? "";
            sky.Update(place,now,data?.Current.Code,vm.WeatherMotion);
            var positions = sky.Snapshot!;
            clock.Text = place.Local(now).ToString("HH:mm");
            sun.Text = positions.Rise?.ToString("HH:mm") ?? "—";
            set.Text = positions.Set?.ToString("HH:mm") ?? "—";
            countdown.Text = positions.Caption;
            landscape.ToolTip = positions.MoonCaption;
        });
        return new(new Viewbox { Child=root },720*WeatherScale,630*WeatherScale,28*WeatherScale);
    }

    private FrameworkElement CityPicker(WeatherService service)
    {
        var query = new TextBox { Width=440, Height=37, MaxLength=96, Padding=new(10,6,6,4),
            Foreground=Brushes.White, Background=Paint("#30495D"), FontSize=15 };
        var results = new StackPanel();
        query.ToolTip="Введите город и нажмите Enter";
        var note = WeatherText("Введите город  ·  Open-Meteo / GeoNames",13);
        CancellationTokenSource? active=null;
        async void Find()
        {
            active?.Cancel();
            results.Children.Clear();
            if (query.Text.Trim().Length < 2) { note.Text="Введите хотя бы две буквы"; return; }
            using var request = new CancellationTokenSource();
            active=request;
            note.Text="Поиск…";
            try
            {
                var cities = await Meteo.Find(query.Text,request.Token);
                if (request.IsCancellationRequested) return;
                note.Text = cities.Length == 0 ? "Ничего не найдено" : "Выберите город  ·  Open-Meteo / GeoNames";
                foreach (var place in cities)
                {
                    var label = place.Name+"   ·   "+place.Region;
                    var row = Button(WeatherText(label,14,false,575),label,() =>
                    {
                        try { vm.SelectCity?.Invoke(place); Hide(); }
                        catch (Exception) { note.Text="Не удалось сохранить город"; }
                    },"Inset");
                    row.Height=39; row.Margin=new(0,2,0,2);
                    results.Children.Add(row);
                }
            }
            catch (Exception) { if (!request.IsCancellationRequested) note.Text="Поиск недоступен. Повторите позже."; }
            finally { if (active == request) active = null; }
        }
        Border picker = null!;
        var search = Button(Center(WeatherText("Найти",14,true)),"Найти",Find,"Tile");
        search.Width=142; search.Height=37;
        picker = Box(Center(Col(12,Row(12,query,search),note,Scroll(600,390,results))),692,567,"Editor",18);
        void Hide() => picker.Visibility=Visibility.Collapsed;
        picker.Background=Paint("#203140");
        picker.Visibility=Visibility.Collapsed;
        picker.IsVisibleChanged += (_,_) => { if (!picker.IsVisible) active?.Cancel(); };
        query.KeyDown += (_,e)=> { if(e.Key==Key.Enter) { e.Handled=true; Find(); } };
        return picker;
    }
}
