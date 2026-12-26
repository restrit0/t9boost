using T9Boost.Core.Diagnostics;
using T9Boost.Core.Performance;

namespace T9Boost.Core.Cs2;

/// <summary>
/// Resultado de uma captura. Fórmulas em docs/CS2-BOOST.md. O que não pôde ser medido fica nulo e aparece como indisponível.
/// </summary>
public sealed record FrameMetrics
{
    public int Frames { get; init; }
    public double Seconds { get; init; }

    /// <summary>Quadros divididos pelo tempo total.</summary>
    public double AverageFps { get; init; }
    public double MedianFps { get; init; }

    /// <summary>Percentil 99 do tempo de quadro, em FPS: 1% dos quadros foi mais lento do que isto.</summary>
    public double? Low1 { get; init; }
    public double? Low01 { get; init; }
    public double MeanMs { get; init; }
    public double P95Ms { get; init; }
    public double P99Ms { get; init; }

    /// <summary>Desvio padrão dos tempos de quadro.</summary>
    public double DeviationMs { get; init; }

    /// <summary>Diferença média entre um quadro e o seguinte: é o que se sente como falta de fluidez.</summary>
    public double StepMs { get; init; }
    public double StuttersPerMinute { get; init; }
    public double WorstMs { get; init; }

    /// <summary>Tempo médio em que a placa de vídeo trabalhou por quadro.</summary>
    public double? GpuBusyMs { get; init; }

    /// <summary>Parte do tempo de quadro em que a placa de vídeo trabalhou.</summary>
    public double? GpuBusyPercent { get; init; }

    /// <summary>Da entrega do quadro até a tela. Não é a latência entre o mouse e o monitor.</summary>
    public double? UntilDisplayedMs { get; init; }
    public string? PresentMode { get; init; }
    public string? Runtime { get; init; }
}

/// <summary>Guarda os quadros de uma captura e calcula tudo no fim, sem pesar durante a medição.</summary>
public sealed class FrameCollector
{
    private const double Pause = 1000;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, List<(float Ms, float Gpu, float Shown)>> _chains = [];
    private readonly Dictionary<string, int> _modes = [];
    private readonly Dictionary<string, int> _runtimes = [];

    /// <summary>Pausas acima de um segundo: carregamento, menu ou jogo minimizado.</summary>
    public int Pauses { get; private set; }

    public void Add(PresentedFrame frame)
    {
        if (!double.IsFinite(frame.Milliseconds) || frame.Milliseconds <= 0) return;
        lock (_gate)
        {
            if (frame.Milliseconds > Pause)
            {
                Pauses++;
                return;
            }

            if (!_chains.TryGetValue(frame.SwapChain, out var frames)) _chains[frame.SwapChain] = frames = new(16384);
            frames.Add(((float)frame.Milliseconds, (float)(frame.GpuBusy ?? double.NaN), (float)(frame.UntilDisplayed ?? double.NaN)));
            if (frame.PresentMode is { } mode) _modes[mode] = _modes.GetValueOrDefault(mode) + 1;
            if (frame.Runtime is { } runtime) _runtimes[runtime] = _runtimes.GetValueOrDefault(runtime) + 1;
        }
    }

    /// <summary>Só a superfície principal do jogo, a que apresentou mais quadros.</summary>
    /// <returns>Nulo sem quadros suficientes para um percentil 99.</returns>
    public FrameMetrics? Finish()
    {
        lock (_gate)
        {
            if (_chains.Values.MaxBy(c => c.Count) is not { Count: >= 200 } frames) return null;
            var sorted = frames.Select(f => (double)f.Ms).Order().ToArray();
            var total = sorted.Sum();
            var mean = total / sorted.Length;
            var (step, stutters, smooth) = (0.0, 0, (double)frames[0].Ms);
            for (var i = 1; i < frames.Count; i++)
            {
                double ms = frames[i].Ms;
                step += Math.Abs(ms - frames[i - 1].Ms);
                // A mesma regra do painel: bem acima do ritmo do momento e longo o bastante para ser percebido.
                if (ms > 2.5 * smooth && ms >= 10) stutters++;
                smooth += (Math.Min(ms, 4 * smooth) - smooth) * 0.05;
            }

            var gpu = frames.Where(f => !float.IsNaN(f.Gpu)).ToList();
            var measured = gpu.Count > frames.Count / 2 && gpu.Sum(f => (double)f.Gpu) > 0;
            var shown = frames.Where(f => !float.IsNaN(f.Shown)).Select(f => (double)f.Shown).ToList();
            return new()
            {
                Frames = sorted.Length, Seconds = total / 1000, AverageFps = 1000 / mean, MedianFps = 1000 / Percentile(sorted, 0.5), Low1 = 1000 / Percentile(sorted, 0.99), Low01 = sorted.Length < 2000 ? null : 1000 / Percentile(sorted, 0.999),
                MeanMs = mean, P95Ms = Percentile(sorted, 0.95), P99Ms = Percentile(sorted, 0.99), WorstMs = sorted[^1], DeviationMs = Math.Sqrt(sorted.Sum(m => (m - mean) * (m - mean)) / sorted.Length),
                StepMs = step / (frames.Count - 1), StuttersPerMinute = stutters / (total / 60_000),
                GpuBusyMs = measured ? gpu.Average(f => (double)f.Gpu) : null, GpuBusyPercent = measured ? Math.Min(100, 100 * gpu.Sum(f => (double)f.Gpu) / gpu.Sum(f => (double)f.Ms)) : null,
                UntilDisplayedMs = shown.Count > frames.Count / 2 ? shown.Average() : null, PresentMode = _modes.Count == 0 ? null : _modes.MaxBy(m => m.Value).Key, Runtime = _runtimes.Count == 0 ? null : _runtimes.MaxBy(m => m.Value).Key,
            };
        }
    }

    /// <summary>Posto mais próximo: o menor valor que cobre a fração pedida dos quadros.</summary>
    internal static double Percentile(double[] sorted, double fraction) => sorted[Math.Clamp((int)Math.Ceiling(fraction * sorted.Length) - 1, 0, sorted.Length - 1)];
}

/// <summary>Médias dos sensores durante uma captura.</summary>
public sealed record CaptureReadings
{
    public double? CpuPercent { get; init; }

    /// <summary>Média do núcleo lógico mais ocupado. Um jogo pode ser limitado por um só, com o total baixo.</summary>
    public double? BusiestThread { get; init; }

    /// <summary>Uso do processador fora do jogo, o que inclui o Windows e o próprio T9Boost.</summary>
    public double? OtherCpu { get; init; }
    public double? CpuTemperature { get; init; }
    public double? CpuMaximum { get; init; }
    public double? CpuLimit { get; init; }
    public double? CpuMhz { get; init; }
    public bool IsEffectiveClock { get; init; }
    public double? CpuWatts { get; init; }
    public double? CpuThrottled { get; init; }
    public double? GpuPercent { get; init; }
    public double? GpuTemperature { get; init; }
    public double? GpuMaximum { get; init; }
    public double? GpuLimit { get; init; }
    public double? GpuMhz { get; init; }
    public double? GpuWatts { get; init; }
    public double? GpuThrottled { get; init; }
    public double? VideoMemoryPercent { get; init; }
    public double? MemoryPercent { get; init; }
    public long? MemoryAvailable { get; init; }
    public double? PagesPerSecond { get; init; }

    public static CaptureReadings Of(IReadOnlyList<LiveSample> samples)
    {
        if (samples.Count == 0) return new();
        double? Share(Func<LiveSample, bool?> flag) => samples.Any(s => flag(s) is not null) ? 100.0 * samples.Count(s => flag(s) == true) / samples.Count(s => flag(s) is not null) : null;
        var effective = samples.Any(s => s.CpuEffectiveMhz is not null);
        return new()
        {
            CpuPercent = samples.Average(s => s.CpuPercent), BusiestThread = samples.Average(s => s.CpuThreads.Count > 0 ? s.CpuThreads.Max() : (double?)null),
            CpuTemperature = samples.Average(s => s.CpuTemperature), CpuMaximum = samples.Max(s => s.CpuTemperature), CpuLimit = samples[^1].CpuLimit?.Celsius,
            CpuMhz = samples.Average(s => effective ? s.CpuEffectiveMhz : s.CpuMhz), IsEffectiveClock = effective, CpuWatts = samples.Average(s => s.CpuWatts), CpuThrottled = Share(s => s.CpuThrottling),
            GpuPercent = samples.Average(s => s.GpuPercent), GpuTemperature = samples.Average(s => s.GpuTemperature), GpuMaximum = samples.Max(s => s.GpuTemperature), GpuLimit = samples[^1].GpuLimit?.Celsius,
            GpuMhz = samples.Average(s => s.GpuMhz), GpuWatts = samples.Average(s => s.GpuWatts), GpuThrottled = Share(s => s.GpuThrottling),
            VideoMemoryPercent = samples.Average(s => s.GpuMemoryTotalBytes > 0 ? 100 * s.GpuMemoryUsedBytes / s.GpuMemoryTotalBytes : null),
            MemoryPercent = samples.Average(s => s.Memory?.UsedPercent), MemoryAvailable = samples.Min(s => s.Memory?.Available), PagesPerSecond = samples.Average(s => s.PagesInputPerSecond),
        };
    }
}

/// <summary>O que precisa ser igual para dois resultados poderem ser comparados.</summary>
public sealed record CaptureConditions
{
    public string Processor { get; init; } = "";
    public string VideoCard { get; init; } = "";
    public string? Driver { get; init; }
    public long Memory { get; init; }
    public string? Windows { get; init; }
    public string? Game { get; init; }
    public string? Resolution { get; init; }
    public string PowerPlan { get; init; } = "";
    public string Scenario { get; init; } = "";
    public IReadOnlyDictionary<string, string> Video { get; init; } = new Dictionary<string, string>();

    /// <summary>O que mudou no computador ou no jogo. Vazio quando os resultados ainda valem.</summary>
    public IReadOnlyList<string> ChangesTo(CaptureConditions now)
    {
        List<string> changes = [];
        if (Processor != now.Processor) changes.Add("processador");
        if (VideoCard != now.VideoCard) changes.Add("placa de vídeo");
        if (Memory != now.Memory) changes.Add("memória");
        if (Driver != now.Driver) changes.Add("driver de vídeo");
        if (Game != now.Game) changes.Add("versão do jogo");
        if (Windows != now.Windows) changes.Add("versão do Windows");
        return changes;
    }
}

public sealed record Cs2Capture
{
    public required string Id { get; init; }
    public DateTime StartedUtc { get; init; }
    public required FrameMetrics Frames { get; init; }
    public CaptureReadings Readings { get; init; } = new();
    public CaptureConditions Conditions { get; init; } = new();

    /// <summary>Por que esta captura não conta. Nulo quando ela é válida.</summary>
    public string? Problem { get; init; }

    /// <param name="planned">Duração pedida, em segundos.</param>
    public static string? Validate(FrameMetrics? frames, int pauses, double planned, bool keptFocus, CaptureReadings readings) =>
        readings is { CpuMaximum: { } cpu, CpuLimit: { } limit } && cpu >= limit ? "O processador chegou ao limite térmico."
        : readings is { GpuMaximum: { } gpu, GpuLimit: { } ceiling } && gpu >= ceiling ? "A placa de vídeo chegou ao limite térmico."
        : !keptFocus ? "O jogo perdeu o primeiro plano durante a captura."
        : frames is null ? "O jogo não apresentou quadros suficientes."
        : pauses > 0 ? "Houve uma pausa de mais de um segundo: carregamento, menu ou jogo minimizado."
        // O Windows entrega os quadros em blocos de cerca de um segundo: a borda da captura pode variar isso.
        : frames.Seconds < planned - Math.Max(planned * 0.1, 1.5) ? "O jogo ficou sem apresentar quadros durante parte da captura." : null;
}
