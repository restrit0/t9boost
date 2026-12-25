using T9Boost.Core.Diagnostics;
using T9Boost.Core.Performance;

namespace T9Boost.Core.CpuBoost;

public enum HealthRating
{
    /// <summary>Faltam dados para classificar.</summary>
    Unknown,
    Excellent,
    Normal,
    Attention,
    High,
    Critical,
}

public enum AdviceAction
{
    None,
    ActivateSensor,
    ApplyEco,
    ApplyBalanced,
    OpenThermal,
    OpenAdvanced,
    OpenMemory,
}

/// <summary>Uma recomendação completa: o que foi visto, o que fazer e o que esperar.</summary>
public sealed record Advice(string Found, string Suggestion, string Benefit, string Risk, bool NeedsRestart, bool CanUndo, AdviceAction Action);

public sealed record ThermalDiagnosis(HealthRating Rating, string Title, string Detail, IReadOnlyList<Advice> Advice);

/// <summary>
/// Diagnóstico térmico pelo conjunto: temperatura, uso, frequência, consumo, limite do modelo e tempo. Uma leitura isolada
/// nunca decide nada, e o que não pode ser provado pelos sensores aparece como possibilidade.
/// </summary>
public sealed class ThermalAdvisor
{
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(60), Minimum = TimeSpan.FromSeconds(20);
    private readonly Queue<LiveSample> _samples = new();

    public void Add(LiveSample sample)
    {
        // Depois de um intervalo sem leituras, o que ficou para trás não descreve mais a situação.
        if (_samples.Count > 0 && sample.TakenUtc - _samples.Last().TakenUtc is var gap && (gap > TimeSpan.FromSeconds(15) || gap < TimeSpan.Zero)) _samples.Clear();
        _samples.Enqueue(sample);
        while (_samples.Count > 1 && sample.TakenUtc - _samples.Peek().TakenUtc > Window) _samples.Dequeue();
    }

    /// <summary>Médias da janela, sem classificação. Sem nenhuma leitura, tudo fica nulo.</summary>
    public (double? Temperature, double? Load, double? Limit) Averages
    {
        get
        {
            var samples = _samples.ToArray();
            return samples.Length == 0 ? default : (samples.Average(s => s.CpuTemperature), samples.Average(s => s.CpuPercent), samples[^1].CpuLimit?.Celsius);
        }
    }

    public ThermalDiagnosis Evaluate(int? tdpWatts = null)
    {
        if (_samples.Count == 0) return new(HealthRating.Unknown, "Observando o processador", "A análise aparece depois de alguns segundos de leitura.", []);
        var last = _samples.Last();
        if (last.CpuTemperature is not { } now)
            return new(HealthRating.Unknown, "Temperatura indisponível", "Sem a temperatura não dá para avaliar o aquecimento.",
                [new("A temperatura do processador não está sendo lida.", "Ativar o leitor de temperatura.", "O T9Boost passa a avaliar o aquecimento e a proteger os testes.", "Instala o PawnIO, um driver de leitura gratuito, se ele ainda não existir.", false, true, AdviceAction.ActivateSensor)]);

        var measured = _samples.Where(s => s.CpuTemperature is not null).ToList();
        if (last.TakenUtc - measured[0].TakenUtc < Minimum) return new(HealthRating.Unknown, "Observando o processador", "A análise aparece depois de alguns segundos de leitura.", []);
        var temperature = measured.Average(s => s.CpuTemperature!.Value);
        var load = measured.Average(s => s.CpuPercent ?? 0);
        var watts = measured.Average(s => s.CpuWatts);
        var usage = $"Média do último minuto: {temperature:0} °C com {load:0}% de uso{(watts is { } w ? $" e {w:0} W" : "")}.";
        if (last.CpuLimit is not { } limit) return new(HealthRating.Unknown, "Sem classificação para este modelo", $"{usage} O limite térmico deste processador não está entre os confirmados, por isso nenhuma avaliação é feita.", []);

        var margin = limit.Celsius - temperature;
        var limited = measured.Count(s => s.CpuThrottling == true) / (double)measured.Count;
        var fanStopped = last.Fans.FirstOrDefault(f => f.IsProcessor) is { Rpm: < 1 };
        Advice cooling = new($"A temperatura média ficou a {Math.Max(0, margin):0} °C do limite de {limit.Celsius:0} °C.",
            "Verificar a refrigeração: poeira, ventoinhas, encaixe do cooler, pasta térmica e circulação de ar são causas possíveis. Os sensores não dizem qual delas é.",
            "Menos calor sem perder desempenho.", "Nenhum, com o computador desligado da tomada.", true, true, AdviceAction.OpenThermal);
        Advice eco = new("O turbo do processador concentra boa parte do calor.", "Usar o perfil Eco, que desliga o turbo pelo Windows.", "Menos calor, consumo e ruído.", "Jogos e programas pesados ficam mais lentos enquanto ele estiver ativo.", false, true, AdviceAction.ApplyEco);
        List<Advice> advice = [];
        if (fanStopped) advice.Add(new("A ventoinha do processador informa 0 RPM.", "Conferir se ela está girando e ligada no conector CPU_FAN.", "Evita superaquecimento.", "Nenhum. Alguns coolers param de propósito em repouso ou usam outro conector.", true, true, AdviceAction.OpenThermal));

        if (limited >= 0.2)
            return new(HealthRating.Critical, "Foi identificada uma possível limitação de desempenho por temperatura",
                $"{usage} O processador passou {limited * 100:0}% desse tempo no limite de {limit.Celsius:0} °C, em que ele reduz a própria velocidade para se proteger.", [.. advice, cooling, eco]);
        if (margin <= 8) return new(margin <= 2 ? HealthRating.Critical : HealthRating.High, "O processador está próximo do limite térmico", $"{usage} O limite deste modelo é {limit.Celsius:0} °C.", [.. advice, cooling, eco]);

        // O que se espera depende do uso: perto do repouso, o processador deveria estar bem longe do limite.
        var expected = load < 20 ? 30 : load < 60 ? 18 : 8;
        if (margin < expected) return new(HealthRating.Attention, "A temperatura está elevada para o nível atual de utilização", $"{usage} O limite deste modelo é {limit.Celsius:0} °C.", [.. advice, cooling, eco]);
        if (load < 10 && tdpWatts is { } tdp && watts > tdp * 0.5)
            return new(HealthRating.Attention, "Seu processador apresenta alto consumo durante atividades leves", $"{usage} O consumo de projeto deste modelo é {tdp} W com uso total.",
                [.. advice, new("O consumo está alto para tão pouco uso.", "Conferir os programas em segundo plano e, se quiser, usar o perfil Equilibrado.", "Menos calor no dia a dia.", "Nenhum relevante.", false, true, AdviceAction.ApplyBalanced)]);

        var peak = now >= limit.Celsius - 8 ? $" O pico de {now:0} °C agora é momentâneo, e a média continua longe do limite." : "";
        return margin >= 35
            ? new(HealthRating.Excellent, "Seu processador está bem refrigerado", usage + peak, advice)
            : new(HealthRating.Normal, "Seu processador está trabalhando em uma temperatura adequada", usage + peak, advice);
    }

    /// <summary>Classificação de um valor em porcentagem de uso, apenas descritiva.</summary>
    public static HealthRating RateTemperature(ThermalLevel level) => level switch
    {
        ThermalLevel.Normal => HealthRating.Normal, ThermalLevel.Elevated => HealthRating.Attention, ThermalLevel.NearLimit => HealthRating.High, ThermalLevel.Critical => HealthRating.Critical, _ => HealthRating.Unknown,
    };
}
