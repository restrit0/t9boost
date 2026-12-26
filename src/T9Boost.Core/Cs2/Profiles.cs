using System.Globalization;
using static T9Boost.Core.Cs2.VideoOptions;

namespace T9Boost.Core.Cs2;

public enum Cs2Profile
{
    Competitive,
    MaximumFps,
    Balanced,
    StableFps,
    ThermalSafe,
    SmartAuto,
}

/// <summary>O que os perfis precisam saber sobre o computador. Nulo significa que não foi possível ler.</summary>
public sealed record Cs2Machine
{
    public bool IsNvidia { get; init; }
    public long? VideoMemory { get; init; }
    public double? MonitorHz { get; init; }

    /// <summary>O processador está perto do limite térmico agora.</summary>
    public bool ThermalRisk { get; init; }
    public Bottleneck Bottleneck { get; init; }

    /// <summary>Benchmark mais recente que ainda vale para este computador.</summary>
    public FrameMetrics? Measured { get; init; }
}

public enum OptimizationLevel
{
    Recommended,

    /// <summary>Depende do computador: só fica se o benchmark provar.</summary>
    Experimental,
}

/// <summary>Um ajuste, ou um grupo de ajustes ligados entre si, testado e desfeito como uma coisa só.</summary>
public sealed record Cs2Optimization(string Id, string Name, string Why, string Risk, string Source, OptimizationLevel Level, TestGoal Goal, IReadOnlyList<SettingEdit> Edits)
{
    public bool NeedsGameClosed => Edits.Any(e => e.NeedsGameClosed);

    /// <summary>Mesma mudança, com os mesmos valores: um resultado antigo só vale para ela.</summary>
    public string Signature => string.Join(';', Edits.Select(e => $"{e.Target}.{e.Key}={e.To}").Order(StringComparer.Ordinal));
}

public static class Cs2Profiles
{
    private const long Gb = 1024L * 1024 * 1024;

    public static string NameOf(Cs2Profile profile) => profile switch
    {
        Cs2Profile.Competitive => "Competitivo", Cs2Profile.MaximumFps => "Máximo FPS", Cs2Profile.Balanced => "Equilibrado", Cs2Profile.StableFps => "FPS estável", Cs2Profile.ThermalSafe => "Menos calor", _ => "Automático",
    };

    public static string Describe(Cs2Profile profile) => profile switch
    {
        Cs2Profile.Competitive => "Baixa latência e inimigos visíveis, com as sombras que denunciam posição preservadas.", Cs2Profile.MaximumFps => "O máximo de desempenho, sem tirar as sombras dinâmicas.",
        Cs2Profile.Balanced => "Imagem melhor, com fluidez e visibilidade.", Cs2Profile.StableFps => "Quadros constantes: o competitivo com um limite que o computador sustenta.",
        Cs2Profile.ThermalSafe => "Menos trabalho para o processador e a placa de vídeo, com FPS limitado à taxa do monitor.", _ => "Escolhe pelo que foi medido: temperatura, gargalo e monitor.",
    };

    /// <summary>O perfil que o automático usaria agora, e por quê.</summary>
    public static (Cs2Profile Profile, string Reason) Resolve(Cs2Machine machine) =>
        machine.ThermalRisk || machine.Bottleneck == Bottleneck.Temperature ? (Cs2Profile.ThermalSafe, "o computador está perto do limite térmico")
        : machine.Bottleneck == Bottleneck.VideoCard ? (Cs2Profile.MaximumFps, "a placa de vídeo limita o FPS")
        : machine.Bottleneck == Bottleneck.Processor ? (Cs2Profile.Competitive, "o processador limita o FPS, e reduzir mais a imagem não ajudaria")
        : (Cs2Profile.Competitive, machine.Measured is null ? "ainda não há benchmark deste computador" : "o computador está equilibrado");

    /// <summary>
    /// Mudanças do perfil em relação ao que está no jogo agora. Uma opção que esta versão do jogo não tem é ignorada, e resolução,
    /// proporção, modo de tela, contraste e cor nunca entram.
    /// </summary>
    /// <param name="fpsLimit">Limite atual; nulo quando ele não pode ser lido e, portanto, também não pode ser alterado.</param>
    public static IReadOnlyList<Cs2Optimization> Plan(Cs2Profile profile, VideoSettings video, Cs2Machine machine, string? fpsLimit)
    {
        if (profile == Cs2Profile.SmartAuto) profile = Resolve(machine).Profile;
        var low = profile is Cs2Profile.MaximumFps or Cs2Profile.ThermalSafe;
        var balanced = profile == Cs2Profile.Balanced;
        var smallCard = machine.VideoMemory is < 4 * Gb;
        List<Cs2Optimization> plan = [];

        if (machine.IsNvidia)
            Add("reflex", "NVIDIA Reflex", "Reduz a fila de quadros prontos à espera da tela.", "Nenhum conhecido. Pode baixar um pouco o FPS médio.", "NVIDIA e Valve", OptimizationLevel.Recommended, TestGoal.Latency, (Reflex, "1", video[Reflex] is "0"));
        // Quem usa V-Sync com Reflex pode estar seguindo a recomendação da Valve para G-Sync: nesse caso ela não é tocada.
        if (!balanced && !(machine.IsNvidia && video.Is(VSync, "1") && video[Reflex] is "1" or "2"))
            Add("sincronia", "Sem sincronização vertical", "A sincronização segura quadros prontos e aumenta a latência.", "Pode aparecer um corte na imagem. Com G-Sync ligado, a Valve recomenda o contrário.", "Valve", OptimizationLevel.Experimental, TestGoal.Performance, (VSync, "0", true));
        Add("suavizacao", "Suavização", "O MSAA é das opções que mais ocupam a placa de vídeo.", "Contornos menos suaves.", "Predefinições do CS2", OptimizationLevel.Recommended, TestGoal.Performance, AtMost(Msaa, low || smallCard ? 2 : 4), (Cmaa, "0", video[Msaa] is not (null or "0")));
        Add("sombras", "Sombras", "A qualidade das sombras pesa no processador e na placa de vídeo. As dinâmicas ficam ligadas: elas mostram inimigos antes da esquina.", "Sombras menos nítidas.", "Texto do próprio CS2", OptimizationLevel.Recommended, TestGoal.Performance,
            AtMost(Shadows, low ? 1 : 2), (DynamicShadows, "1", true));
        Add("texturas", "Texturas", "Texturas grandes demais para a memória de vídeo causam travadas.", "Imagem menos detalhada.", "Predefinições do CS2", OptimizationLevel.Recommended, TestGoal.Performance, AtMost(Textures, smallCard ? 0 : low ? 1 : 2), AtMost(Filtering, 3));
        Add("efeitos", "Efeitos", "Shaders, partículas, oclusão e relevo ocupam a placa de vídeo sem mostrar nada que ajude a jogar.", "Imagem mais simples.", "Predefinições do CS2", OptimizationLevel.Recommended, TestGoal.Performance,
            AtMost(Shaders, balanced ? 1 : 0), AtMost(Particles, balanced ? 1 : 0), AtMost(Occlusion, balanced ? 2 : 0), AtMost(Parallax, balanced ? 1 : 0));
        if (!balanced) Add("hdr", "HDR em desempenho", "Usa menos memória de vídeo.", "Pequena perda em brilhos e degradês.", "Texto do próprio CS2", OptimizationLevel.Recommended, TestGoal.Performance, (Hdr, "3", true));

        var limit = profile switch { Cs2Profile.StableFps => machine.Measured is { } m ? FpsLimits.Sustainable(m) : null, Cs2Profile.ThermalSafe => (int?)machine.MonitorHz, _ => null };
        if (limit is >= 60 && LimitChange(fpsLimit, limit.Value) is { } edit)
            plan.Add(new("limite", $"Limite de {limit} FPS", "Pelo limitador do próprio jogo. Menos trabalho e quadros mais constantes.", "O FPS máximo diminui, de propósito.", "Limitador do CS2", OptimizationLevel.Experimental, profile == Cs2Profile.ThermalSafe ? TestGoal.Thermal : TestGoal.Stability, [edit]));
        return plan;

        void Add(string id, string name, string why, string risk, string source, OptimizationLevel level, TestGoal goal, params (string Key, string To, bool Wanted)[] changes)
        {
            List<SettingEdit> edits = [.. changes.Where(c => c.Wanted && video[c.Key] is { } now && now != c.To).Select(c => new SettingEdit(Cs2Target.Video, c.Key, video[c.Key]!, c.To))];
            if (edits.Count > 0) plan.Add(new(id, name, why, risk, source, level, goal, edits));
        }

        // Um perfil de desempenho só reduz: quem já usa menos do que ele pede continua como está.
        (string, string, bool) AtMost(string key, int ceiling) => (key, ceiling.ToString(CultureInfo.InvariantCulture), int.TryParse(video[key], NumberStyles.Integer, CultureInfo.InvariantCulture, out var now) && now > ceiling);
    }

    /// <summary>Ajustes que dependem do computador. Aparecem para teste e nunca entram em um perfil sem prova.</summary>
    /// <param name="gamingPower">Se o jogo usa o plano de energia Jogos; nulo quando isso não é possível ou não é seguro agora.</param>
    /// <param name="background">Se o T9Boost cuida dos programas autorizados; nulo quando nenhum foi autorizado.</param>
    public static IReadOnlyList<Cs2Optimization> Experiments(VideoSettings video, Cs2Machine machine, string? fpsLimit, bool? gamingPower, bool? background)
    {
        List<Cs2Optimization> plan = [];
        if (machine.IsNvidia && video[Reflex] is "1")
            plan.Add(new("reflex-boost", "Reflex + Boost", "Mantém a placa de vídeo acelerada para reduzir ainda mais a latência.", "Mais consumo e calor, e um pouco menos de FPS. A NVIDIA só recomenda para quem prefere latência a FPS.", "NVIDIA", OptimizationLevel.Experimental, TestGoal.Latency, [new(Cs2Target.Video, Reflex, "1", "2")]));
        if (machine.Bottleneck == Bottleneck.VideoCard && video[Fsr] is "0")
            plan.Add(new("fsr", "FSR em ultraqualidade", "Desenha o jogo em resolução menor e amplia, o que alivia a placa de vídeo.", "Imagem menos nítida, o que pode atrapalhar inimigos distantes.", "Texto do próprio CS2", OptimizationLevel.Experimental, TestGoal.Performance, [new(Cs2Target.Video, Fsr, "0", "1")]));
        if (machine.Measured is { } measured && FpsLimits.Sustainable(measured) is { } limit && LimitChange(fpsLimit, limit) is { } edit)
            plan.Add(new("limite", $"Limite de {limit} FPS", "Pelo limitador do próprio jogo, no valor que este computador sustentou em 99% dos quadros.", "O FPS máximo diminui, de propósito.", "Limitador do CS2", OptimizationLevel.Experimental, TestGoal.Stability, [edit]));
        if (gamingPower == false && !machine.ThermalRisk)
            plan.Add(new("energia", "Perfil de energia Jogos", "O processador acelera mais rápido enquanto o jogo está aberto. Ao fechar, o plano anterior volta.", "Mais calor e consumo durante o jogo.", "Plano de energia do Windows", OptimizationLevel.Experimental, TestGoal.Performance, [new(Cs2Target.Session, SettingKeys.GamingPower, "0", "1")]));
        if (background == false)
            plan.Add(new("segundo-plano", "Segundo plano em baixa prioridade", "Os programas que você autorizou cedem o processador ao jogo e voltam ao normal quando ele fecha.", "Esses programas ficam mais lentos durante o jogo.", "Recurso do Windows", OptimizationLevel.Experimental, TestGoal.Performance, [new(Cs2Target.Session, SettingKeys.Background, "0", "1")]));
        return plan;
    }

    private static SettingEdit? LimitChange(string? now, int limit) => now is null || Cs2SettingsManager.SameValue(now, limit.ToString(CultureInfo.InvariantCulture)) ? null : new(Cs2Target.Convars, SettingKeys.FpsLimit, now, limit.ToString(CultureInfo.InvariantCulture));
}
