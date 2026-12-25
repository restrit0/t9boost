using System.Globalization;

namespace T9Boost.Core.CpuBoost;

/// <param name="IsBetter">Nulo quando a diferença é pequena demais para significar algo ou não tem um lado melhor.</param>
public sealed record ComparisonLine(string Name, string Before, string After, string Difference, bool? IsBetter);

/// <summary>Compara dois resultados equivalentes, ou diz por que eles não podem ser comparados.</summary>
public sealed record BenchmarkComparison(string? Refusal, IReadOnlyList<ComparisonLine> Lines, IReadOnlyList<string> Notes)
{
    /// <summary>Variação normal entre duas execuções iguais.</summary>
    public const double Noise = 2;

    private static readonly CultureInfo Portuguese = CultureInfo.GetCultureInfo("pt-BR");

    public static BenchmarkComparison Of(BenchmarkResult before, BenchmarkResult after)
    {
        var (a, b) = (before.Conditions, after.Conditions);
        var refusal = !before.IsComplete || !after.IsComplete ? "Um dos testes não chegou ao fim."
            : before.Workload != after.Workload ? "Os testes usaram cálculos de versões diferentes do T9Boost."
            : before.Kind != after.Kind ? "Os testes são de tipos diferentes."
            : a.Processor != b.Processor || a.Threads != b.Threads ? "O processador mudou entre os testes."
            : a.OnBattery != b.OnBattery ? "Um teste foi feito na tomada e o outro na bateria."
            : a.BackgroundLoad > 20 || b.BackgroundLoad > 20 ? "Havia outros programas usando o processador durante um dos testes."
            : null;
        if (refusal is not null) return new(refusal, [], []);

        var (x, y) = (before.Readings, after.Readings);
        List<ComparisonLine> lines = [];
        void Percent(string name, double? from, double? to, string format, bool higherIsBetter)
        {
            if (from is not > 0 || to is null) return;
            var change = 100 * (to.Value / from.Value - 1);
            lines.Add(new(name, Text(from.Value, format), Text(to.Value, format), $"{change.ToString("+0.0;-0.0;0", Portuguese)}%", Math.Abs(change) < Noise ? null : change > 0 == higherIsBetter));
        }

        void Degrees(string name, double? from, double? to)
        {
            if (from is null || to is null) return;
            var change = to.Value - from.Value;
            lines.Add(new(name, Text(from.Value, "0 °C"), Text(to.Value, "0 °C"), change.ToString("+0 °C;-0 °C;0 °C", Portuguese), Math.Abs(change) < 2 ? null : change < 0));
        }

        Percent("Um núcleo", before.SingleScore, after.SingleScore, "N0", true);
        Percent("Todos os núcleos", before.MultiScore, after.MultiScore, "N0", true);
        Degrees("Temperatura média", x.AverageTemperature, y.AverageTemperature);
        Degrees("Temperatura máxima", x.MaximumTemperature, y.MaximumTemperature);
        Percent("Consumo médio", x.AverageWatts, y.AverageWatts, "0 W", false);
        Percent("Pontos por watt", before.Efficiency, after.Efficiency, "N1", true);
        if (x.IsEffectiveClock == y.IsEffectiveClock && x.AverageMhz is > 0 && y.AverageMhz is { } clock)
        {
            var change = 100 * (clock / x.AverageMhz.Value - 1);
            lines.Add(new(x.IsEffectiveClock ? "Frequência efetiva" : "Frequência", Text(x.AverageMhz.Value, "N0") + " MHz", Text(clock, "N0") + " MHz", $"{change.ToString("+0.0;-0.0;0", Portuguese)}%", null));
        }

        List<string> notes = [];
        if (a.StartTemperature is { } s1 && b.StartTemperature is { } s2 && Math.Abs(s1 - s2) > 8) notes.Add($"Os testes começaram com temperaturas diferentes ({s1:0} °C e {s2:0} °C), o que altera parte do resultado.");
        if (IsStretched(before, after)) notes.Add("A frequência informada se manteve, mas o desempenho caiu. Isso pode indicar que os núcleos estão pulando ciclos por falta de tensão.");
        if (after.Errors > 0) notes.Add("Houve erro de cálculo no segundo teste. Desfaça a última mudança.");
        return new(null, lines, notes);
    }

    /// <summary>Clock stretching: a frequência pedida continua alta, mas o trabalho feito por ciclo cai.</summary>
    internal static bool IsStretched(BenchmarkResult before, BenchmarkResult after) =>
        !before.Readings.IsEffectiveClock && !after.Readings.IsEffectiveClock && before.MultiScore is > 0 && before.Readings.AverageMhz is > 0 && after.MultiScore is { } score && after.Readings.AverageMhz is { } clock
        && clock / before.Readings.AverageMhz.Value >= 0.99 && score / before.MultiScore.Value <= 0.95;

    private static string Text(double value, string format) => value.ToString(format, Portuguese);
}

public enum TuningGoal
{
    /// <summary>Menos calor e consumo.</summary>
    Cooler,

    /// <summary>Mais desempenho.</summary>
    Faster,
}

/// <param name="Keep">Verdadeiro só quando a medição provou o benefício pedido.</param>
public sealed record TuningDecision(bool Keep, string Reason);

/// <summary>Decide se um ajuste fica. Ordem de prioridade: estabilidade, segurança, eficiência térmica e desempenho.</summary>
public static class AutoTuning
{
    /// <summary>Do mais leve ao mais forte: o primeiro que provar o benefício encerra a busca.</summary>
    public static IReadOnlyList<CpuProfile> Candidates(TuningGoal goal) => goal == TuningGoal.Cooler ? [CpuProfile.Balanced, CpuProfile.Eco] : [CpuProfile.Gaming];

    public static TuningDecision Judge(TuningGoal goal, BenchmarkResult before, BenchmarkResult after)
    {
        if (after.Stop == StopReason.Temperature) return new(false, "O teste precisou ser interrompido pela temperatura.");
        if (after.Errors > 0) return new(false, "Houve erro de cálculo durante o teste.");
        var comparison = BenchmarkComparison.Of(before, after);
        if (comparison.Refusal is { } refusal) return new(false, refusal);
        if (before.MultiScore is not > 0 || after.MultiScore is not { } score) return new(false, "Faltou a pontuação de um dos testes.");
        var speed = 100 * (score / before.MultiScore.Value - 1);
        var single = before.SingleScore is > 0 && after.SingleScore is { } s ? 100 * (s / before.SingleScore.Value - 1) : 0;
        var degrees = after.Readings.SettledTemperature - before.Readings.SettledTemperature;
        var watts = before.Readings.AverageWatts is > 1 && after.Readings.AverageWatts is { } w ? 100 * (w / before.Readings.AverageWatts.Value - 1) : (double?)null;
        if (goal == TuningGoal.Cooler)
        {
            if (degrees is null && watts is null) return new(false, "Sem temperatura nem consumo não há como provar que o processador esquenta menos.");
            if (degrees > 1) return new(false, "A temperatura subiu.");
            return degrees <= -3 || watts <= -8
                ? new(true, $"Menos calor comprovado{(degrees is { } d ? $": {d:+0;-0;0} °C" : "")}{(watts is { } p ? $" e {p:+0;-0;0}% de consumo" : "")}, com {speed:+0;-0;0}% de desempenho com todos os núcleos.")
                : new(false, "A temperatura e o consumo não mudaram o bastante para justificar o ajuste.");
        }

        if (degrees > 5) return new(false, $"O ganho não compensa: a temperatura subiu {degrees:0} °C.");
        return speed >= BenchmarkComparison.Noise && single > -BenchmarkComparison.Noise || single >= BenchmarkComparison.Noise && speed > -BenchmarkComparison.Noise
            ? new(true, $"Mais desempenho comprovado: {single:+0.0;-0.0;0}% em um núcleo e {speed:+0.0;-0.0;0}% em todos.")
            : new(false, "A diferença ficou dentro da variação normal entre dois testes iguais.");
    }
}
