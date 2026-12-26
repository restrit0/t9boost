using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using T9Boost.Core.Common;
using T9Boost.Core.Persistence;

namespace T9Boost.Core.Cs2;

/// <summary>Um benchmark avulso, com as capturas válidas e o diagnóstico delas.</summary>
public sealed record Cs2Benchmark
{
    public required string Id { get; init; }
    public DateTime StartedUtc { get; init; }
    public IReadOnlyList<Cs2Capture> Captures { get; init; } = [];
    public BottleneckReport? Bottleneck { get; init; }

    /// <summary>A captura do meio, pelo FPS médio: uma captura real, e não uma mistura de várias.</summary>
    public Cs2Capture? Typical => Captures.OrderBy(c => c.Frames.AverageFps).ElementAtOrDefault((Captures.Count - 1) / 2);
}

/// <summary>Programa que o T9Boost fechou ou deixou em baixa prioridade durante a partida.</summary>
/// <param name="ProcessId">Zero quando ele foi fechado e deve ser reaberto.</param>
public sealed record SessionProgram(string Path, int ProcessId, long Created, uint Priority);

/// <summary>Mudanças temporárias de uma partida, gravadas antes de acontecer.</summary>
public sealed record Cs2Session
{
    public DateTime StartedUtc { get; init; }
    public bool PowerApplied { get; init; }
    public IReadOnlyList<SessionProgram> Programs { get; init; } = [];
    public bool IsEmpty => !PowerApplied && Programs.Count == 0;
}

public sealed record Cs2Export(string Program, DateTime ExportedUtc, IReadOnlyList<Cs2Benchmark> Benchmarks, IReadOnlyList<Cs2Experiment> Experiments);

[JsonSerializable(typeof(Cs2Benchmark))]
[JsonSerializable(typeof(Cs2Experiment))]
[JsonSerializable(typeof(Cs2Session))]
[JsonSerializable(typeof(Cs2Export))]
[JsonSourceGenerationOptions(UseStringEnumConverter = true, IgnoreReadOnlyProperties = true)]
internal sealed partial class Cs2Json : JsonSerializerContext;

/// <summary>Histórico do CS2 Boost, somente neste computador. Tabela à parte: uma versão anterior do T9Boost continua abrindo o banco.</summary>
public sealed class Cs2Store
{
    private const int Limit = 100;
    private readonly Database _database;

    public Cs2Store(Database database)
    {
        _database = database;
        database.Execute("CREATE TABLE IF NOT EXISTS cs2_boost(id TEXT PRIMARY KEY, kind TEXT NOT NULL, created_utc INTEGER NOT NULL, data TEXT NOT NULL)");
    }

    public event Action? Changed;

    public void Save(Cs2Benchmark b) => Save("benchmark", b.Id, b.StartedUtc, JsonSerializer.Serialize(b, Cs2Json.Default.Cs2Benchmark));
    public void Save(Cs2Experiment e) => Save("teste", e.Id, e.StartedUtc, JsonSerializer.Serialize(e, Cs2Json.Default.Cs2Experiment));
    public IReadOnlyList<Cs2Benchmark> Benchmarks(int limit = 30) => Read("benchmark", limit, Cs2Json.Default.Cs2Benchmark);
    public IReadOnlyList<Cs2Experiment> Experiments(int limit = 50) => Read("teste", limit, Cs2Json.Default.Cs2Experiment);

    /// <summary>Teste em andamento, inclusive o que ficou de uma abertura anterior.</summary>
    public Cs2Experiment? Running() => Experiments().FirstOrDefault(e => e.Status == ExperimentStatus.Running);

    /// <summary>Último resultado para exatamente a mesma mudança.</summary>
    public Cs2Experiment? ResultOf(Cs2Optimization optimization) => Experiments(Limit).FirstOrDefault(e => e.Status == ExperimentStatus.Finished && !e.IsFinal && e.Signature == optimization.Signature);

    public Cs2Session? Session
    {
        get => Read("partida", 1, Cs2Json.Default.Cs2Session).FirstOrDefault();
        set
        {
            if (value is null || value.IsEmpty) _database.Execute("DELETE FROM cs2_boost WHERE kind='partida'");
            else Save("partida", "partida", value.StartedUtc, JsonSerializer.Serialize(value, Cs2Json.Default.Cs2Session));
        }
    }

    public string ToJson(string program) =>
        JsonSerializer.Serialize(new Cs2Export(program, DateTime.UtcNow, Benchmarks(Limit), Experiments(Limit)), new Cs2Json(new JsonSerializerOptions(Cs2Json.Default.Options) { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }).Cs2Export);

    /// <summary>Uma linha por captura. Ponto e vírgula e vírgula decimal, como as planilhas em português esperam.</summary>
    public string ToCsv()
    {
        var text = new StringBuilder("Data (UTC);Origem;Lado;Valida;Problema;Cenario;Versao do jogo;Processador;Placa de video;Driver;Windows;Resolucao;Plano de energia;Duracao (s);Quadros;FPS medio;FPS mediano;1% low;0,1% low;Tempo medio (ms);P95 (ms);P99 (ms);Desvio (ms);Variacao entre quadros (ms);Travadas por minuto;GPU por quadro (ms);GPU por quadro (%);Entrega ate a tela (ms);CPU (%);Nucleo mais ocupado (%);CPU (C);CPU (MHz);CPU (W);GPU (%);GPU (C);GPU (MHz);GPU (W);Memoria (%);Memoria de video (%)\r\n");
        foreach (var (origin, side, capture) in Benchmarks(Limit).SelectMany(b => b.Captures.Select(c => ("Benchmark", "", c)))
                     .Concat(Experiments(Limit).SelectMany(e => e.Captures.Select(c => (e.Name, e.Blocks[Math.Min(c.Block, e.Blocks.Count - 1)].ToString(), c.Capture)))).OrderBy(r => r.Item3.StartedUtc))
        {
            var (f, r, c) = (capture.Frames, capture.Readings, capture.Conditions);
            object?[] row =
            [
                capture.StartedUtc.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), origin, side, capture.Problem is null ? "Sim" : "Nao", capture.Problem, c.Scenario, c.Game, c.Processor, c.VideoCard, c.Driver, c.Windows, c.Resolution, c.PowerPlan,
                f.Seconds, f.Frames, f.AverageFps, f.MedianFps, f.Low1, f.Low01, f.MeanMs, f.P95Ms, f.P99Ms, f.DeviationMs, f.StepMs, f.StuttersPerMinute, f.GpuBusyMs, f.GpuBusyPercent, f.UntilDisplayedMs,
                r.CpuPercent, r.BusiestThread, r.CpuTemperature, r.CpuMhz, r.CpuWatts, r.GpuPercent, r.GpuTemperature, r.GpuMhz, r.GpuWatts, r.MemoryPercent, r.VideoMemoryPercent,
            ];
            text.AppendJoin(';', row.Select(Cell)).Append("\r\n");
        }

        return text.ToString();

        static string Cell(object? value)
        {
            var cell = value switch { null => "", double d => d.ToString("0.###", CultureInfo.GetCultureInfo("pt-BR")), _ => value.ToString() ?? "" };
            // Um texto que comece como fórmula não pode ser executado pela planilha.
            if (value is string && cell.Length > 0 && cell[0] is '=' or '+' or '-' or '@') cell = "'" + cell;
            return cell.AsSpan().IndexOfAny(";\"\r\n") >= 0 ? $"\"{cell.Replace("\"", "\"\"")}\"" : cell;
        }
    }

    private void Save(string kind, string id, DateTime created, string data)
    {
        _database.Execute("INSERT INTO cs2_boost VALUES($i, $k, $c, $d) ON CONFLICT(id) DO UPDATE SET data=$d", ("$i", id), ("$k", kind), ("$c", created.Ticks), ("$d", data));
        _database.Execute($"DELETE FROM cs2_boost WHERE kind=$k AND id NOT IN (SELECT id FROM cs2_boost WHERE kind=$k ORDER BY created_utc DESC LIMIT {Limit})", ("$k", kind));
        Changed?.Invoke();
    }

    private List<T> Read<T>(string kind, int limit, JsonTypeInfo<T> type) where T : class
    {
        var result = new List<T>();
        foreach (var data in _database.Query("SELECT data FROM cs2_boost WHERE kind=$k ORDER BY created_utc DESC LIMIT $n", r => r.GetString(0), ("$k", kind), ("$n", limit)))
            try
            {
                if (JsonSerializer.Deserialize(data, type) is { } item) result.Add(item);
            }
            catch (JsonException e)
            {
                LocalLog.Error("Registro do CS2 Boost ilegível.", e);
            }

        return result;
    }
}
