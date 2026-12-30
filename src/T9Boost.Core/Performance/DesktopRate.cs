namespace T9Boost.Core.Performance;

/// <summary>
/// Quadros por segundo do compositor do Windows, contados nos eventos que chegaram. Diferente de um jogo, o desktop só apresenta um quadro
/// quando algo muda na tela: um intervalo longo aqui é tela parada, e conta como tempo sem quadros. A conta usa os intervalos medidos pelo
/// Windows, e não a hora em que a leitura chegou, para a entrega em blocos não fazer o número oscilar.
/// </summary>
public sealed class DesktopRate(TimeProvider? clock = null)
{
    private const double WindowMs = 2000, EnoughMs = 1000;

    /// <summary>Atraso normal da entrega. Só o silêncio maior do que isto é tela parada.</summary>
    private const double DeliveryMs = 400;

    private sealed class Chain
    {
        public readonly Queue<double> Gaps = new();
        public double Total;
        public long Last;
    }

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Chain> _chains = [];

    /// <param name="chain">O Windows usa uma superfície para cada monitor.</param>
    /// <param name="gapMs">Tempo desde o quadro anterior da mesma superfície.</param>
    public void Add(string chain, double gapMs)
    {
        if (!double.IsFinite(gapMs) || gapMs < 0) return;
        lock (_gate)
        {
            if (!_chains.TryGetValue(chain, out var c)) _chains[chain] = c = new();
            c.Last = _clock.GetTimestamp();
            c.Gaps.Enqueue(gapMs);
            c.Total += gapMs;
            while (c.Gaps.Count > 1 && c.Total - c.Gaps.Peek() >= WindowMs) c.Total -= c.Gaps.Dequeue();
        }
    }

    /// <summary>
    /// Ritmo do monitor mais ativo: somar os monitores daria um número que nenhum deles mostra. Nulo enquanto não houver um segundo medido;
    /// zero só depois de já ter havido quadros e a tela parar.
    /// </summary>
    public double? Current
    {
        get
        {
            lock (_gate)
            {
                double? best = null;
                foreach (var c in _chains.Values)
                    if (RateOf(c) is { } rate && (best is null || rate > best)) best = rate;
                return best;
            }
        }
    }

    private double? RateOf(Chain c)
    {
        var silence = _clock.GetElapsedTime(c.Last).TotalMilliseconds;
        var age = silence > DeliveryMs ? silence : 0;
        if (age >= WindowMs) return 0;
        if (age + c.Total < EnoughMs) return null;
        var frames = 0;
        foreach (var gap in c.Gaps.Reverse())
        {
            if (age >= WindowMs) break;
            frames++;
            age += gap;
        }

        return 1000 * frames / Math.Min(age, WindowMs);
    }
}
