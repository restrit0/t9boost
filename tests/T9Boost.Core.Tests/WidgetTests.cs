using T9Boost.Core.Performance;
using T9Boost.Core.Persistence;
using T9Boost.Core.Widgets;

namespace T9Boost.Core.Tests;

public sealed class WidgetTests
{
    // Tamanhos próximos dos reais, em 100%.
    private static readonly WidgetSize[] Sizes =
    [
        new(WidgetKind.Clock, 210, 64), new(WidgetKind.Weekday, 470, 96), new(WidgetKind.Date, 330, 38), new(WidgetKind.Calendar, 268, 262), new(WidgetKind.Weather, 268, 176), new(WidgetKind.Notes, 268, 190),
        new(WidgetKind.Cpu, 124, 148), new(WidgetKind.CpuTemperature, 124, 148), new(WidgetKind.Memory, 124, 148), new(WidgetKind.Gpu, 124, 148), new(WidgetKind.Storage, 268, 120), new(WidgetKind.Network, 268, 84),
        new(WidgetKind.Fans, 268, 120), new(WidgetKind.Media, 268, 92),
    ];

    [Theory]
    [InlineData(1920, 1016, 1)]
    [InlineData(1366, 704, 1)]
    [InlineData(2560, 1376, 1)]
    [InlineData(3840, 2064, 1.5)]
    public void Todos_os_widgets_cabem_sem_sobrepor(int width, int height, double scale)
    {
        WidgetSize[] sizes = [.. Sizes.Select(s => new WidgetSize(s.Kind, (int)(s.Width * scale), (int)(s.Height * scale)))];
        var spots = WidgetPlacement.Arrange(sizes, width, height, scale);
        Assert.Equal(sizes.Length, spots.Count);
        var areas = sizes.Select(s => (s, spots[s.Kind])).ToList();
        foreach (var (s, p) in areas)
        {
            Assert.True(p.X >= 0 && p.Y >= 0 && p.X + s.Width <= width && p.Y + s.Height <= height, $"{s.Kind} fora da tela");
            Assert.DoesNotContain(areas, o => o.s.Kind != s.Kind && p.X < o.Item2.X + o.s.Width && o.Item2.X < p.X + s.Width && p.Y < o.Item2.Y + o.s.Height && o.Item2.Y < p.Y + s.Height);
        }
    }

    [Fact]
    public void Tela_minuscula_mantem_tudo_dentro_dela()
    {
        var spots = WidgetPlacement.Arrange(Sizes, 800, 560);
        Assert.Equal(Sizes.Length, spots.Count);
        Assert.All(Sizes, s => Assert.True(spots[s.Kind].X >= 0 && spots[s.Kind].X + s.Width <= 800 && spots[s.Kind].Y >= 0 && spots[s.Kind].Y + s.Height <= 560));
    }

    [Fact]
    public void Soltar_guarda_o_monitor_e_a_posicao_volta_igual()
    {
        ScreenArea[] screens = [new("A", 0, 0, 1920, 1040, true), new("B", 1920, -200, 4480, 1200, false, 1.25)];
        var dropped = WidgetPlacement.Drop(new(), screens, 2500, 300, 300, 200);
        Assert.Equal("B", dropped.Monitor);
        var (x, y) = WidgetPlacement.Resolve(dropped, screens[1], 300, 200);
        Assert.InRange(x, 2499, 2501);
        Assert.InRange(y, 299, 301);
        // Solto para fora da tela, encosta na borda.
        Assert.Equal((0, 840), WidgetPlacement.Resolve(WidgetPlacement.Drop(new(), screens, -100, 1000, 300, 200), screens[0], 300, 200));
    }

    [Fact]
    public void Valores_fora_dos_limites_voltam_para_dentro()
    {
        var s = new WidgetSettings { Scale = 9000, TextSize = 1, Opacity = 0, Border = 99, Radius = -4, X = double.NaN, Y = 7, Color = "red", Accent = "#12G456", Font = null!, Width = 1 }.Normalize();
        Assert.Equal((300, 70, 20, 3, 0, 0.0, 1.0, "", "", "", 160), (s.Scale, s.TextSize, s.Opacity, s.Border, s.Radius, s.X, s.Y, s.Color, s.Accent, s.Font, s.Width));
        Assert.Equal("#2B8CFF", new WidgetSettings { Color = "#2B8CFF" }.Normalize().Color);
    }

    [Fact]
    public void Preferencias_sao_guardadas_por_widget_e_voltam_ao_padrao()
    {
        using var box = new Sandbox();
        var file = Path.Combine(box.Root, "t9.db");
        var store = new SettingsStore(new Database(file));
        Assert.False(store.Current.Desktop.Enabled);
        store.Update(s => s with { Desktop = s.Desktop.With(WidgetKind.Notes, w => w with { Enabled = true, Font = "Georgia", Locked = true }) with { City = new("Campinas", "São Paulo, Brasil", -22.9, -47.06) } });
        var read = new SettingsStore(new Database(file)).Current.Desktop;
        Assert.Equal((true, "Georgia", true, 100), (read.Of(WidgetKind.Notes).Enabled, read.Of(WidgetKind.Notes).Font, read.Of(WidgetKind.Notes).Locked, read.Of(WidgetKind.Notes).Opacity));
        Assert.Equal("Campinas", read.City!.Name);
        Assert.Equal(DesktopSettings.Default(WidgetKind.Clock), read.Of(WidgetKind.Clock));
        Assert.Equal(DesktopSettings.Default(WidgetKind.Notes), read.With(WidgetKind.Notes, _ => DesktopSettings.Default(WidgetKind.Notes)).Of(WidgetKind.Notes));
        Assert.Equal(DesktopSettings.Default(WidgetKind.Fans), new DesktopSettings { Items = new Dictionary<string, WidgetSettings> { ["Desconhecido"] = new() } }.Of(WidgetKind.Fans));
    }

    [Fact]
    public void Previsao_e_lida_no_formato_do_servico()
    {
        const string json = """
            {"latitude":-22.875,"current":{"time":"2026-12-26T09:00","temperature_2m":24.6,"apparent_temperature":26.1,"relative_humidity_2m":71,"weather_code":80,"is_day":1,"wind_speed_10m":7.9},
             "daily":{"time":["2026-12-26","2026-12-27","2026-12-28"],"weather_code":[80,95,null],"temperature_2m_max":[29.4,27.0,26.0],"temperature_2m_min":[19.2,18.8,18.0],"precipitation_probability_max":[62,null,10]}}
            """;
        var now = new DateTime(2026, 12, 26, 12, 0, 0, DateTimeKind.Utc);
        var report = OpenMeteo.ParseForecast(json, now)!;
        Assert.Equal((24.6, 26.1, 71, 80, true), (report.Temperature, report.FeelsLike, report.Humidity, report.Code, report.IsDay));
        Assert.Equal(2, report.Days.Count); // Um dia sem condição informada não é inventado.
        Assert.Equal((62, null), (report.Days[0].RainChance, report.Days[1].RainChance));
        Assert.Equal((WeatherSky.Storm, "Tempestade"), OpenMeteo.Describe(report.Days[1].Code));
        var cache = new WeatherCache(new("Campinas", "São Paulo", -22.9, -47.06), report);
        Assert.Equal(cache.City, OpenMeteo.Deserialize(OpenMeteo.Serialize(cache))!.City);
        Assert.Equal(report.TakenUtc, OpenMeteo.Deserialize(OpenMeteo.Serialize(cache))!.Report.TakenUtc);
        Assert.Null(OpenMeteo.ParseForecast("{\"current\":{\"weather_code\":1}}", now));
        Assert.Null(OpenMeteo.ParseForecast("{\"error\":true}", now));
        Assert.Null(OpenMeteo.Deserialize("{}"));
        Assert.Null(OpenMeteo.Deserialize("x"));
    }

    [Fact]
    public void Busca_de_cidade_so_envia_o_nome_digitado()
    {
        Assert.Equal("?name=S%C3%A3o%20Jos%C3%A9%20%26%20x%3D1&count=6&language=pt&format=json", OpenMeteo.Search(" São José & x=1 ").Query);
        Assert.StartsWith("?latitude=-22.9&longitude=-47.06&", OpenMeteo.Forecast(new("Campinas", "", -22.9, -47.06)).Query, StringComparison.Ordinal);
        var cities = OpenMeteo.ParseCities("""{"results":[{"name":"Campinas","latitude":-22.9,"longitude":-47.06,"admin1":"São Paulo","country":"Brasil"},{"name":"Sem lugar"}]}""");
        Assert.Equal(new("Campinas", "São Paulo, Brasil", -22.9, -47.06), Assert.Single(cities));
        Assert.Empty(OpenMeteo.ParseCities("{\"generationtime_ms\":0.5}"));
    }

    [Fact]
    public void Calendario_comeca_no_domingo()
    {
        var december = MonthGrid.Build(2026, 12); // 1º de dezembro de 2026 é uma terça-feira.
        Assert.Equal([0, 0, 1, 2, 3, 4, 5], december[0]);
        Assert.Equal(31, december.SelectMany(w => w).Max());
        Assert.Equal(4, MonthGrid.Build(2026, 2).Count);
        Assert.Equal(29, MonthGrid.Build(2028, 2).SelectMany(w => w).Max());
    }

    [Fact]
    public void Velocidade_da_rede_precisa_de_duas_leituras_da_mesma_rede()
    {
        var meter = new RateMeter();
        var now = DateTime.UtcNow;
        Assert.Null(meter.Update(1000, 500, now));
        Assert.Equal((500, 50), meter.Update(2000, 600, now.AddSeconds(2)));
        Assert.Null(meter.Update(10, 10, now.AddSeconds(4)));
        Assert.Null(meter.Update(5000, 5000, now.AddHours(1))); // Voltou da suspensão.
    }

    [Fact]
    public void Relogio_acorda_na_virada_do_minuto()
    {
        Assert.Equal(TimeSpan.FromMilliseconds(15_020), WidgetPace.UntilNextMinute(new(2026, 12, 26, 9, 30, 45)));
        Assert.True(WidgetPace.Sensors(true) > WidgetPace.Sensors(false));
    }

    [Fact]
    public void Duas_aberturas_que_nao_terminaram_desligam_os_widgets_uma_vez()
    {
        using var box = new Sandbox();
        var guard = new WidgetStartGuard(Path.Combine(box.Root, "widgets"));
        Assert.True(guard.Begin());
        guard.Settle();
        Assert.True(guard.Begin());
        Assert.True(guard.Begin());
        Assert.False(guard.Begin());
        Assert.True(guard.Begin());
    }
}
