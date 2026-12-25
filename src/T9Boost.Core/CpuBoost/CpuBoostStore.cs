using System.Text.Json;
using System.Text.Json.Serialization;
using T9Boost.Core.Persistence;

namespace T9Boost.Core.CpuBoost;

/// <summary>Um ajuste feito pelo CPU Boost, com o que havia antes, o que foi pedido e o que o Windows confirmou.</summary>
public sealed record OptimizationRecord
{
    public required string Id { get; init; }
    public DateTime AppliedUtc { get; init; }
    public CpuProfile Profile { get; init; }
    public Guid OriginalScheme { get; init; }
    public string OriginalName { get; init; } = "";
    public IReadOnlyList<PowerDifference> Changes { get; init; } = [];
    public string Method { get; init; } = "Plano de energia do Windows";

    /// <summary>O plano está ativo e todas as configurações oferecidas pelo computador foram lidas de volta com o valor pedido.</summary>
    public bool Verified { get; init; }

    /// <summary>Frequência com um núcleo em uso total, antes e depois.</summary>
    public double? LoadedMhzBefore { get; init; }
    public double? LoadedMhzAfter { get; init; }
    public string? Failure { get; init; }

    /// <summary>Decisão da otimização inteligente, quando o ajuste veio dela.</summary>
    public string? TestResult { get; init; }
    public DateTime? RevertedUtc { get; init; }
}

[JsonSerializable(typeof(OptimizationRecord))]
[JsonSerializable(typeof(BenchmarkResult))]
[JsonSerializable(typeof(StabilityResult))]
[JsonSerializable(typeof(BiosNote))]
internal sealed partial class CpuBoostJson : JsonSerializerContext;

/// <summary>Histórico do CPU Boost. Tabela à parte pelo mesmo motivo das partidas: uma versão anterior continua abrindo o banco.</summary>
public sealed class CpuBoostStore
{
    private const int Limit = 200;
    private readonly Database _database;

    public CpuBoostStore(Database database)
    {
        _database = database;
        database.Execute("CREATE TABLE IF NOT EXISTS cpu_boost(id TEXT PRIMARY KEY, kind TEXT NOT NULL, created_utc INTEGER NOT NULL, data TEXT NOT NULL)");
    }

    public event Action? Changed;

    public void Save(OptimizationRecord r) => Save("ajuste", r.Id, r.AppliedUtc, JsonSerializer.Serialize(r, CpuBoostJson.Default.OptimizationRecord));
    public void Save(BenchmarkResult r) => Save("benchmark", r.Id, r.StartedUtc, JsonSerializer.Serialize(r, CpuBoostJson.Default.BenchmarkResult));
    public void Save(StabilityResult r) => Save("estabilidade", r.Id, r.StartedUtc, JsonSerializer.Serialize(r, CpuBoostJson.Default.StabilityResult));

    public void Save(BiosNote r) => Save("bios", r.Id, r.CreatedUtc, JsonSerializer.Serialize(r, CpuBoostJson.Default.BiosNote));

    public IReadOnlyList<BiosNote> BiosNotes(int limit = 30) => Read("bios", limit, CpuBoostJson.Default.BiosNote);
    public IReadOnlyList<OptimizationRecord> Optimizations(int limit = 30) => Read("ajuste", limit, CpuBoostJson.Default.OptimizationRecord);
    public IReadOnlyList<BenchmarkResult> Benchmarks(int limit = 30) => Read("benchmark", limit, CpuBoostJson.Default.BenchmarkResult);
    public IReadOnlyList<StabilityResult> StabilityTests(int limit = 30) => Read("estabilidade", limit, CpuBoostJson.Default.StabilityResult);

    /// <summary>
    /// O teste é gravado antes de começar. Se ele ainda estiver marcado como em andamento na abertura seguinte, o computador ou o
    /// T9Boost fechou no meio: isso é informado, e não esquecido.
    /// </summary>
    public string BeginStability(TimeSpan duration, string powerPlan)
    {
        var id = Guid.NewGuid().ToString("N");
        Save("em-andamento", id, DateTime.UtcNow, JsonSerializer.Serialize(new StabilityResult { Id = id, StartedUtc = DateTime.UtcNow, PlannedSeconds = duration.TotalSeconds, Interrupted = true, PowerPlan = powerPlan }, CpuBoostJson.Default.StabilityResult));
        return id;
    }

    /// <param name="hardwareErrors">Erros de hardware registrados pelo Windows desde o início do teste.</param>
    public IReadOnlyList<StabilityResult> CloseInterrupted(Func<DateTime, int?> hardwareErrors)
    {
        var found = Read("em-andamento", 10, CpuBoostJson.Default.StabilityResult).Select(r => r with { HardwareErrors = hardwareErrors(r.StartedUtc) }).ToList();
        found.ForEach(Save);
        return found;
    }

    public void DeleteBiosNote(string id)
    {
        _database.Execute("DELETE FROM cpu_boost WHERE id=$i AND kind='bios'", ("$i", id));
        Changed?.Invoke();
    }

    private void Save(string kind, string id, DateTime created, string data)
    {
        _database.Execute("INSERT INTO cpu_boost VALUES($i, $k, $c, $d) ON CONFLICT(id) DO UPDATE SET kind=$k, data=$d", ("$i", id), ("$k", kind), ("$c", created.Ticks), ("$d", data));
        _database.Execute($"DELETE FROM cpu_boost WHERE kind=$k AND id NOT IN (SELECT id FROM cpu_boost WHERE kind=$k ORDER BY created_utc DESC LIMIT {Limit})", ("$k", kind));
        Changed?.Invoke();
    }

    private List<T> Read<T>(string kind, int limit, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type) where T : class
    {
        var result = new List<T>();
        foreach (var data in _database.Query("SELECT data FROM cpu_boost WHERE kind=$k ORDER BY created_utc DESC LIMIT $n", r => r.GetString(0), ("$k", kind), ("$n", limit)))
            try
            {
                if (JsonSerializer.Deserialize(data, type) is { } item) result.Add(item);
            }
            catch (JsonException e)
            {
                Common.LocalLog.Error("Registro do CPU Boost ilegível.", e);
            }

        return result;
    }
}
