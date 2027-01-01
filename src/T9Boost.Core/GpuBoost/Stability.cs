using T9Boost.Core.Cs2;

namespace T9Boost.Core.GpuBoost;

/// <summary>Um instante da partida. O que não foi medido fica nulo.</summary>
public sealed record MatchTick(double Seconds)
{
    public double? Gpu { get; init; }
    public double? Fps { get; init; }

    /// <summary>Resposta do roteador de casa. Nulo com <see cref="RouterLost"/> é pedido sem resposta.</summary>
    public double? RouterMs { get; init; }
    public bool RouterLost { get; init; }

    /// <summary>Resposta do primeiro equipamento do provedor, depois do roteador.</summary>
    public double? ProviderMs { get; init; }

    /// <summary>Maior parte de um núcleo ocupada por interrupções e DPCs dos drivers.</summary>
    public double? DriverPercent { get; init; }
}

public enum LagCause
{
    Measuring,
    None,

    /// <summary>Entre o PC e o roteador.</summary>
    Home,

    /// <summary>Depois do roteador.</summary>
    Provider,
    Rendering,
    Both,
}

public sealed record StabilityReport
{
    public LagCause Cause { get; init; }
    public string Summary { get; init; } = "Medindo a partida.";
    public double? RouterMs { get; init; }
    public double? RouterJitter { get; init; }
    public double? RouterLoss { get; init; }
    public double? ProviderMs { get; init; }
    public double? ProviderJitter { get; init; }
    public double? DriverPercent { get; init; }

    /// <summary>Quanto a resposta do roteador acompanha o uso da placa, de -1 a 1.</summary>
    public double? Correlation { get; init; }
}

/// <summary>
/// Últimos dois minutos da partida, para separar problema de rede de problema de imagem. Só afirma o que as leituras mostram: a resposta
/// do servidor do jogo não é medida por aqui, e o próprio jogo a mostra.
/// </summary>
public sealed class MatchStability(double seconds = 120)
{
    private const int Needed = 15;

    /// <summary>Um núcleo tão ocupado por drivers já atrasa o som, o mouse e os quadros.</summary>
    private const double BusyDrivers = 30;

    private readonly Queue<MatchTick> _ticks = new();

    public void Add(MatchTick tick)
    {
        _ticks.Enqueue(tick);
        while (tick.Seconds - _ticks.Peek().Seconds > seconds) _ticks.Dequeue();
    }

    public void Clear() => _ticks.Clear();

    public StabilityReport Report(double target = ControlOptions.DefaultTarget) => Report([.. _ticks], target);

    public static StabilityReport Report(IReadOnlyList<MatchTick> ticks, double target)
    {
        var asked = ticks.Where(t => t.RouterLost || t.RouterMs is not null).ToList();
        var router = new NetworkReport().WithReplies([.. asked.Select(t => t.RouterMs)]);
        var provider = new NetworkReport().WithReplies([.. ticks.Where(t => t.ProviderMs is not null).Select(t => t.ProviderMs)]);
        var report = new StabilityReport
        {
            RouterMs = router.AverageMs, RouterJitter = router.JitterMs, RouterLoss = router.LossPercent, ProviderMs = provider.AverageMs, ProviderJitter = provider.JitterMs,
            DriverPercent = ticks.Average(t => t.DriverPercent), Correlation = Correlate(ticks),
        };
        var playing = ticks.Where(t => t.Fps is > 0).ToList();
        if (playing.Count < Needed) return report;

        var usual = Median(playing.Select(t => t.Fps!.Value));
        var drops = playing.Count(t => t.Fps < usual * 0.7);
        var gpu = playing.Average(t => t.Gpu);
        var full = gpu >= Math.Max(97, target + 2);
        var rendering = full || drops >= Math.Max(2, playing.Count * 0.04);
        var home = asked.Count >= Needed && router.AverageMs is not null && (asked.Count(t => t.RouterLost) >= Math.Max(2, asked.Count * 0.02) || Spikes(asked.Select(t => t.RouterMs), 15, 4) >= 3);
        var beyond = !home && Spikes(ticks.Select(t => t.ProviderMs), 40, 2.5) >= 3;
        var together = report.Correlation >= 0.5;
        var picture = full ? $"a placa de vídeo está cheia, em {gpu:0}%" : "o FPS caiu em alguns momentos";
        var drivers = report.DriverPercent >= BusyDrivers ? $" Drivers do Windows ocupam {report.DriverPercent:0}% de um núcleo: atualize os drivers de vídeo e de rede." : "";
        var (cause, summary) = (home || beyond, rendering) switch
        {
            (true, true) => (LagCause.Both, $"Rede e imagem oscilaram: {picture} e {(home ? "a conexão com o roteador falhou" : "o provedor demorou a responder")}.{(home && together ? " Os dois pioram juntos." : "")}"),
            (true, false) => home ? (LagCause.Home, "A imagem está estável. A oscilação é da rede, entre este PC e o roteador.") : (LagCause.Provider, "A imagem está estável. A oscilação é da rede, depois do roteador: é do provedor."),
            (false, true) => (LagCause.Rendering, asked.Count >= Needed && router.AverageMs is not null ? $"A rede de casa está estável. O problema é de imagem: {picture}." : $"O problema é de imagem: {picture}."),
            _ => (LagCause.None, asked.Count >= Needed && router.AverageMs is not null ? "Imagem e rede de casa estáveis." : "Imagem estável."),
        };
        return report with { Cause = cause, Summary = summary + drivers };
    }

    /// <summary>Respostas muito acima do costume deste computador.</summary>
    private static int Spikes(IEnumerable<double?> replies, double atLeast, double times)
    {
        var values = replies.OfType<double>().ToList();
        if (values.Count < Needed) return 0;
        var usual = Median(values);
        return values.Count(v => v > Math.Max(usual * times, usual + atLeast));
    }

    private static double Median(IEnumerable<double> values)
    {
        var sorted = values.Order().ToArray();
        return sorted[sorted.Length / 2];
    }

    /// <summary>Correlação de Pearson entre o uso da placa e a resposta do roteador.</summary>
    private static double? Correlate(IReadOnlyList<MatchTick> ticks)
    {
        var pairs = ticks.Where(t => t is { Gpu: not null, RouterMs: not null }).Select(t => (X: t.Gpu!.Value, Y: t.RouterMs!.Value)).ToList();
        if (pairs.Count < Needed) return null;
        var (x, y) = (pairs.Average(p => p.X), pairs.Average(p => p.Y));
        var (dx, dy) = (pairs.Sum(p => (p.X - x) * (p.X - x)), pairs.Sum(p => (p.Y - y) * (p.Y - y)));
        return dx < 1e-6 || dy < 1e-6 ? null : pairs.Sum(p => (p.X - x) * (p.Y - y)) / Math.Sqrt(dx * dy);
    }
}

/// <summary>Um lado da comparação: a mesma cena, com ou sem o limite.</summary>
public sealed record GpuMeasure
{
    public int Limit { get; init; }
    public double Fps { get; init; }
    public double? Low1 { get; init; }
    public double P99Ms { get; init; }

    /// <summary>Diferença média entre um quadro e o seguinte.</summary>
    public double StepMs { get; init; }
    public double? Gpu { get; init; }
    public double? RouterMs { get; init; }
    public double? RouterLoss { get; init; }

    public static GpuMeasure Of(int limit, FrameMetrics frames, CaptureReadings readings, StabilityReport network) => new()
    {
        Limit = limit, Fps = frames.AverageFps, Low1 = frames.Low1, P99Ms = frames.P99Ms, StepMs = frames.StepMs, Gpu = readings.GpuPercent, RouterMs = network.RouterMs, RouterLoss = network.RouterLoss,
    };
}

public enum GpuVerdict
{
    /// <summary>Quadros mais regulares ou 1% low melhor.</summary>
    Better,

    /// <summary>A placa saiu da saturação sem mudar a fluidez medida.</summary>
    Same,
    Worse,
}

public sealed record GpuComparison(DateTime MeasuredUtc, GpuMeasure Before, GpuMeasure After)
{
    /// <summary>Diferenças menores do que isto se confundem com a variação normal entre duas medidas.</summary>
    private const double Noise = 0.05;

    /// <summary>
    /// O FPS médio cai por definição ao limitar: quem decide é a fluidez. Uma piora só é afirmada quando o 1% low e o percentil 99 concordam.
    /// </summary>
    public GpuVerdict Verdict =>
        After.P99Ms > Before.P99Ms * (1 + Noise) && After.Low1 is { } low && Before.Low1 is { } was && low < was * (1 - Noise) ? GpuVerdict.Worse
        : After.P99Ms < Before.P99Ms * (1 - Noise) || After.StepMs < Before.StepMs * (1 - 2 * Noise) ? GpuVerdict.Better : GpuVerdict.Same;

    public string Summary => Verdict switch
    {
        GpuVerdict.Worse => "O limite deixou os quadros lentos mais lentos nesta cena, e foi retirado.",
        GpuVerdict.Better => $"Com {After.Limit} FPS de limite, os quadros ficaram mais regulares{Usage}.",
        _ => $"Com {After.Limit} FPS de limite, a fluidez medida foi a mesma{Usage}.",
    };

    private string Usage => After.Gpu is { } now && Before.Gpu is { } was ? $", com a placa em {now:0}% em vez de {was:0}%" : "";
}

public sealed record GpuBoostSettings
{
    /// <summary>Nada é limitado antes de o usuário ligar.</summary>
    public bool Enabled { get; init; }
    public int Target { get; init; } = ControlOptions.DefaultTarget;

    /// <summary>Último limite que manteve a placa na meta; zero quando nenhum é preciso.</summary>
    public int Limit { get; init; }

    /// <summary>Placa, driver e meta em que <see cref="Limit"/> e <see cref="Follows"/> foram obtidos. Se mudarem, não valem mais.</summary>
    public string Conditions { get; init; } = "";

    /// <summary>O jogo aberto obedece a uma mudança de limite neste driver? Nulo enquanto não foi provado.</summary>
    public bool? Follows { get; init; }

    /// <summary>Aberto já com o limite gravado, o jogo o respeita? Nulo enquanto não foi medido.</summary>
    public bool? Opens { get; init; }

    /// <summary>Medida sem limite à espera da medida com ele, quando o jogo precisa ser reaberto.</summary>
    public GpuMeasure? Before { get; init; }
    public GpuComparison? Comparison { get; init; }

    public GpuBoostSettings Clamped() => this with { Target = Math.Clamp(Target, ControlOptions.LowestTarget, ControlOptions.HighestTarget), Limit = Limit <= 0 ? 0 : Math.Clamp(Limit, GpuLimitManager.Minimum, GpuLimitManager.Maximum) };

    /// <summary>Descarta o que foi aprendido em outra placa ou outro driver. Uma meta nova invalida o limite, mas não o comportamento do driver.</summary>
    public GpuBoostSettings For(string machine)
    {
        var known = Conditions.Split('|');
        return known[0] != machine ? this with { Conditions = $"{machine}|{Target}", Limit = 0, Follows = null, Opens = null, Before = null, Comparison = null }
            : Conditions == $"{machine}|{Target}" ? this : this with { Conditions = $"{machine}|{Target}", Limit = 0, Before = null };
    }
}
