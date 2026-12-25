using System.Text.RegularExpressions;

namespace T9Boost.Core.Performance;

public enum ThermalLevel
{
    /// <summary>Sem leitura ou sem um limite confiável para este modelo. A temperatura aparece sem cor.</summary>
    Unknown,
    Normal,
    Elevated,
    NearLimit,
    Critical,
}

/// <summary>Temperatura máxima de operação de um modelo específico e de onde ela veio.</summary>
public sealed record ThermalLimit(double Celsius, string Source);

/// <summary>Leitura do processador, feita pelo processo administrativo com o driver PawnIO instalado pelo usuário.</summary>
public sealed record CpuReading(double Temperature, double? LimitCelsius, double? Watts)
{
    public double? Volts { get; init; }
    public double? EffectiveMhz { get; init; }

    /// <summary>Informados pela placa-mãe, quando o modelo dela é conhecido pelo LibreHardwareMonitor.</summary>
    public IReadOnlyList<FanReading>? Fans { get; init; }
    public double? BoardCelsius { get; init; }
}

/// <param name="IsProcessor">Conector que a placa reserva para a ventoinha do processador.</param>
public sealed record FanReading(string Name, double Rpm, bool IsProcessor);

public sealed record DriveTemperature(string Name, double Celsius, double? Warning, double? Critical);

public static partial class Thermals
{
    /// <summary>
    /// A situação é medida pela distância até o limite do próprio componente, nunca por uma temperatura fixa.
    /// </summary>
    public static ThermalLevel Classify(double? celsius, ThermalLimit? limit)
    {
        if (celsius is not { } value || limit is null) return ThermalLevel.Unknown;
        return (limit.Celsius - value) switch { <= 2 => ThermalLevel.Critical, <= 8 => ThermalLevel.NearLimit, <= 18 => ThermalLevel.Elevated, _ => ThermalLevel.Normal };
    }

    /// <summary>Unidades de disco informam dois limites próprios: aviso e crítico.</summary>
    public static ThermalLevel Classify(DriveTemperature drive)
    {
        if (drive.Critical is { } critical && drive.Celsius >= critical) return ThermalLevel.Critical;
        if (drive.Warning is not { } warning) return ThermalLevel.Unknown;
        return drive.Celsius >= warning ? ThermalLevel.NearLimit : drive.Celsius >= warning - 8 ? ThermalLevel.Elevated : ThermalLevel.Normal;
    }

    /// <summary>
    /// Processadores Intel informam o próprio limite (TjMax). Os da AMD não, por isso o valor vem da temperatura máxima divulgada para o modelo.
    /// Só entram modelos com o valor confirmado (fontes em docs/PAINEL-FLUTUANTE.md); os demais ficam sem classificação.
    /// </summary>
    public static ThermalLimit? ForProcessor(string? name, CpuReading? reading)
    {
        if (reading?.LimitCelsius is { } reported and >= 60 and <= 125) return new(reported, "Informado pelo próprio processador");
        if (name is null || RyzenModel().Match(name) is not { Success: true } match) return null;
        return AmdLimits.TryGetValue(match.Groups[1].Value.ToUpperInvariant(), out var celsius) ? new(celsius, "Máxima divulgada para este modelo") : null;
    }

    private static readonly Dictionary<string, double> AmdLimits = new()
    {
        ["5600G"] = 95, ["5800X"] = 90, ["5800X3D"] = 90,
        ["7600X"] = 95, ["7700X"] = 95, ["7900X"] = 95, ["7950X"] = 95, ["7800X3D"] = 89, ["7900X3D"] = 89, ["7950X3D"] = 89,
        ["9800X3D"] = 95, ["9950X"] = 95, ["9950X3D"] = 95,
    };

    [GeneratedRegex(@"\bRyzen \d (\d{4}[A-Z0-9]*)\b", RegexOptions.IgnoreCase)]
    private static partial Regex RyzenModel();
}
