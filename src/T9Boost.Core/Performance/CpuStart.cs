namespace T9Boost.Core.Performance;

/// <summary>Como o usuário quer autorizar a leitura da temperatura do processador.</summary>
public enum CpuPrompt
{
    /// <summary>Uma vez só: a primeira autorização fica guardada no Windows.</summary>
    Once,

    /// <summary>A cada abertura do T9Boost, por escolha dele.</summary>
    EveryTime,
}

/// <summary>A autorização guardada no Windows.</summary>
public enum CpuPermission
{
    Missing,
    Ready,

    /// <summary>O Windows não respondeu, o que acontece logo depois de ligar o PC. Não quer dizer que ela falte.</summary>
    Unknown,
}

public enum CpuStart
{
    No,

    /// <summary>Com a autorização guardada. Nunca mostra aviso.</summary>
    Silent,

    /// <summary>Pede agora e guarda a resposta.</summary>
    AskAndKeep,

    /// <summary>Pede agora, só para esta abertura.</summary>
    AskThisTime,
}

/// <summary>Decide como a leitura começa sozinha, sem clique do usuário.</summary>
public static class CpuStartPolicy
{
    public static CpuStart Decide(OverlaySettings settings, bool hasDriver, CpuPermission permission, bool isPlaying)
    {
        if (!settings.ReadCpuTemperature || !hasDriver) return CpuStart.No;
        if (permission != CpuPermission.Missing) return CpuStart.Silent;
        if (isPlaying) return CpuStart.No; // O aviso tiraria o jogo da tela.
        if (settings.CpuPrompt == CpuPrompt.EveryTime) return CpuStart.AskThisTime;
        return settings.CpuPromptProblem is null ? CpuStart.AskAndKeep : CpuStart.No; // Já pediu uma vez e não deu certo: agora só no clique.
    }

    /// <summary>Espera antes de abrir de novo, sem aviso, um leitor que não respondeu ou caiu. Nulo quando é hora de desistir.</summary>
    /// <param name="attempt">Falhas seguidas, a partir de 1.</param>
    /// <param name="explained">O próprio leitor explicou o motivo, como um processador que não informa a temperatura.</param>
    /// <param name="uptime">Tempo desde que o Windows iniciou: nos primeiros minutos, o driver pode ainda não estar pronto.</param>
    public static TimeSpan? RetryAfter(int attempt, bool explained, TimeSpan uptime)
    {
        if (explained && (attempt > 1 || uptime > TimeSpan.FromMinutes(5))) return null;
        return attempt switch
        {
            1 => TimeSpan.FromSeconds(explained ? 10 : 2),
            2 => TimeSpan.FromSeconds(5),
            3 => TimeSpan.FromSeconds(15),
            4 => TimeSpan.FromSeconds(30),
            _ => null,
        };
    }
}
