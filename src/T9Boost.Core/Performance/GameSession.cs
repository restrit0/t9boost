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
    public SensorSummary? CpuWatts { get; init; }
    public SensorSummary? GpuWatts { get; init; }

    /// <summary>Frequência média do processador: a efetiva, quando o leitor administrativo informou, ou a do Windows.</summary>
    public double? CpuAverageMhz { get; init; }
    public double? GpuPeakPercent { get; init; }
    public double? CpuLimitCelsius { get; init; }

    /// <summary>Segundos com o componente no limite térmico. Nulo quando não havia como saber.</summary>
    public double? CpuThrottledSeconds { get; init; }
    public double? GpuThrottledSeconds { get; init; }

    public TimeSpan Duration => FinishedUtc - StartedUtc;
}

/// <summary>Acumula as amostras de uma partida. Recebe as leituras do monitoramento existente e os quadros da captura.</summary>
public sealed class GameSessionRecorder(string game, DateTime startedUtc)
{
    private readonly ThermalHistory _cpu = new(), _gpu = new();
    private Running _cpuWatts, _gpuWatts, _clock, _gpuPeak;
    private double? _limit;
    private double _cpuLoad, _gpuLoad, _memory;
    private int _cpuLoads, _gpuLoads;
    private double? _cpuThrottled, _gpuThrottled;
    private DateTime? _previous;

    public string Game { get; } = game;
    public FrameStatistics Frames { get; } = new();

    public void Add(LiveSample s)
    {
        _cpu.Add(s.CpuTemperature);
        _gpu.Add(s.GpuTemperature);
        if (s.CpuPercent is { } cpu) (_cpuLoad, _cpuLoads) = (_cpuLoad + cpu, _cpuLoads + 1);
        if (s.GpuPercent is { } gpu) (_gpuLoad, _gpuLoads) = (_gpuLoad + gpu, _gpuLoads + 1);
        _memory = Math.Max(_memory, s.Memory?.UsedPercent ?? 0);
        _cpuWatts.Add(s.CpuWatts);
        _gpuWatts.Add(s.GpuWatts);
        _clock.Add(s.CpuEffectiveMhz ?? s.CpuMhz);
        _gpuPeak.Add(s.GpuPercent);
        _limit = s.CpuLimit?.Celsius ?? _limit;
        var elapsed = _previous is { } before ? Math.Clamp((s.TakenUtc - before).TotalSeconds, 0, 10) : 0;
        _previous = s.TakenUtc;
        if (s.CpuThrottling is { } c) _cpuThrottled = (_cpuThrottled ?? 0) + (c ? elapsed : 0);
        if (s.GpuThrottling is { } g) _gpuThrottled = (_gpuThrottled ?? 0) + (g ? elapsed : 0);
    }

    public GameSessionReport Finish(DateTime finishedUtc) => new()
    {
        Id = Guid.NewGuid().ToString("N"), Game = Game, StartedUtc = startedUtc, FinishedUtc = finishedUtc, Frames = Frames.Totals(),
        CpuTemperature = Summary(_cpu), GpuTemperature = Summary(_gpu), CpuAverage = _cpuLoads == 0 ? null : _cpuLoad / _cpuLoads, GpuAverage = _gpuLoads == 0 ? null : _gpuLoad / _gpuLoads,
        MemoryPeakPercent = _memory > 0 ? _memory : null, CpuThrottledSeconds = _cpuThrottled, GpuThrottledSeconds = _gpuThrottled,
        CpuWatts = _cpuWatts.Summary, GpuWatts = _gpuWatts.Summary, CpuAverageMhz = _clock.Summary?.Average, GpuPeakPercent = _gpuPeak.Summary?.Maximum, CpuLimitCelsius = _limit,
    };

    private struct Running
    {
        private double _sum, _minimum, _maximum;
        private int _count;

        public void Add(double? value)
        {
            if (value is not { } v) return;
            (_minimum, _maximum) = _count == 0 ? (v, v) : (Math.Min(_minimum, v), Math.Max(_maximum, v));
            (_sum, _count) = (_sum + v, _count + 1);
        }

        public readonly SensorSummary? Summary => _count == 0 ? null : new(_minimum, _sum / _count, _maximum);
    }

    private static SensorSummary? Summary(ThermalHistory h) => h.Count == 0 ? null : new(h.Minimum!.Value, h.Average!.Value, h.Maximum!.Value);
}

/// <summary>Recomendações tiradas somente do que foi medido na partida.</summary>
public static class SessionAdvice
{
    public static IReadOnlyList<string> For(GameSessionReport r)
    {
        List<string> advice = [];
        var seconds = Math.Max(1, r.Duration.TotalSeconds);
        if (r.CpuThrottledSeconds / seconds > 0.05) advice.Add($"O processador passou {100 * r.CpuThrottledSeconds / seconds:0}% da partida no limite térmico. Confira a refrigeração em CPU Boost > Controle térmico.");
        else if (r is { CpuTemperature: { } cpu, CpuLimitCelsius: { } limit } && limit - cpu.Average <= 8) advice.Add($"O processador ficou em média a {limit - cpu.Average:0} °C do limite. Vale conferir a refrigeração.");
        if (r.GpuThrottledSeconds / seconds > 0.05) advice.Add($"A placa de vídeo passou {100 * r.GpuThrottledSeconds / seconds:0}% da partida reduzida por temperatura. Confira poeira e ventilação do gabinete.");
        if (r.MemoryPeakPercent > 90) advice.Add("A memória passou de 90%. Feche outros programas antes de jogar.");
        if (r.Frames is { Average: { } average, Low1: { } low } && average > 0 && low / average < 0.5) advice.Add("Os quadros mais lentos ficaram abaixo da metade da média, o que se sente como travadas. Programas em segundo plano e o próprio servidor são causas possíveis.");
        if (advice.Count == 0 && r.GpuAverage > 95) advice.Add("A placa de vídeo trabalhou no máximo quase o tempo todo: é ela que define o FPS nessas configurações do jogo.");
        return advice;
    }

    /// <summary>1% low em relação à média: quanto mais perto de 100, mais constante o jogo.</summary>
    public static double? Stability(FrameTotals? frames) => frames is { Average: { } average, Low1: { } low } && average > 0 ? Math.Min(100, 100 * low / average) : null;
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
