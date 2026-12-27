using T9Boost.Core.Common;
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
        Assert.Empty(report.Hours); // A resposta não trouxe as horas.
        Assert.Equal(cache.City, OpenMeteo.Deserialize(OpenMeteo.Serialize(cache))!.City);
        Assert.Equal(report.TakenUtc, OpenMeteo.Deserialize(OpenMeteo.Serialize(cache))!.Report.TakenUtc);
        Assert.Null(OpenMeteo.ParseForecast("{\"current\":{\"weather_code\":1}}", now));
        Assert.Null(OpenMeteo.ParseForecast("{\"error\":true}", now));
        Assert.Null(OpenMeteo.Deserialize("{}"));
        Assert.Null(OpenMeteo.Deserialize("x"));
    }

    private const string Hourly = """
        {"utc_offset_seconds":-10800,"current":{"temperature_2m":26,"weather_code":2,"is_day":1},
         "hourly":{"time":["2026-12-27T17:00","2026-12-27T18:00","2026-12-27T19:00","2026-12-27T20:00"],"temperature_2m":[26,25.4,null,24.2],"weather_code":[2,2,3,CODE],"precipitation_probability":[12,null,13,RAIN],"is_day":[1,1,0,0]}}
        """;

    [Fact]
    public void As_proximas_horas_seguem_o_relogio_da_cidade()
    {
        var now = new DateTime(2026, 12, 27, 20, 41, 0, DateTimeKind.Utc); // 17:41 em Brasília.
        var report = OpenMeteo.ParseForecast(Hourly.Replace("CODE", "3", StringComparison.Ordinal).Replace("RAIN", "10", StringComparison.Ordinal), now)!;
        Assert.Equal(new DateTime(2026, 12, 27, 20, 0, 0, DateTimeKind.Utc), report.Hours[0].Utc);
        // A hora que já começou sai, e a que veio sem temperatura não é inventada.
        Assert.Equal([(18, 25.4, (int?)null, true), (20, 24.2, 10, false)], WeatherOutlook.Next(report, now, 5).Select(h => (h.Hour, h.Temperature, h.RainChance, h.IsDay)));
        Assert.Null(WeatherOutlook.Notice(report, now));
        Assert.Equal(report.Hours, OpenMeteo.Deserialize(OpenMeteo.Serialize(new(new("Osasco", "", 0, 0), report)))!.Report.Hours);
        Assert.Contains("&forecast_hours=24&", OpenMeteo.Forecast(new("Osasco", "", 0, 0)).Query, StringComparison.Ordinal);
        Assert.Null(OpenMeteo.Deserialize("""{"City":{"Name":"Osasco","Region":"","Latitude":0,"Longitude":0},"Report":{"Temperature":20,"Code":1,"Days":[]}}""")); // Gravada antes das horas.
    }

    [Theory]
    [InlineData("95", "90", 26, "Tempestade às 20h")]
    [InlineData("61", "70", 26, "Chuva às 20h")]
    [InlineData("61", "59", 26, null)]
    [InlineData("3", "10", 35.2, "Calor forte, até 35°")]
    public void O_aviso_da_previsao_so_aparece_quando_ha_motivo(string code, string rain, double degrees, string? expected)
    {
        var now = new DateTime(2026, 12, 27, 20, 41, 0, DateTimeKind.Utc);
        var report = OpenMeteo.ParseForecast(Hourly.Replace("CODE", code, StringComparison.Ordinal).Replace("RAIN", rain, StringComparison.Ordinal), now)! with { Temperature = degrees };
        Assert.Equal(expected, WeatherOutlook.Notice(report, now)?.Text);
        Assert.NotEqual(true, WeatherOutlook.Notice(report, now)?.IsAlert); // Uma conta nossa nunca é apresentada como alerta oficial.
    }

    [Fact]
    public void O_ceu_e_pintado_por_inteiro_e_as_camadas_emendam()
    {
        const int width = 96, height = 60;
        foreach (var sky in Enum.GetValues<WeatherSky>())
            foreach (var isDay in new[] { true, false })
            {
                var back = SkyPainter.Backdrop(width, height, sky, isDay);
                Assert.True(back.Where((_, i) => i % 4 == 3).All(a => a == 255));
                foreach (var layer in new[] { SkyPainter.Clouds(width, height, sky, isDay), SkyPainter.Falling(width, height, sky) })
                    for (var i = 0; i < layer.Length; i += 4) Assert.True(Math.Max(layer[i], Math.Max(layer[i + 1], layer[i + 2])) <= layer[i + 3]);
                var clouds = SkyPainter.Clouds(width, height, sky, isDay);
                Assert.Equal(SkyPainter.HasClouds(sky), clouds.Any(b => b != 0));
                // A emenda não salta mais do que dois pontos vizinhos quaisquer.
                int Step(int a, int b) => Enumerable.Range(0, height).Sum(y => Math.Abs(clouds[(((y * width) + a) * 4) + 3] - clouds[(((y * width) + b) * 4) + 3]));
                Assert.True(Step(width - 1, 0) <= Enumerable.Range(0, width - 1).Max(x => Step(x, x + 1)) + height, $"{sky}");
                Assert.Equal(SkyPainter.Falls(sky), SkyPainter.Falling(width, height, sky).Any(b => b != 0));
            }

        // O sol não estoura a conta da cor.
        var clear = SkyPainter.Backdrop(width, height, WeatherSky.Clear, true);
        var sun = (((int)(height * 0.16) * width) + (int)(width * 0.86)) * 4;
        Assert.True(clear[sun] > 200 && clear[sun + 1] > 220 && clear[sun + 2] > 230);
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

    [Theory]
    [InlineData(-23.5614, -46.6559, "São Paulo", "São Paulo")] // Avenida Paulista
    [InlineData(-23.4356, -46.4731, "Guarulhos", "São Paulo")] // Aeroporto de Guarulhos
    [InlineData(-22.9519, -43.2105, "Rio de Janeiro", "Rio de Janeiro")] // Cristo Redentor
    [InlineData(-3.1303, -60.0234, "Manaus", "Amazonas")] // Teatro Amazonas
    public void O_ponto_vira_a_cidade_e_a_posicao_exata_fica_no_computador(double latitude, double longitude, string name, string region)
    {
        var city = CityIndex.Nearest(latitude, longitude);
        Assert.Equal((name, region), (city.Name, city.Region));
        Assert.NotEqual((latitude, longitude), (city.Latitude, city.Longitude));
        Assert.Equal(city, CityIndex.Nearest(latitude + 0.0004, longitude)); // Andar um quarteirão não troca de cidade.
    }

    [Fact]
    public void Longe_de_todas_as_cidades_nenhum_nome_e_inventado()
    {
        var sea = CityIndex.Nearest(-30.1234, -20.5678);
        Assert.Equal(("Perto de você", "", -30.1, -20.6), (sea.Name, sea.Region, sea.Latitude, sea.Longitude));
    }

    [Fact]
    public void Uma_cidade_escolhida_a_mao_nunca_e_trocada_sozinha()
    {
        WeatherCity chosen = new("Campinas", "São Paulo", -22.9, -47.06), found = new("Osasco", "São Paulo", -23.53, -46.79), next = new("Santos", "São Paulo", -23.96, -46.33);
        var older = new DesktopSettings { City = chosen }; // Gravado por uma versão sem o reconhecimento.
        Assert.Equal(chosen, older.Recognize(found).City);
        var automatic = new DesktopSettings().Recognize(found);
        Assert.Equal((found, true), (automatic.City, automatic.IsCityFound));
        Assert.Equal(next, automatic.Recognize(next).City);
        Assert.Equal(chosen, automatic.Choose(chosen).Recognize(next).City);
        Assert.Null(automatic.Choose(null).Recognize(next).City); // Quem mandou esquecer não é localizado de novo.
    }

    [Fact]
    public void A_curva_do_movimento_comeca_e_termina_no_lugar_e_nunca_volta()
    {
        foreach (var curve in new[] { Curve.Arrive, Curve.Appear, Curve.Depart, new Curve(0, 0, 1, 1) })
        {
            Assert.Equal((0.0, 1.0), (curve.At(0), curve.At(1)));
            var path = Enumerable.Range(0, 101).Select(i => curve.At(i / 100.0)).ToList();
            Assert.All(path.Zip(path.Skip(1)), p => Assert.True(p.Second >= p.First - 1e-6));
        }

        Assert.Equal(0.3, new Curve(0, 0, 1, 1).At(0.3), 3);
        Assert.True(Curve.Arrive.At(0.3) > 0.8 && Curve.Depart.At(0.3) < 0.2);
    }
}
