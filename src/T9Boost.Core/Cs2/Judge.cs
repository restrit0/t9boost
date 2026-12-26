using System.Globalization;

namespace T9Boost.Core.Cs2;

public enum Verdict
{
    Untested,
    Beneficial,
    NoBenefit,
    Regression,
    Inconclusive,
    Incompatible,
}

public enum TestGoal
{
    /// <summary>Mais FPS, na média ou no 1% low.</summary>
    Performance,

    /// <summary>Quadros mais regulares, mesmo com menos FPS médio.</summary>
    Stability,

    /// <summary>Menos tempo entre a entrega do quadro e a tela.</summary>
    Latency,

    /// <summary>Menos calor sem perder fluidez.</summary>
    Thermal,
}

/// <summary>Quanto uma mudança precisa provar para ficar. Os valores podem ser ajustados pelo usuário.</summary>
public sealed record Cs2Criteria
{
    public double AverageGain { get; init; } = 3;
    public double LowGain { get; init; } = 5;

    /// <summary>Piora que reprova uma mudança, em porcentagem.</summary>
    public double Regression { get; init; } = 3;

    /// <summary>Aumento de temperatura que reprova uma mudança, em graus.</summary>
    public double ThermalRise { get; init; } = 5;

    public Cs2Criteria Clamped() => new() { AverageGain = Math.Clamp(AverageGain, 1, 20), LowGain = Math.Clamp(LowGain, 1, 30), Regression = Math.Clamp(Regression, 1, 10), ThermalRise = Math.Clamp(ThermalRise, 1, 15) };
}

/// <param name="Change">Diferença entre as medianas: em porcentagem, ou em graus para temperaturas.</param>
/// <param name="Noise">Maior variação entre capturas iguais, na mesma unidade.</param>
/// <param name="IsBetter">Nulo quando a diferença não passa da variação natural.</param>
public sealed record MetricLine(string Name, double Before, double After, string Unit, double Change, double Noise, bool? IsBetter)
{
    private static readonly CultureInfo Portuguese = CultureInfo.GetCultureInfo("pt-BR");
    private bool IsTemperature => Unit == "°C";
    public string BeforeText => Text(Before);
    public string AfterText => Text(After);
    // Uma porcentagem de uso muda em pontos: de 2% para 12% são 10 pontos, e não 500%.
    public string ChangeText => Unit == "%" ? (After - Before).ToString("+0.0;-0.0;0", Portuguese) + " pontos" : IsTemperature ? Change.ToString("+0.0;-0.0;0", Portuguese) + " °C" : Change.ToString("+0.0;-0.0;0", Portuguese) + "%";
    private string Text(double value) => value.ToString(Unit == "ms" ? "0.00" : "0.#", Portuguese) + " " + Unit;
}

public sealed record ExperimentResult(Verdict Verdict, string Summary, IReadOnlyList<MetricLine> Lines);

/// <summary>
/// Decide se uma mudança fica. Compara medianas de capturas repetidas e só reconhece uma diferença maior do que a variação natural
/// entre capturas iguais. Uma piora relevante sempre vence um ganho.
/// </summary>
public static class Cs2Judge
{
    public const int MinimumCaptures = 3;

    public static ExperimentResult Judge(TestGoal goal, IReadOnlyList<Cs2Capture> before, IReadOnlyList<Cs2Capture> after, Cs2Criteria criteria)
    {
        before = [.. before.Where(c => c.Problem is null)];
        after = [.. after.Where(c => c.Problem is null)];
        if (before.Count < MinimumCaptures || after.Count < MinimumCaptures) return new(Verdict.Inconclusive, "Faltaram capturas válidas: são necessárias pelo menos três de cada lado.", []);
        var reference = before[0].Conditions;
        var changed = before.Concat(after).SelectMany(c => reference.ChangesTo(c.Conditions)).Distinct().ToList();
        if (changed.Count > 0) return new(Verdict.Inconclusive, $"O teste não pode ser comparado: mudou {string.Join(", ", changed)} no meio dele.", []);
        if (before.Concat(after).Any(c => c.Conditions.Resolution != reference.Resolution)) return new(Verdict.Inconclusive, "A resolução mudou durante o teste.", []);
        // A medição detalhada e a simples têm custos diferentes: misturá-las viraria um ganho ou uma perda que não existe.
        if (before.Concat(after).Select(c => c.Frames.PresentMode is null).Distinct().Count() > 1) return new(Verdict.Inconclusive, "Parte das capturas saiu sem os detalhes da placa de vídeo, e elas não podem ser comparadas entre si.", []);

        var average = Percent("FPS médio", "FPS", c => c.Frames.AverageFps, true)!;
        var low = Percent("1% low", "FPS", c => c.Frames.Low1, true);
        var tail = Percent("0,1% low", "FPS", c => c.Frames.Low01, true);
        var mean = Percent("Tempo de quadro", "ms", c => c.Frames.MeanMs, false);
        var step = Percent("Variação entre quadros", "ms", c => c.Frames.StepMs, false);
        // Perto de zero, uma diferença que ninguém percebe vira uma porcentagem enorme: só conta a partir de 5% do tempo de quadro.
        if (step is not null && Math.Abs(step.After - step.Before) < 0.05 * Math.Min(mean!.Before, mean.After)) step = step with { IsBetter = null };
        var shown = Percent("Entrega até a tela", "ms", c => c.Frames.UntilDisplayedMs, false);
        var cpu = Degrees("Temperatura do processador", c => c.Readings.CpuTemperature);
        var gpu = Degrees("Temperatura da placa de vídeo", c => c.Readings.GpuTemperature);
        List<MetricLine> lines = [.. new[] { average, low, tail, mean, step, shown, cpu, gpu }.OfType<MetricLine>()];
        // O uso dos componentes entra como informação, não como critério.
        lines.AddRange(new[] { Percent("Uso do processador", "%", c => c.Readings.CpuPercent, null), Percent("Uso da placa de vídeo", "%", c => c.Readings.GpuPercent, null) }.OfType<MetricLine>());

        if (Reproved() is { } problem) return new(Verdict.Regression, problem, lines);
        return goal switch
        {
            TestGoal.Stability => Decide([(step, 10, "menos variação entre quadros"), (low, criteria.LowGain, "no 1% low")], "Esta otimização melhorou a estabilidade dos frames."),
            TestGoal.Latency when shown is null => new(Verdict.Inconclusive, "O Windows não informou o tempo até a tela, e sem ele não há como provar menos latência.", lines),
            TestGoal.Latency => Decide([(shown, 5, "até a tela")], "Os quadros chegam mais rápido à tela com esta configuração."),
            TestGoal.Thermal => DecideThermal(),
            _ => Decide([(average, criteria.AverageGain, "de FPS médio"), (low, criteria.LowGain, "no 1% low")], "Esta otimização melhorou o desempenho."),
        };

        string? Reproved()
        {
            // Um limite de FPS ou o Reflex reduzem a média de propósito: nesses objetivos ela não reprova.
            if (goal == TestGoal.Performance && Worse(average, criteria.Regression)) return $"O FPS médio caiu {Math.Abs(average.Change):0.#}%.";
            // Com um limite, o 1% low cai junto com a média. Só é piora se ele ficou mais distante dela.
            var follows = goal is TestGoal.Stability or TestGoal.Thermal && low is not null && low.After / average.After >= low.Before / average.Before * (1 - criteria.Regression / 100);
            if (!follows && Worse(low, criteria.Regression)) return $"O 1% low caiu {Math.Abs(low!.Change):0.#}%.";
            if (goal != TestGoal.Latency && Worse(step, 15)) return $"Os quadros ficaram {step!.Change:0.#}% mais irregulares.";
            foreach (var (line, name, throttled) in new[] { (cpu, "O processador", (Func<Cs2Capture, double?>)(c => c.Readings.CpuThrottled)), (gpu, "A placa de vídeo", c => c.Readings.GpuThrottled) })
            {
                if (line is not null && line.Change >= criteria.ThermalRise && line.Change > line.Noise) return $"{name} esquentou {line.Change:0.#} °C a mais.";
                if (Median(after, throttled) - Median(before, throttled) > 5) return $"{name} passou mais tempo reduzido por temperatura.";
            }

            return null;
        }

        ExperimentResult Decide((MetricLine? Line, double Needed, string What)[] wanted, string success)
        {
            var proven = wanted.Where(w => w.Line is { IsBetter: true } l && Math.Abs(l.Change) >= w.Needed).ToList();
            if (proven.Count > 0) return new(Verdict.Beneficial, $"{success} Medido: {string.Join(" e ", proven.Select(p => $"{p.Line!.ChangeText} {p.What}"))}.", lines);
            // A variação entre capturas iguais já é maior do que o ganho procurado: este teste não conseguiria enxergá-lo.
            var known = wanted.Where(w => w.Line is not null).ToList();
            return known.Exists(w => w.Line!.Noise < w.Needed && Math.Abs(w.Line.Change) < w.Needed) && !known.Exists(w => Math.Abs(w.Line!.Change) >= w.Needed)
                ? new(Verdict.NoBenefit, "Esta configuração não apresentou melhora significativa.", lines)
                : new(Verdict.Inconclusive, "A diferença ficou dentro da variação natural entre capturas iguais. Repita com um cenário mais constante, como uma demo.", lines);
        }

        ExperimentResult DecideThermal()
        {
            if (cpu is null && gpu is null) return new(Verdict.Inconclusive, "Sem temperaturas não há como provar menos calor.", lines);
            var cooler = new[] { cpu, gpu }.OfType<MetricLine>().Where(l => l.IsBetter == true && l.Change <= -3).ToList();
            return cooler.Count > 0 ? new(Verdict.Beneficial, $"Menos calor comprovado: {string.Join(" e ", cooler.Select(c => $"{c.ChangeText} em {c.Name.ToLowerInvariant()}"))}.", lines) : new(Verdict.NoBenefit, "A temperatura não caiu o bastante.", lines);
        }

        static bool Worse(MetricLine? line, double limit) => line is { IsBetter: false } l && Math.Abs(l.Change) >= limit;

        MetricLine? Percent(string name, string unit, Func<Cs2Capture, double?> value, bool? higherIsBetter)
        {
            if (Values(before, value) is not { } a || Values(after, value) is not { } b || Middle(a) <= 0 || Middle(b) <= 0) return null;
            var change = 100 * (Middle(b) / Middle(a) - 1);
            var noise = Math.Max(100 * (a[^1] - a[0]) / Middle(a), 100 * (b[^1] - b[0]) / Middle(b));
            return new(name, Middle(a), Middle(b), unit, change, noise, higherIsBetter is not { } higher || Math.Abs(change) <= noise ? null : change > 0 == higher);
        }

        MetricLine? Degrees(string name, Func<Cs2Capture, double?> value)
        {
            if (Values(before, value) is not { } a || Values(after, value) is not { } b) return null;
            var change = Middle(b) - Middle(a);
            var noise = Math.Max(a[^1] - a[0], b[^1] - b[0]);
            return new(name, Middle(a), Middle(b), "°C", change, noise, Math.Abs(change) <= noise ? null : change < 0);
        }
    }

    internal static double? Median(IReadOnlyList<Cs2Capture> captures, Func<Cs2Capture, double?> value) => Values(captures, value) is { } values ? Middle(values) : null;

    /// <summary>Em ordem. Uma medida que faltou em alguma captura não entra na comparação.</summary>
    private static double[]? Values(IReadOnlyList<Cs2Capture> captures, Func<Cs2Capture, double?> value) =>
        captures.Count > 0 && captures.All(c => value(c) is not null) ? [.. captures.Select(c => value(c)!.Value).Order()] : null;

    private static double Middle(double[] sorted) => sorted.Length % 2 == 1 ? sorted[sorted.Length / 2] : (sorted[sorted.Length / 2 - 1] + sorted[sorted.Length / 2]) / 2;
}
