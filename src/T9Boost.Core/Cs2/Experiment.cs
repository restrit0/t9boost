namespace T9Boost.Core.Cs2;

public enum ExperimentStatus
{
    Running,
    Finished,
    Cancelled,

    /// <summary>O T9Boost ou o computador fechou no meio. O ajuste em teste foi desfeito.</summary>
    Interrupted,
}

public enum ExperimentOrder
{
    /// <summary>Alterna os dois lados: o efeito do aquecimento e do cenário se divide entre eles.</summary>
    Alternating,

    /// <summary>Um lado e depois o outro, com uma única reabertura do jogo.</summary>
    Simple,
}

/// <summary>Duração das etapas, ajustável pelo usuário dentro de limites que ainda dão um resultado útil.</summary>
public sealed record Cs2TestOptions
{
    public int CaptureSeconds { get; init; } = 60;
    public int WarmupSeconds { get; init; } = 30;
    public ExperimentOrder Order { get; init; } = ExperimentOrder.Alternating;
    public Cs2TestOptions Clamped() => this with { CaptureSeconds = Math.Clamp(CaptureSeconds, 30, 120), WarmupSeconds = Math.Clamp(WarmupSeconds, 10, 120) };
}

public sealed record ExperimentCapture(int Block, Cs2Capture Capture);

/// <summary>
/// Um teste A/B: A é o jogo como está e B é o jogo com a mudança. Gravado a cada passo, para que uma queda no meio seja percebida e desfeita.
/// </summary>
public sealed record Cs2Experiment
{
    public required string Id { get; init; }
    public DateTime StartedUtc { get; init; }
    public DateTime? FinishedUtc { get; init; }
    public required string OptimizationId { get; init; }
    public required string Name { get; init; }
    public required string Signature { get; init; }
    public TestGoal Goal { get; init; }
    public IReadOnlyList<SettingEdit> Edits { get; init; } = [];
    public string Scenario { get; init; } = "";
    public Cs2TestOptions Options { get; init; } = new();
    public ExperimentStatus Status { get; init; }
    public IReadOnlyList<ExperimentCapture> Captures { get; init; } = [];

    /// <summary>Comparação final: A é tudo como era antes do CS2 Boost e B são todas as mudanças aprovadas juntas.</summary>
    public bool IsFinal { get; init; }
    public Verdict Verdict { get; init; }
    public string Summary { get; init; } = "";
    public IReadOnlyList<MetricLine> Lines { get; init; } = [];

    /// <summary>A mudança continuou aplicada depois do teste, com o seu acordo.</summary>
    public bool Kept { get; init; }

    public IReadOnlyList<char> Blocks => Options.Order == ExperimentOrder.Alternating ? ['A', 'B', 'A', 'B'] : ['A', 'B'];
    public int CapturesPerBlock => Options.Order == ExperimentOrder.Alternating ? 2 : 3;
    public bool NeedsGameClosed => Edits.Any(e => e.NeedsGameClosed);

    /// <summary>Etapa atual, contada só pelas capturas válidas. Igual ao número de etapas quando o teste terminou.</summary>
    public int Block => Math.Min(Blocks.Count, Captures.Count(c => c.Capture.Problem is null) / CapturesPerBlock);
    public bool HasAllCaptures => Block == Blocks.Count;
    public char Side => Blocks[Math.Min(Block, Blocks.Count - 1)];
    public int RemainingInBlock => HasAllCaptures ? 0 : CapturesPerBlock - Captures.Count(c => c.Capture.Problem is null) % CapturesPerBlock;

    public Cs2Experiment With(Cs2Capture capture) => this with { Captures = [.. Captures, new(Block, capture)] };

    public IReadOnlyList<Cs2Capture> SideOf(char side) => [.. Captures.Where(c => c.Capture.Problem is null && Blocks[Math.Min(c.Block, Blocks.Count - 1)] == side).Select(c => c.Capture)];

    public Cs2Experiment Judge(Cs2Criteria criteria, DateTime now)
    {
        var result = Cs2Judge.Judge(Goal, SideOf('A'), SideOf('B'), criteria);
        return this with { Status = ExperimentStatus.Finished, FinishedUtc = now, Verdict = result.Verdict, Summary = result.Summary, Lines = result.Lines };
    }

    public Cs2Experiment Close(ExperimentStatus status, DateTime now) =>
        this with { Status = status, FinishedUtc = now, Verdict = Verdict.Inconclusive, Summary = IsFinal ? "A comparação não terminou. As otimizações aprovadas continuam em vigor." : status == ExperimentStatus.Interrupted ? "O teste foi interrompido e a mudança foi desfeita." : "O teste foi cancelado e a mudança foi desfeita." };

    /// <summary>Estimativa sem contar o tempo de abrir o jogo e carregar o cenário.</summary>
    public TimeSpan Remaining => TimeSpan.FromSeconds((Blocks.Count - Block) * Options.WarmupSeconds + (Blocks.Count * CapturesPerBlock - Captures.Count(c => c.Capture.Problem is null)) * Options.CaptureSeconds);
}
