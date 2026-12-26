using System.IO;
using System.Net.Http;
using T9Boost.Core.Common;
using T9Boost.Core.Widgets;

namespace T9Boost.App.Services;

/// <summary>
/// Previsão do Open-Meteo, consultada só depois que o usuário escolhe uma cidade e enquanto o widget está à vista. A última resposta fica
/// em disco: reabrir o T9Boost não consulta de novo antes da hora, e sem internet a última previsão continua, com o horário dela.
/// </summary>
public sealed class WeatherService(AppPaths paths) : IDisposable
{
    private const int MaximumAnswer = 256 * 1024;
    private static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(5);
    private readonly string _file = Path.Combine(paths.DataDirectory, "previsao.json");
    private readonly Lazy<HttpClient> _http = new(() =>
    {
        var client = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(10), PooledConnectionIdleTimeout = TimeSpan.FromSeconds(30) }) { Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = MaximumAnswer };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("T9Boost");
        return client;
    });

    private WeatherCache? _cache;
    private WeatherCity? _attempted;
    private DateTime _nextAttemptUtc;
    private bool _loaded;

    public bool HasFailed { get; private set; }

    public async Task<IReadOnlyList<WeatherCity>> SearchAsync(string city, CancellationToken cancellation) =>
        OpenMeteo.ParseCities(await _http.Value.GetStringAsync(OpenMeteo.Search(city), cancellation).ConfigureAwait(false));

    /// <summary>Última previsão da cidade; consulta o serviço apenas se ela já passou do prazo.</summary>
    public async Task<WeatherReport?> GetAsync(WeatherCity city, TimeSpan validity, CancellationToken cancellation)
    {
        if (!_loaded)
        {
            _loaded = true;
            _cache = Load();
        }

        var now = DateTime.UtcNow;
        var saved = _cache?.City == city ? _cache.Report : null;
        if (saved is not null && now - saved.TakenUtc is var age && age >= TimeSpan.Zero && age < validity) return saved;
        if (city == _attempted && now < _nextAttemptUtc) return saved;
        (_attempted, _nextAttemptUtc) = (city, now + RetryAfter);
        try
        {
            var report = OpenMeteo.ParseForecast(await _http.Value.GetStringAsync(OpenMeteo.Forecast(city), cancellation).ConfigureAwait(false), now);
            HasFailed = report is null;
            if (report is null) return saved;
            _cache = new(city, report);
            var temporary = _file + ".novo";
            await File.WriteAllTextAsync(temporary, OpenMeteo.Serialize(_cache), cancellation).ConfigureAwait(false);
            File.Move(temporary, _file, overwrite: true);
            return report;
        }
        catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException or System.Text.Json.JsonException || (e is TaskCanceledException && !cancellation.IsCancellationRequested))
        {
            LocalLog.Info($"Previsão do tempo indisponível: {e.GetType().Name}."); // Sem a cidade no registro.
            HasFailed = saved is null;
            return saved;
        }
    }

    public void Dispose()
    {
        if (_http.IsValueCreated) _http.Value.Dispose();
    }

    private WeatherCache? Load()
    {
        try
        {
            return File.Exists(_file) ? OpenMeteo.Deserialize(File.ReadAllText(_file)) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}

/// <summary>Texto das anotações, em um arquivo próprio do T9Boost. Só é gravado depois de uma pausa na digitação.</summary>
public sealed class NotesStore(AppPaths paths)
{
    public const int MaximumLength = 20_000;
    private readonly string _file = Path.Combine(paths.DataDirectory, "anotacoes.txt");

    public string Read()
    {
        try
        {
            return File.Exists(_file) ? File.ReadAllText(_file) : "";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            LocalLog.Error("Leitura das anotações.", e);
            return "";
        }
    }

    public void Write(string text)
    {
        try
        {
            var temporary = _file + ".novo";
            File.WriteAllText(temporary, text);
            File.Move(temporary, _file, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            LocalLog.Error("Gravação das anotações.", e);
        }
    }
}
