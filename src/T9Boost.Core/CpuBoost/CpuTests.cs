using T9Boost.Core.Diagnostics;
using T9Boost.Core.Performance;

namespace T9Boost.Core.CpuBoost;

public enum BenchmarkKind
{
    Quick,
    Full,

    /// <summary>Três minutos em uso total, para ver onde a temperatura estabiliza.</summary>
    Thermal,
}

public enum StopReason
{
    None,
    Cancelled,
    Temperature,
    SensorLost,
    GameStarted,
}

public enum StabilityVerdict
{
    NoErrors,
    Unstable,
    StoppedByTemperature,
    Inconclusive,
}

/// <summary>O que precisa ser igual para dois resultados poderem ser comparados.</summary>
public sealed record TestConditions(string Processor, int Threads, bool? OnBattery, double? BackgroundLoad, double? StartTemperature, string PowerPlan);

/// <summary>Leituras feitas durante um teste. Nulo é o que o computador não informou.</summary>
public sealed record TestReadings
{
    public double? AverageTemperature { get; init; }
    public double? MaximumTemperature { get; init; }
    public double? AverageMhz { get; init; }

    /// <summary>Verdadeiro quando a frequência é a efetiva, contada pelo processador, e não a informada pelo Windows.</summary>
    public bool IsEffectiveClock { get; init; }
    public double? AverageWatts { get; init; }
    public double? MaximumWatts { get; init; }
    public double? ThrottledSeconds { get; init; }

    /// <summary>Temperatura média da metade final, quando o calor já se estabilizou.</summary>
    public double? SettledTemperature { get; init; }
}

public sealed record BenchmarkResult
{
    public required string Id { get; init; }
    public DateTime StartedUtc { get; init; }
    public BenchmarkKind Kind { get; init; }
    public int Workload { get; init; } = CpuWorkload.Version;
    public required TestConditions Conditions { get; init; }
    public double? SingleScore { get; init; }
    public double? MultiScore { get; init; }
    public long Errors { get; init; }

    /// <summary>Medido na etapa com todos os núcleos.</summary>
    public TestReadings Readings { get; init; } = new();
    public double DurationSeconds { get; init; }
    public StopReason Stop { get; init; }

    /// <summary>Pontos por watt com todos os núcleos em uso.</summary>
    public double? Efficiency => MultiScore is { } score && Readings.AverageWatts is > 1 and var watts ? score / watts : null;
    public bool IsComplete => Stop == StopReason.None;
}

public sealed record StabilityResult
{
    public required string Id { get; init; }
    public DateTime StartedUtc { get; init; }
    public double PlannedSeconds { get; init; }
    public double DurationSeconds { get; init; }
    public long Blocks { get; init; }
    public long Errors { get; init; }

    /// <summary>Erros de hardware que o Windows registrou durante o teste. Nulo se o registro não pôde ser lido.</summary>
    public int? HardwareErrors { get; init; }
    public StopReason Stop { get; init; }
    public TestReadings Readings { get; init; } = new();
    public string PowerPlan { get; init; } = "";

    /// <summary>O teste começou e nunca foi concluído: o T9Boost ou o computador fechou no meio dele.</summary>
    public bool Interrupted { get; init; }

    public StabilityVerdict Verdict => Errors > 0 || HardwareErrors > 0 ? StabilityVerdict.Unstable
        : Stop == StopReason.Temperature ? StabilityVerdict.StoppedByTemperature
        : Interrupted || Stop != StopReason.None ? StabilityVerdict.Inconclusive : StabilityVerdict.NoErrors;

    /// <summary>Um teste curto serve para achar problemas, não para garantir que eles não existem.</summary>
    public bool NeedsLongerTest => Verdict == StabilityVerdict.NoErrors && DurationSeconds < 1800;
}

public readonly record struct TestProgress(string Phase, double Percent, TimeSpan Remaining);

/// <summary>
/// Interrompe os testes antes que o calor persista. As proteções do próprio processador continuam ativas e agem antes desta, que só
/// encerra a carga do T9Boost.
/// </summary>
public sealed class ThermalGuard(bool requiresTemperature)
{
    /// <summary>Usado somente quando o limite do modelo não é conhecido.</summary>
    public const double UnknownLimit = 90;

    private static readonly TimeSpan AtLimit = TimeSpan.FromSeconds(15), Silence = TimeSpan.FromSeconds(15);
    private DateTime? _hotSince, _lastTemperature, _first;

    public StopReason Update(LiveSample sample)
    {
        var now = sample.TakenUtc;
        _first ??= now;
        if (sample.CpuTemperature is not { } celsius)
        {
            _hotSince = null;
            return requiresTemperature && now - (_lastTemperature ?? _first.Value) >= Silence ? StopReason.SensorLost : StopReason.None;
        }

        _lastTemperature = now;
        var limit = sample.CpuLimit?.Celsius ?? UnknownLimit;
        if (celsius >= limit + 3) return StopReason.Temperature;
        if (celsius < limit - 1) _hotSince = null;
        else _hotSince ??= now;
        return _hotSince is { } since && now - since >= AtLimit ? StopReason.Temperature : StopReason.None;
    }
}

/// <summary>Conduz benchmarks e testes de estabilidade. Recebe as leituras do monitoramento que já existe; não lê sensores.</summary>
/// <param name="hardwareErrors">Quantos erros de hardware o Windows registrou desde o instante informado.</param>
public sealed class CpuTestRunner(CpuLoad load, int processors, Func<DateTime, int?> hardwareErrors)
{
    private readonly Lock _gate = new();
    private readonly List<LiveSample> _samples = [];
    private ThermalGuard? _guard;
    private CancellationTokenSource? _stop;
    private StopReason _reason;

    /// <summary>Cada leitura do monitoramento, também usada como proteção.</summary>
    public void Add(LiveSample sample)
    {
        lock (_gate)
        {
            if (_guard is null) return;
            _samples.Add(sample);
            if (_guard.Update(sample) is var reason and not StopReason.None) Stop(reason);
        }
    }

    public void Stop(StopReason reason)
    {
        lock (_gate)
        {
            if (_stop is null || _reason != StopReason.None) return;
            _reason = reason;
            _stop.Cancel();
        }
    }

    public async Task<BenchmarkResult> BenchmarkAsync(BenchmarkKind kind, TestConditions conditions, IProgress<TestProgress>? progress, CancellationToken cancellation, double scale = 1)
    {
        var (single, multi) = kind switch { BenchmarkKind.Quick => (5.0, 10.0), BenchmarkKind.Full => (15.0, 30.0), _ => (0.0, 180.0) };
        var started = DateTime.UtcNow;
        using var stop = Begin(requiresTemperature: kind == BenchmarkKind.Thermal, cancellation);
        try
        {
            var total = (single + multi) * scale;
            LoadTotals? one = null, all = null;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            if (single > 0)
            {
                // Um bloco de aquecimento: a primeira execução inclui a compilação do cálculo.
                await load.RunAsync(1, LoadShape.Continuous, TimeSpan.FromSeconds(0.3 * scale), stop.Token).ConfigureAwait(false);
                one = await StepAsync("Um núcleo", 1, LoadShape.Continuous, single * scale, 0, total, progress, stop.Token).ConfigureAwait(false);
            }

            lock (_gate) _samples.Clear();
            if (!stop.IsCancellationRequested) all = await StepAsync("Todos os núcleos", processors, LoadShape.Continuous, multi * scale, single * scale, total, progress, stop.Token).ConfigureAwait(false);
            var reason = Reason(stop);
            var complete = reason == StopReason.None;
            return new()
            {
                Id = Guid.NewGuid().ToString("N"), StartedUtc = started, Kind = kind, Conditions = conditions, Readings = Summarize(), DurationSeconds = clock.Elapsed.TotalSeconds, Stop = reason,
                // Uma etapa cortada no meio não gera pontuação.
                SingleScore = one is { } o && (complete || all is not null) ? o.Rate : null, MultiScore = complete ? all?.Rate : null, Errors = (one?.Errors ?? 0) + (all?.Errors ?? 0),
            };
        }
        finally
        {
            End();
        }
    }

    public async Task<StabilityResult> StabilityAsync(string id, TimeSpan duration, string powerPlan, IProgress<TestProgress>? progress, CancellationToken cancellation, bool requiresTemperature = true)
    {
        var started = DateTime.UtcNow;
        using var stop = Begin(requiresTemperature, cancellation);
        try
        {
            // Cada ciclo passa por todos os tipos de carga; instabilidade costuma aparecer nas transições e com pouco uso, não só no máximo.
            (string Name, int Threads, LoadShape Shape, double Share)[] phases =
                [("Todos os núcleos", processors, LoadShape.Continuous, 0.5), ("Um núcleo por vez", 1, LoadShape.Rotating, 0.2), ("Alternando uso e repouso", processors, LoadShape.Pulsed, 0.2), ("Pouco uso", processors, LoadShape.Light, 0.1)];
            var cycle = Math.Min(120, duration.TotalSeconds);
            long blocks = 0, errors = 0;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (clock.Elapsed < duration && !stop.IsCancellationRequested && errors == 0)
                foreach (var (name, threads, shape, share) in phases)
                {
                    var seconds = Math.Min(cycle * share, (duration - clock.Elapsed).TotalSeconds);
                    if (seconds <= 0 || stop.IsCancellationRequested || errors > 0) break;
                    var step = await StepAsync(name, threads, shape, seconds, clock.Elapsed.TotalSeconds, duration.TotalSeconds, progress, stop.Token, stopOnError: true).ConfigureAwait(false);
                    (blocks, errors) = (blocks + step.Blocks, errors + step.Errors);
                }

            return new()
            {
                Id = id, StartedUtc = started, PlannedSeconds = duration.TotalSeconds, DurationSeconds = clock.Elapsed.TotalSeconds, Blocks = blocks, Errors = errors,
                HardwareErrors = await Task.Run(() => hardwareErrors(started), CancellationToken.None).ConfigureAwait(false), Stop = Reason(stop), Readings = Summarize(), PowerPlan = powerPlan,
            };
        }
        finally
        {
            End();
        }
    }

    private async Task<LoadTotals> StepAsync(string name, int threads, LoadShape shape, double seconds, double before, double total, IProgress<TestProgress>? progress, CancellationToken cancellation, bool stopOnError = false)
    {
        using var step = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        var failed = load.Errors;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var running = load.RunAsync(threads, shape, TimeSpan.FromSeconds(seconds), step.Token);
        while (!running.IsCompleted)
        {
            var done = Math.Min(total, before + clock.Elapsed.TotalSeconds);
            progress?.Report(new(name, 100 * done / total, TimeSpan.FromSeconds(total - done)));
            await Task.WhenAny(running, Task.Delay(500, CancellationToken.None)).ConfigureAwait(false);
            if (stopOnError && load.Errors > failed) await step.CancelAsync().ConfigureAwait(false);
        }

        return await running.ConfigureAwait(false);
    }

    private CancellationTokenSource Begin(bool requiresTemperature, CancellationToken cancellation)
    {
        lock (_gate)
        {
            if (_stop is not null) throw new InvalidOperationException("Já há um teste em andamento.");
            _samples.Clear();
            (_guard, _reason) = (new(requiresTemperature), StopReason.None);
            _stop = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            _stop.Token.Register(() =>
            {
                lock (_gate)
                    if (_reason == StopReason.None) _reason = StopReason.Cancelled;
            });
            return _stop;
        }
    }

    /// <summary>O aviso de cancelamento pode chegar depois de a carga já ter parado: quem decide é o próprio pedido.</summary>
    private StopReason Reason(CancellationTokenSource stop)
    {
        lock (_gate)
        {
            if (_reason == StopReason.None && stop.IsCancellationRequested) _reason = StopReason.Cancelled;
            return _reason;
        }
    }

    private void End()
    {
        lock (_gate) (_guard, _stop) = (null, null);
    }

    private TestReadings Summarize()
    {
        List<LiveSample> samples;
        lock (_gate) samples = [.. _samples];
        return Summarize(samples);
    }

    internal static TestReadings Summarize(IReadOnlyList<LiveSample> samples)
    {
        double? throttled = null;
        for (var i = 0; i < samples.Count; i++)
        {
            if (samples[i].CpuThrottling is not { } limited) continue;
            var elapsed = i == 0 ? 0 : Math.Clamp((samples[i].TakenUtc - samples[i - 1].TakenUtc).TotalSeconds, 0, 10);
            throttled = (throttled ?? 0) + (limited ? elapsed : 0);
        }

        var effective = samples.Any(s => s.CpuEffectiveMhz is not null);
        return new()
        {
            AverageTemperature = samples.Average(s => s.CpuTemperature), MaximumTemperature = samples.Max(s => s.CpuTemperature),
            SettledTemperature = samples.Skip(samples.Count / 2).Average(s => s.CpuTemperature),
            AverageMhz = samples.Average(s => effective ? s.CpuEffectiveMhz : s.CpuMhz), IsEffectiveClock = effective,
            AverageWatts = samples.Average(s => s.CpuWatts), MaximumWatts = samples.Max(s => s.CpuWatts), ThrottledSeconds = throttled,
        };
    }
}
