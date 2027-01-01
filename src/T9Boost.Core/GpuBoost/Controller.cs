namespace T9Boost.Core.GpuBoost;

/// <summary>Tempos em segundos e folgas em pontos percentuais do controle. Motivos em docs/GPU-BOOST.md.</summary>
public sealed record ControlOptions
{
    public const int LowestTarget = 70, HighestTarget = 95, DefaultTarget = 85;

    public double Target { get; init; } = DefaultTarget;

    /// <summary>Acima da meta mais isto, a placa está saturando. Abaixo da meta menos <see cref="Recovery"/>, há folga. No meio, nada muda.</summary>
    public double Tolerance { get; init; } = 4;
    public double Recovery { get; init; } = 6;

    /// <summary>Quanto a saturação e a folga precisam durar para valer.</summary>
    public double SaturationSeconds { get; init; } = 10;
    public double MarginSeconds { get; init; } = 20;

    /// <summary>Depois de uma mudança, as leituras ainda misturam o antes e o depois.</summary>
    public double SettleSeconds { get; init; } = 4;
    public double BetweenIncreases { get; init; } = 30;

    /// <summary>Por quanto tempo não se volta a um limite que acabou de saturar a placa.</summary>
    public double RetrySeconds { get; init; } = 300;

    /// <summary>Abaixo disto, limitar já atrapalha mais do que ajuda.</summary>
    public int MinimumFps { get; init; } = 60;

    public double MaximumGap { get; init; } = 6;

    /// <summary>Espera antes de falar de novo com um driver que falhou.</summary>
    public double DriverRetrySeconds { get; init; } = 30;
}

public enum LimitReason
{
    Saturated,
    Margin,
}

public sealed record LimitDecision(int Limit, LimitReason Reason, double Gpu, double Fps)
{
    /// <summary>O FPS que poria a placa na meta nesta cena, de uma vez, para quem vai digitá-lo no jogo.</summary>
    public int Sustainable(ControlOptions options, int ceiling = 0)
    {
        var fps = Math.Clamp((int)Math.Floor(Fps * options.Target / Math.Max(Gpu, 1)), options.MinimumFps, GpuLimitManager.Maximum);
        return ceiling > 0 ? Math.Min(fps, ceiling) : fps;
    }
}

/// <summary>
/// Decide o limite de FPS pelas médias móveis do uso da placa. Desce em passos curtos quando a saturação persiste, sobe devagar quando há
/// folga e fica parado entre os dois. Só decide: quem grava informa por <see cref="Applied"/> o que ficou em vigor.
/// </summary>
public sealed class FrameLimitController(ControlOptions options)
{
    private readonly Queue<(double Seconds, double Gpu, double Fps)> _ticks = new();
    private double _last = double.NegativeInfinity, _settled = double.NegativeInfinity, _changed = double.NegativeInfinity, _blockedUntil = double.NegativeInfinity;
    private int _blocked, _raisedFrom;

    /// <summary>Limite em vigor; zero quando não há.</summary>
    public int Limit { get; private set; }

    /// <summary>Teto que a pessoa já usava; zero quando não há. O controle nunca passa dele.</summary>
    public int Ceiling { get; init; }

    public double? Gpu => _ticks.Count == 0 ? null : _ticks.Average(t => t.Gpu);
    public double? Fps => _ticks.Count == 0 ? null : _ticks.Average(t => t.Fps);

    /// <summary>A placa satura mesmo no menor limite aceito: só os gráficos do jogo resolvem.</summary>
    public bool IsAtMinimum { get; private set; }

    /// <summary>O jogo está no limite, e não abaixo dele por outro motivo.</summary>
    public bool IsHeld => Limit > 0 && Fps >= Limit * 0.97;

    /// <param name="gpu">Uso da placa, em porcentagem. Nulo, como o FPS, quando o jogo não está à frente ou não foi medido.</param>
    public LimitDecision? Add(double seconds, double? gpu, double? fps)
    {
        var measured = gpu is not null && fps is > 0;
        if (!measured || seconds - _last > options.MaximumGap) _ticks.Clear();
        _last = seconds;
        if (gpu is null || !measured || seconds < _settled) return null;
        _ticks.Enqueue((seconds, gpu.Value, fps!.Value));
        while (seconds - _ticks.Peek().Seconds > options.MarginSeconds + 1) _ticks.Dequeue();
        return Reduce(seconds) ?? Increase(seconds);
    }

    /// <summary>O limite que passou a valer. As médias recomeçam: elas descreviam o anterior.</summary>
    public void Applied(int limit, double seconds)
    {
        _raisedFrom = limit > Limit ? Limit : 0;
        Limit = limit;
        (_changed, _settled) = (seconds, seconds + options.SettleSeconds);
        IsAtMinimum = false;
        _ticks.Clear();
    }

    private LimitDecision? Reduce(double seconds)
    {
        if (Window(seconds, options.SaturationSeconds) is not { } w || w.Gpu <= options.Target + options.Tolerance || w.Above < 0.7) return null;
        // Subir até aqui foi demais: volta ao que servia e não tenta de novo tão cedo, para não ficar indo e voltando.
        if (_raisedFrom > 0 && seconds - _changed < options.BetweenIncreases)
        {
            (_blocked, _blockedUntil) = (Limit, seconds + options.RetrySeconds);
            return new(_raisedFrom, LimitReason.Saturated, w.Gpu, w.Fps);
        }

        var from = Limit > 0 ? Math.Min(Limit, w.Fps) : w.Fps;
        var limit = Math.Clamp((int)Math.Floor(from * Math.Clamp(options.Target / w.Gpu, 0.9, 0.98)), Math.Min(options.MinimumFps, GpuLimitManager.Maximum), GpuLimitManager.Maximum);
        IsAtMinimum = limit >= from;
        return IsAtMinimum || Limit > 0 && limit >= Limit ? null : new(limit, LimitReason.Saturated, w.Gpu, w.Fps);
    }

    private LimitDecision? Increase(double seconds)
    {
        if (Limit == 0 || seconds - _changed < options.BetweenIncreases || Window(seconds, options.MarginSeconds) is not { } w || w.Gpu >= options.Target - options.Recovery) return null;
        // Abaixo do limite por outro motivo, como o processador: subir não daria nenhum quadro a mais.
        if (w.Fps < Limit * 0.97) return null;
        var limit = (int)Math.Ceiling(Limit * Math.Clamp(options.Target / Math.Max(w.Gpu, 1), 1.02, 1.06));
        if (seconds < _blockedUntil)
        {
            // Só uma cena claramente mais leve justifica subir antes da hora, e ainda abaixo do que saturou.
            if (w.Gpu >= options.Target - 2 * options.Recovery) return null;
            limit = Math.Min(limit, _blocked - 1);
        }

        if (Ceiling > 0) limit = Math.Min(limit, Ceiling);
        limit = Math.Min(limit, GpuLimitManager.Maximum);
        return limit <= Limit ? null : new(limit, LimitReason.Margin, w.Gpu, w.Fps);
    }

    /// <summary>Médias do fim da janela; nulo enquanto ela não cobre o tempo pedido.</summary>
    private (double Gpu, double Fps, double Above)? Window(double seconds, double length)
    {
        var ticks = _ticks.Where(t => seconds - t.Seconds <= length).ToList();
        if (ticks.Count < 4 || seconds - ticks[0].Seconds < length * 0.8) return null;
        return (ticks.Average(t => t.Gpu), ticks.Average(t => t.Fps), ticks.Count(t => t.Gpu > options.Target) / (double)ticks.Count);
    }
}

/// <summary>Confere, pelo FPS medido, se o jogo aberto obedeceu a uma mudança de limite. Gravar no driver não prova isso.</summary>
/// <param name="previous">Limite anterior; zero quando não havia.</param>
public sealed class LimitVerifier(int previous, int limit, double seconds, double settle = 5)
{
    private const int Needed = 6, Patience = 30;
    private readonly List<double> _rates = [];

    /// <summary>Verdadeiro quando o jogo obedeceu, falso quando ignorou e nulo enquanto não dá para saber.</summary>
    public bool? Follows { get; private set; }

    /// <summary>Não há mais o que esperar: já se sabe, ou a cena não permitiu concluir.</summary>
    public bool IsDone { get; private set; }

    public void Add(double now, double? fps)
    {
        if (IsDone || now - seconds < settle || fps is not > 0) return;
        _rates.Add(fps.Value);
        if (_rates.Count < Needed) return;
        var rate = _rates.TakeLast(Needed).Order().ElementAt(Needed / 2);
        if (previous == 0 || limit < previous)
            Follows = rate > limit * 1.04 ? false : rate >= limit * 0.97 ? true : null;
        else
            Follows = rate > previous * 1.015 ? true : limit >= previous * 1.03 && rate >= previous * 0.99 ? false : null;
        IsDone = Follows is not null || _rates.Count >= Patience;
    }
}

/// <summary>
/// Confere, pelo FPS medido, se o jogo respeita o limite com que foi aberto. Um limite gravado no driver não é dado como aplicado sem isto.
/// Nos menus o jogo usa um limite próprio, menor, e nada se conclui.
/// </summary>
public sealed class OpeningVerifier(int limit)
{
    private const int Needed = 6;
    private int _over, _held;

    public bool? Obeys { get; private set; }

    public void Add(double? fps)
    {
        if (Obeys is not null || fps is not > 0) return;
        _over = fps > limit * 1.06 ? _over + 1 : 0;
        _held = fps >= limit * 0.97 && fps <= limit * 1.03 ? _held + 1 : 0;
        if (_over >= Needed) Obeys = false;
        else if (_held >= Needed) Obeys = true;
    }
}

/// <summary>
/// Para o driver que só lê o limite na abertura do jogo: aprende durante a partida o maior FPS que manteria a placa na meta, para a próxima.
/// </summary>
public sealed class SustainableEstimator(ControlOptions options)
{
    private const int Needed = 60, Kept = 7200;
    private readonly List<(double Gpu, double Fps)> _samples = [];

    public void Add(double? gpu, double? fps)
    {
        if (gpu is not >= 0 || fps is not > 0 || _samples.Count >= Kept) return;
        _samples.Add((gpu.Value, fps.Value));
    }

    /// <param name="previous">Limite com que a partida foi jogada; zero quando não havia.</param>
    /// <returns>Limite para a próxima partida, zero quando nenhum é preciso, ou nulo sem leituras suficientes.</returns>
    public int? Next(int previous, int ceiling = 0)
    {
        if (_samples.Count < Needed) return null;
        var saturated = _samples.Count(s => s.Gpu > options.Target + options.Tolerance) / (double)_samples.Count;
        if (previous == 0 && saturated < 0.1) return 0;
        // Só cenas com a placa trabalhando: em uso baixo ela reduz a própria frequência, e a conta não valeria.
        var rates = _samples.Where(s => s.Gpu >= 50).Select(s => s.Fps * options.Target / s.Gpu).Order().ToList();
        if (rates.Count < Needed) return previous;
        // As cenas pesadas mandam: o quinto mais lento é o que precisa caber na meta.
        var rate = rates[(int)(rates.Count * 0.2)];
        if (previous > 0) rate = Math.Clamp(rate, previous * 0.9, previous * 1.06);
        if (ceiling > 0) rate = Math.Min(rate, ceiling);
        return (int)Math.Clamp(rate, options.MinimumFps, GpuLimitManager.Maximum);
    }
}

/// <summary>Procura, com o jogo aberto em uma cena, o maior limite que mantém a placa na meta.</summary>
public sealed class CalibrationSearch(ControlOptions options, int ceiling = 0)
{
    private const int Steps = 8;
    private const double Below = 3, Above = 2;
    private int _saturated = int.MaxValue, _steps;

    /// <summary>Melhor limite já provado; nulo enquanto nenhum couber na meta.</summary>
    public int? Best { get; private set; }

    /// <param name="limit">Limite em teste; zero na primeira medida, sem limite.</param>
    /// <returns>Próximo limite a medir, ou nulo quando a procura terminou.</returns>
    public int? Next(int limit, double gpu, double fps)
    {
        _steps++;
        var fits = gpu <= options.Target + Above;
        if (limit == 0 && fits) return null;
        if (limit > 0 && fits) Best = Math.Max(Best ?? 0, limit);
        else if (limit > 0) _saturated = Math.Min(_saturated, limit);
        // Dentro da meta, ou abaixo dela por outro motivo que não o limite.
        if (_steps > Steps || limit > 0 && fits && (gpu >= options.Target - Below || fps < limit * 0.97)) return null;
        var from = limit == 0 ? fps : Math.Min(limit, fits ? limit : fps);
        var next = (int)Math.Round(from * (fits ? Math.Clamp(options.Target / Math.Max(gpu, 1), 1.01, 1.12) : Math.Clamp(options.Target / gpu, 0.85, 0.985)));
        if (next >= _saturated) next = (limit + _saturated) / 2;
        if (ceiling > 0) next = Math.Min(next, ceiling);
        next = Math.Clamp(next, options.MinimumFps, GpuLimitManager.Maximum);
        return next == limit || next == Best || fits && next < limit ? null : next;
    }
}
