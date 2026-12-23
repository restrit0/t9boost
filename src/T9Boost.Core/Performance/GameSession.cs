using System.Text.Json;
using System.Text.Json.Serialization;
using T9Boost.Core.Diagnostics;
using T9Boost.Core.Persistence;

namespace T9Boost.Core.Performance;

public sealed record SensorSummary(double Minimum, double Average, double Maximum);

/// <summary>Resultado de uma partida. Tudo o que não pôde ser medido fica nulo.</summary>
public sealed record GameSessionReport
{
    public required string Id { get; init; }
    public required string Game { get; init; }
    public DateTime StartedUtc { get; init; }
    public DateTime FinishedUtc { get; init; }
    public FrameTotals? Frames { get; init; }
    public SensorSummary? CpuTemperature { get; init; }
    public SensorSummary? GpuTemperature { get; init; }
    public double? CpuAverage { get; init; }
    public double? GpuAverage { get; init; }
    public double? MemoryPeakPercent { get; init; }

    /// <summary>Segundos com o componente no limite térmico. Nulo quando não havia como saber.</summary>
    public double? CpuThrottledSeconds { get; init; }
    public double? GpuThrottledSeconds { get; init; }
    public string? PresentMode { get; init; }

    public TimeSpan Duration => FinishedUtc - StartedUtc;
}

/// <summary>Acumula as amostras de uma partida. Recebe as leituras do monitoramento existente e os quadros da captura.</summary>
public sealed class GameSessionRecorder(string game, DateTime startedUtc)
{
    private readonly ThermalHistory _cpu = new(), _gpu = new();
    private double _cpuLoad, _gpuLoad, _memory;
    private int _cpuLoads, _gpuLoads;
    private double? _cpuThrottled, _gpuThrottled;
    private DateTime? _previous;

    public string Game { get; } = game;
    public FrameStatistics Frames { get; } = new();
    public string? PresentMode { get; set; }

    public void Add(LiveSample s)
    {
        _cpu.Add(s.CpuTemperature);
        _gpu.Add(s.GpuTemperature);
        if (s.CpuPercent is { } cpu) (_cpuLoad, _cpuLoads) = (_cpuLoad + cpu, _cpuLoads + 1);
        if (s.GpuPercent is { } gpu) (_gpuLoad, _gpuLoads) = (_gpuLoad + gpu, _gpuLoads + 1);
        _memory = Math.Max(_memory, s.Memory?.UsedPercent ?? 0);
        var elapsed = _previous is { } before ? Math.Clamp((s.TakenUtc - before).TotalSeconds, 0, 10) : 0;
        _previous = s.TakenUtc;
        if (s.CpuThrottling is { } c) _cpuThrottled = (_cpuThrottled ?? 0) + (c ? elapsed : 0);
        if (s.GpuThrottling is { } g) _gpuThrottled = (_gpuThrottled ?? 0) + (g ? elapsed : 0);
    }

    public GameSessionReport Finish(DateTime finishedUtc) => new()
    {
        Id = Guid.NewGuid().ToString("N"), Game = Game, StartedUtc = startedUtc, FinishedUtc = finishedUtc, Frames = Frames.Totals(),
        CpuTemperature = Summary(_cpu), GpuTemperature = Summary(_gpu), CpuAverage = _cpuLoads == 0 ? null : _cpuLoad / _cpuLoads, GpuAverage = _gpuLoads == 0 ? null : _gpuLoad / _gpuLoads,
        MemoryPeakPercent = _memory > 0 ? _memory : null, CpuThrottledSeconds = _cpuThrottled, GpuThrottledSeconds = _gpuThrottled, PresentMode = PresentMode,
    };

    private static SensorSummary? Summary(ThermalHistory h) => h.Count == 0 ? null : new(h.Minimum!.Value, h.Average!.Value, h.Maximum!.Value);
}

[JsonSerializable(typeof(GameSessionReport))]
internal sealed partial class GameSessionJson : JsonSerializerContext;

/// <summary>
/// Histórico de desempenho. A tabela é criada à parte, sem mudar a versão do esquema: assim uma versão anterior do T9Boost
/// continua abrindo o mesmo banco se o usuário decidir voltar.
/// </summary>
public sealed class GameSessionStore
{
    private readonly Database _database;

    public GameSessionStore(Database database)
    {
        _database = database;
        database.Execute("CREATE TABLE IF NOT EXISTS game_sessions(id TEXT PRIMARY KEY, started_utc INTEGER NOT NULL, data TEXT NOT NULL)");
    }

    public event Action? Changed;

    public void Add(GameSessionReport report)
    {
        _database.Execute("INSERT INTO game_sessions VALUES($i, $s, $d)", ("$i", report.Id), ("$s", report.StartedUtc.Ticks), ("$d", JsonSerializer.Serialize(report, GameSessionJson.Default.GameSessionReport)));
        Changed?.Invoke();
    }

    public IReadOnlyList<GameSessionReport> Recent(int limit) =>
        [.. _database.Query("SELECT data FROM game_sessions ORDER BY started_utc DESC LIMIT $n", r => JsonSerializer.Deserialize(r.GetString(0), GameSessionJson.Default.GameSessionReport), ("$n", limit)).OfType<GameSessionReport>()];
}
