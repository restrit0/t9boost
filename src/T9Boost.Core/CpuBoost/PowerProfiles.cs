namespace T9Boost.Core.CpuBoost;

public enum CpuProfile
{
    /// <summary>O plano de energia que estava em uso antes do T9Boost.</summary>
    Original,
    Eco,
    Balanced,
    Gaming,

    /// <summary>Plano Equilibrado de fábrica do Windows.</summary>
    WindowsDefault,
}

/// <summary>Configurações de energia do processador documentadas pela Microsoft. São as únicas que o T9Boost altera.</summary>
public enum PowerSetting
{
    /// <summary>Estado mínimo do processador, em porcentagem.</summary>
    MinimumState,

    /// <summary>Estado máximo do processador, em porcentagem.</summary>
    MaximumState,

    /// <summary>Uso de frequências acima da nominal.</summary>
    BoostMode,

    /// <summary>De 0, só desempenho, a 100, só economia. Atua nos processadores que escolhem a própria frequência.</summary>
    EnergyPreference,

    /// <summary>1 acelera a ventoinha antes de reduzir o processador; 0 faz o contrário.</summary>
    CoolingPolicy,
}

/// <summary>Valor na tomada e na bateria. Nulo mantém o que já estava no plano original.</summary>
public readonly record struct PowerValue(uint? Plugged, uint? Battery);

public sealed record ProfileDefinition(CpuProfile Profile, string Name, IReadOnlyDictionary<PowerSetting, PowerValue> Values);

public static class PowerProfiles
{
    /// <summary>Plano criado pelo T9Boost. O identificador é fixo para que uma sobra seja sempre reconhecida e removida.</summary>
    public static readonly Guid SchemeId = new("7d9b0057-5c1e-4b7a-9d53-0c9f6a7e5800");
    public static readonly Guid WindowsBalanced = new("381b4222-f694-41f0-9685-ff5bb260df2e");

    /// <summary>Valores de PERFBOOSTMODE na documentação da Microsoft.</summary>
    public const uint BoostDisabled = 0, BoostAggressive = 2, BoostEfficient = 3;

    // Nenhum perfil fixa a frequência máxima: o estado mínimo continua em 5%, para o processador descansar quando pode.
    private static readonly ProfileDefinition[] All =
    [
        new(CpuProfile.Eco, "Eco", Values(new(5, 5), new(100, 100), new(BoostDisabled, BoostDisabled), new(70, 80))),
        new(CpuProfile.Balanced, "Equilibrado", Values(new(5, 5), new(100, 100), new(BoostEfficient, BoostEfficient), new(50, 60))),
        // Na bateria o perfil de jogos não muda nada: gastaria mais sem que o notebook entregasse o desempenho.
        new(CpuProfile.Gaming, "Jogos", Values(new(5, null), new(100, null), new(BoostAggressive, null), new(10, null))),
    ];

    public static ProfileDefinition? Find(CpuProfile profile) => All.FirstOrDefault(p => p.Profile == profile);

    public static string NameOf(CpuProfile profile) => Find(profile)?.Name ?? (profile == CpuProfile.WindowsDefault ? "Padrão do Windows" : "Original");

    public static string Describe(PowerSetting setting, uint value) => setting switch
    {
        PowerSetting.BoostMode => value switch { 0 => "Desligado", 1 => "Ligado", 2 => "Agressivo", 3 => "Eficiente", 4 => "Agressivo e eficiente", _ => $"Modo {value} do Windows" },
        PowerSetting.CoolingPolicy => value == 1 ? "Ventoinha primeiro" : "Reduzir o processador primeiro",
        PowerSetting.EnergyPreference => $"{value} de 100",
        _ => $"{value}%",
    };

    public static string NameOf(PowerSetting setting) => setting switch
    {
        PowerSetting.MinimumState => "Estado mínimo", PowerSetting.MaximumState => "Estado máximo", PowerSetting.BoostMode => "Turbo", PowerSetting.EnergyPreference => "Preferência por economia", _ => "Refrigeração",
    };

    private static Dictionary<PowerSetting, PowerValue> Values(PowerValue minimum, PowerValue maximum, PowerValue boost, PowerValue preference) => new()
    {
        [PowerSetting.MinimumState] = minimum, [PowerSetting.MaximumState] = maximum, [PowerSetting.BoostMode] = boost,
        [PowerSetting.EnergyPreference] = preference, [PowerSetting.CoolingPolicy] = new(1, null),
    };
}

/// <summary>Uma configuração antes, a pedida e a lida de volta depois de aplicar.</summary>
public sealed record PowerDifference(PowerSetting Setting, uint? Before, uint? Wanted, uint? After)
{
    /// <summary>Nulo quando o Windows não oferece esta configuração neste computador.</summary>
    public bool? Confirmed => Wanted is null || After is null ? null : After == Wanted;
}
