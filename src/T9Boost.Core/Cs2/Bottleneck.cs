using T9Boost.Core.Diagnostics;

namespace T9Boost.Core.Cs2;

public enum Bottleneck
{
    Unknown,
    Balanced,
    Processor,
    VideoCard,
    Memory,
    Temperature,
    Background,

    /// <summary>Um limite de FPS ou a sincronização vertical seguram a taxa.</summary>
    FrameLimit,
}

/// <param name="Suggestion">O que fazer, em linguagem simples.</param>
public sealed record BottleneckReport(Bottleneck Kind, string Title, string Evidence, string Suggestion);

/// <summary>
/// Descobre o que limita o FPS pelo tempo em que a placa de vídeo trabalha em cada quadro, e não pela porcentagem de uso do processador,
/// que fica baixa mesmo quando um único núcleo segura o jogo.
/// </summary>
public static class BottleneckAnalyzer
{
    /// <param name="fpsLimit">Limite definido no jogo; nulo quando não foi possível ler, zero quando não há limite.</param>
    public static BottleneckReport Analyze(FrameMetrics frames, CaptureReadings readings, double? fpsLimit = null, double? refreshHz = null, bool verticalSync = false)
    {
        if (readings.CpuThrottled > 10 || readings.GpuThrottled > 10)
        {
            var cpu = readings.CpuThrottled > 10;
            return new(Bottleneck.Temperature, $"{(cpu ? "Seu processador" : "Sua placa de vídeo")} está perdendo desempenho por temperatura elevada.",
                $"{(cpu ? readings.CpuThrottled : readings.GpuThrottled):0}% do tempo no limite térmico{(cpu && readings.CpuMhz is { } mhz ? $", a {mhz:N0} MHz em média" : "")}.", "Resolva a refrigeração antes de buscar mais FPS: poeira, encaixe do cooler, pasta térmica e curva das ventoinhas, em Fan Boost.");
        }

        if (readings is { MemoryAvailable: < 1_000_000_000, PagesPerSecond: > 200 })
            return new(Bottleneck.Memory, "Falta memória livre durante o jogo.", $"Menos de 1 GB disponível e {readings.PagesPerSecond:0} páginas por segundo lidas do disco.", "Feche os programas que mais ocupam memória antes de jogar.");

        // Preso a um limite: a média encosta nele e quase não varia. O jogo teria folga para mais.
        if (Near(fpsLimit) && frames.DeviationMs < 0.25 * frames.MeanMs) return new(Bottleneck.FrameLimit, $"O FPS está no limite de {fpsLimit:0} definido no jogo.", $"Média de {frames.AverageFps:0} FPS.", "Isso é normal se foi escolha sua. Para medir o máximo do computador, retire o limite.");
        if (verticalSync && Near(refreshHz)) return new(Bottleneck.FrameLimit, $"A sincronização vertical segura o jogo na taxa do monitor, {refreshHz:0} Hz.", $"Média de {frames.AverageFps:0} FPS.", "Com G-Sync e Reflex ligados, é a combinação que a Valve recomenda. Sem G-Sync, desligar reduz a latência.");

        if (readings.OtherCpu is > 20 and var other) return new(Bottleneck.Background, "Outros programas estão disputando o processador com o jogo.", $"{other:0}% do processador fora do jogo.", "Veja em Segundo plano quais são e autorize o que o T9Boost pode fazer com eles.");
        if (frames.GpuBusyPercent is not { } busy)
            return new(Bottleneck.Unknown, "Não foi possível dizer o que limita o FPS.", "O driver de vídeo não informou o tempo de trabalho por quadro.", "O FPS medido e os testes continuam valendo: só a causa não pode ser apontada.");
        if (busy >= 92) return new(Bottleneck.VideoCard, "A placa de vídeo define o FPS nestas configurações.", $"Ela trabalha {busy:0}% do tempo de cada quadro.", "Reduzir opções gráficas tende a aumentar o FPS.");
        if (busy <= 80)
            return new(Bottleneck.Processor, "O processador define o FPS nestas configurações.", $"A placa de vídeo só trabalha {busy:0}% do tempo de cada quadro{(readings.BusiestThread is { } thread ? $", e o núcleo mais ocupado fica em {thread:0}%" : "")}.",
                "Reduzir opções gráficas quase não muda o FPS. Ajudam: menos programas abertos, memória na velocidade anunciada e boa refrigeração.");
        return new(Bottleneck.Balanced, "Processador e placa de vídeo estão equilibrados.", $"A placa de vídeo trabalha {busy:0}% do tempo de cada quadro.", "Nenhum dos dois está sobrando: cada ajuste precisa ser medido.");

        bool Near(double? limit) => limit is > 0 && frames.AverageFps >= limit * 0.97 && frames.AverageFps <= limit * 1.03;
    }
}

/// <summary>Limites de FPS para comparar com o jogo sem limite.</summary>
public static class FpsLimits
{
    /// <summary>O que o computador sustenta em 99% dos quadros, arredondado para baixo de dez em dez.</summary>
    /// <returns>Nulo quando o resultado seria baixo demais para jogar bem.</returns>
    public static int? Sustainable(FrameMetrics frames) => frames.Low1 is { } low && (int)(low / 10) * 10 is >= 60 and var limit && limit < frames.AverageFps ? limit : null;
}
