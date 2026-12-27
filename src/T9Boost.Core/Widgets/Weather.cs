using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace T9Boost.Core.Widgets;

public enum WeatherSky
{
    Clear,
    PartlyCloudy,
    Cloudy,
    Fog,
    Rain,
    Snow,
    Storm,
}

public sealed record WeatherDay(DateOnly Date, int Code, double Maximum, double Minimum, int? RainChance);

/// <param name="Hour">Hora cheia no relógio da cidade.</param>
public sealed record WeatherHour(DateTime Utc, int Hour, int Code, double Temperature, int? RainChance, bool IsDay);

public sealed record WeatherReport(DateTime TakenUtc, double Temperature, double? FeelsLike, int? Humidity, double? Wind, int Code, bool IsDay, IReadOnlyList<WeatherDay> Days, IReadOnlyList<WeatherHour> Hours);

/// <summary>Um aviso curto. Os do Windows vêm como ele escreveu; os outros são conta simples sobre a previsão, e nunca se passam por alerta oficial.</summary>
public sealed record WeatherNotice(string Text, bool IsAlert);

/// <summary>O que mostrar das próximas horas.</summary>
public static class WeatherOutlook
{
    private const int RainFrom = 60;
    private const double HotFrom = 35, ColdFrom = 5;

    /// <summary>As horas cheias depois de agora.</summary>
    public static IReadOnlyList<WeatherHour> Next(WeatherReport report, DateTime nowUtc, int count) => [.. report.Hours.Where(h => h.Utc > nowUtc).Take(count)];

    /// <summary>O mais importante das próximas 12 horas, ou nulo em um dia comum.</summary>
    public static WeatherNotice? Notice(WeatherReport report, DateTime nowUtc)
    {
        var next = Next(report, nowUtc, 12);
        if (next.FirstOrDefault(h => OpenMeteo.Describe(h.Code).Sky == WeatherSky.Storm) is { } storm) return new($"Tempestade às {storm.Hour}h", false);
        if (next.Append(new(nowUtc, 0, report.Code, report.Temperature, null, true)).Max(h => h.Temperature) is >= HotFrom and var high) return new($"Calor forte, até {high:0}°", false);
        if (next.FirstOrDefault(h => h.RainChance >= RainFrom) is { } rain) return new($"Chuva às {rain.Hour}h", false);
        return next.Count > 0 && next.Min(h => h.Temperature) is <= ColdFrom and var low ? new($"Frio forte, até {low:0}°", false) : null;
    }
}

/// <summary>A previsão guardada em disco vale só para a cidade em que foi obtida.</summary>
public sealed record WeatherCache(WeatherCity City, WeatherReport Report);

/// <summary>
/// Pedidos e respostas do Open-Meteo, gratuito e sem cadastro. O endereço é montado só com a cidade escolhida; nada do computador é enviado.
/// </summary>
public static class OpenMeteo
{
    public const string Credit = "Dados: Open-Meteo.com";
    private const int ForecastDays = 4, ForecastHours = 24;

    public static Uri Search(string city) => new($"https://geocoding-api.open-meteo.com/v1/search?name={Uri.EscapeDataString(city.Trim())}&count=6&language=pt&format=json");

    public static Uri Forecast(WeatherCity city) => new(FormattableString.Invariant(
        $"https://api.open-meteo.com/v1/forecast?latitude={city.Latitude:0.####}&longitude={city.Longitude:0.####}&current=temperature_2m,apparent_temperature,relative_humidity_2m,weather_code,is_day,wind_speed_10m&daily=weather_code,temperature_2m_max,temperature_2m_min,precipitation_probability_max&hourly=temperature_2m,weather_code,precipitation_probability,is_day&forecast_hours={ForecastHours}&timezone=auto&forecast_days={ForecastDays}"));

    public static IReadOnlyList<WeatherCity> ParseCities(string json)
    {
        using var document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array) return [];
        return [.. results.EnumerateArray().Where(r => Text(r, "name") is not null && Number(r, "latitude") is not null && Number(r, "longitude") is not null)
            .Select(r => new WeatherCity(Text(r, "name")!, string.Join(", ", new[] { Text(r, "admin1"), Text(r, "country") }.Where(t => t is not null)), Number(r, "latitude")!.Value, Number(r, "longitude")!.Value))];
    }

    /// <summary>Nulo quando falta a temperatura ou a condição: nada é completado por conta própria.</summary>
    public static WeatherReport? ParseForecast(string json, DateTime takenUtc)
    {
        using var document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty("current", out var now) || Number(now, "temperature_2m") is not { } temperature || Number(now, "weather_code") is not { } code) return null;
        var days = new List<WeatherDay>();
        if (document.RootElement.TryGetProperty("daily", out var daily) && daily.TryGetProperty("time", out var dates))
        {
            for (var i = 0; i < dates.GetArrayLength(); i++)
                if (DateOnly.TryParseExact(dates[i].GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) && At(daily, "weather_code", i) is { } sky && At(daily, "temperature_2m_max", i) is { } high && At(daily, "temperature_2m_min", i) is { } low)
                    days.Add(new(date, (int)sky, high, low, (int?)At(daily, "precipitation_probability_max", i)));
        }

        // As horas vêm no relógio da cidade, com a diferença para o horário universal ao lado. Sem ela, não dá para saber quais já passaram.
        var hours = new List<WeatherHour>();
        if (Number(document.RootElement, "utc_offset_seconds") is { } offset && document.RootElement.TryGetProperty("hourly", out var hourly) && hourly.TryGetProperty("time", out var times))
        {
            for (var i = 0; i < times.GetArrayLength(); i++)
                if (DateTime.TryParseExact(times[i].GetString(), "yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var local) && At(hourly, "weather_code", i) is { } sky && At(hourly, "temperature_2m", i) is { } degrees)
                    hours.Add(new(DateTime.SpecifyKind(local.AddSeconds(-offset), DateTimeKind.Utc), local.Hour, (int)sky, degrees, (int?)At(hourly, "precipitation_probability", i), At(hourly, "is_day", i) != 0));
        }

        return new(takenUtc, temperature, Number(now, "apparent_temperature"), (int?)Number(now, "relative_humidity_2m"), Number(now, "wind_speed_10m"), (int)code, Number(now, "is_day") != 0, days, hours);

        static double? At(JsonElement list, string name, int index) => list.TryGetProperty(name, out var values) && values.ValueKind == JsonValueKind.Array && index < values.GetArrayLength() && values[index].ValueKind == JsonValueKind.Number ? values[index].GetDouble() : null;
    }

    /// <summary>Tabela de códigos da Organização Meteorológica Mundial usada pelo Open-Meteo.</summary>
    public static (WeatherSky Sky, string Text) Describe(int code) => code switch
    {
        0 => (WeatherSky.Clear, "Céu limpo"),
        1 => (WeatherSky.Clear, "Quase limpo"),
        2 => (WeatherSky.PartlyCloudy, "Parcialmente nublado"),
        3 => (WeatherSky.Cloudy, "Nublado"),
        45 or 48 => (WeatherSky.Fog, "Neblina"),
        51 or 53 or 55 => (WeatherSky.Rain, "Garoa"),
        56 or 57 or 66 or 67 => (WeatherSky.Rain, "Chuva congelante"),
        61 or 80 => (WeatherSky.Rain, "Chuva fraca"),
        63 or 81 => (WeatherSky.Rain, "Chuva"),
        65 or 82 => (WeatherSky.Rain, "Chuva forte"),
        71 or 73 or 75 or 77 or 85 or 86 => (WeatherSky.Snow, "Neve"),
        95 or 96 or 99 => (WeatherSky.Storm, "Tempestade"),
        _ => (WeatherSky.Cloudy, "Sem descrição"),
    };

    public static string Serialize(WeatherCache cache) => JsonSerializer.Serialize(cache, WeatherJson.Default.WeatherCache);

    /// <summary>Uma previsão gravada por uma versão sem as horas é pedida de novo.</summary>
    public static WeatherCache? Deserialize(string json)
    {
        try
        {
            return JsonSerializer.Deserialize(json, WeatherJson.Default.WeatherCache) is { City: not null, Report: { Days: not null, Hours: not null } } cache ? cache : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Text(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;
    private static double? Number(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
}

[JsonSerializable(typeof(WeatherCache))]
internal sealed partial class WeatherJson : JsonSerializerContext;

public static class MonthGrid
{
    /// <summary>Semanas do mês, de domingo a sábado, com zero nos espaços vazios.</summary>
    public static IReadOnlyList<int[]> Build(int year, int month)
    {
        var first = (int)new DateOnly(year, month, 1).DayOfWeek;
        var days = DateTime.DaysInMonth(year, month);
        return [.. Enumerable.Range(0, (first + days + 6) / 7).Select(w => Enumerable.Range(0, 7).Select(d => (w * 7) + d - first + 1).Select(n => n >= 1 && n <= days ? n : 0).ToArray())];
    }
}

/// <summary>Velocidade a partir de contadores acumulados. A primeira leitura, ou uma troca de rede, não produz número.</summary>
public sealed class RateMeter
{
    private (long Received, long Sent, DateTime At)? _last;

    public (double Down, double Up)? Update(long received, long sent, DateTime nowUtc)
    {
        var last = _last;
        _last = (received, sent, nowUtc);
        if (last is not { } p || (nowUtc - p.At).TotalSeconds is not (> 0.2 and < 60) || received < p.Received || sent < p.Sent) return null;
        var seconds = (nowUtc - p.At).TotalSeconds;
        return ((received - p.Received) / seconds, (sent - p.Sent) / seconds);
    }

    public void Reset() => _last = null;
}
