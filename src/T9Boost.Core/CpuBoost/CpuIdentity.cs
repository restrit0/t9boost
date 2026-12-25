using System.Text.RegularExpressions;

namespace T9Boost.Core.CpuBoost;

public enum CpuVendor
{
    Other,
    Amd,
    Intel,
}

/// <summary>
/// O que se sabe de um processador pelo nome dele. Nulo significa que o modelo não está entre os confirmados: nada é deduzido
/// por semelhança. Fontes em docs/CPU-BOOST.md.
/// </summary>
public sealed partial record CpuIdentity(string Name, CpuVendor Vendor)
{
    /// <summary>Número do modelo, como 5800X ou 13700K.</summary>
    public string? Model { get; private init; }
    public string? Architecture { get; private init; }
    public string? Generation { get; private init; }
    public bool IsMobile { get; private init; }

    /// <summary>O fabricante permite mudar o multiplicador deste modelo.</summary>
    public bool? Unlocked { get; private init; }
    public bool? HasPbo { get; private init; }
    public bool? HasCurveOptimizer { get; private init; }
    public bool? HasEcoMode { get; private init; }

    /// <summary>Consumo de projeto divulgado, em watts.</summary>
    public int? TdpWatts { get; private init; }

    public static CpuIdentity Parse(string? name, string? manufacturer = null)
    {
        name = Regex.Replace(name ?? "", @"\((R|TM)\)", "", RegexOptions.IgnoreCase).Trim();
        var vendor = manufacturer switch { "AMD" => CpuVendor.Amd, "Intel" => CpuVendor.Intel, _ => name.Contains("AMD", StringComparison.OrdinalIgnoreCase) || name.Contains("Ryzen", StringComparison.OrdinalIgnoreCase) ? CpuVendor.Amd : name.Contains("Intel", StringComparison.OrdinalIgnoreCase) ? CpuVendor.Intel : CpuVendor.Other };
        var identity = new CpuIdentity(name.Length == 0 ? "Processador" : name, vendor);
        return vendor switch
        {
            CpuVendor.Amd when Ryzen().Match(name) is { Success: true } m => identity.WithRyzen(m),
            CpuVendor.Intel when Core().Match(name) is { Success: true } m => identity.WithCore(m),
            CpuVendor.Intel when Ultra().Match(name) is { Success: true } m => identity with { Model = m.Groups[1].Value + m.Groups[2].Value, IsMobile = IsMobileIntel(m.Groups[2].Value), Unlocked = IsUnlockedIntel(m.Groups[2].Value) },
            _ => identity,
        };
    }

    private CpuIdentity WithRyzen(Match m)
    {
        var pro = m.Groups[1].Success;
        var number = m.Groups[2].Value;
        var suffix = m.Groups[3].Value.ToUpperInvariant();
        var series = number[0] - '0';
        // Os números dos notebooks não seguem a mesma relação com a arquitetura; nada é afirmado sobre eles.
        var mobile = suffix is "U" or "H" or "HS" or "HX" or "HK" or "HX3D" or "E" or "C";
        var result = this with { Model = number + suffix, IsMobile = mobile, Generation = $"Ryzen série {number[0]}000" };
        if (mobile) return result with { Unlocked = null };
        var graphics = suffix is "G" or "GE" or "GT";
        var architecture = (series, graphics) switch
        {
            (1, _) => "Zen", (2, true) => "Zen", (2, false) => "Zen+", (3, true) => "Zen+", (3, false) or (4, _) => "Zen 2", (5, _) => "Zen 3", (7, _) or (8, _) => "Zen 4", (9, _) => "Zen 5", _ => null,
        };
        var stacked = suffix == "X3D";
        return result with
        {
            Architecture = architecture,
            // O 5800X3D e os demais X3D da série 5000 não aceitam overclock dos núcleos.
            Unlocked = pro ? null : !(stacked && series == 5),
            HasPbo = pro ? null : series >= 3 && !graphics ? !(stacked && series == 5) : null,
            HasCurveOptimizer = pro ? null : series < 5 ? false : graphics || stacked && series == 5 ? null : true,
            HasEcoMode = pro ? null : series >= 3 && !graphics ? true : null,
            TdpWatts = Tdp.TryGetValue(number + suffix, out var watts) ? watts : null,
        };
    }

    private CpuIdentity WithCore(Match m)
    {
        var number = m.Groups[1].Value;
        var suffix = m.Groups[2].Value.ToUpperInvariant();
        var generation = number.Length == 5 ? int.Parse(number[..2], System.Globalization.CultureInfo.InvariantCulture) : number[0] - '0';
        var mobile = IsMobileIntel(suffix);
        return this with
        {
            Model = number + suffix, IsMobile = mobile, Generation = $"{generation}ª geração", Unlocked = IsUnlockedIntel(suffix),
            Architecture = mobile ? null : generation switch { 8 or 9 => "Coffee Lake", 10 => "Comet Lake", 11 => "Rocket Lake", 12 => "Alder Lake", 13 or 14 => "Raptor Lake", _ => null },
        };
    }

    private static bool IsMobileIntel(string suffix) => suffix.Length > 0 && suffix[0] is 'U' or 'H' or 'P' or 'V' or 'Y' or 'G';
    private static bool IsUnlockedIntel(string suffix) => suffix is "K" or "KF" or "KS" or "X" or "XE" or "HK" or "HX";

    /// <summary>Somente modelos com o valor confirmado na página do fabricante.</summary>
    private static readonly Dictionary<string, int> Tdp = new() { ["5800X"] = 105 };

    [GeneratedRegex(@"\bRyzen \d (PRO )?(\d{4})([A-Z0-9]*)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Ryzen();

    [GeneratedRegex(@"\bi[3579]-(\d{4,5})([A-Z]*\d?)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Core();

    [GeneratedRegex(@"\bUltra [3579] (?:processor )?(\d{3})([A-Z]*)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Ultra();
}

/// <summary>O chipset faz parte do nome comercial da placa. Sem um nome reconhecível, fica nulo.</summary>
public static partial class Chipsets
{
    public static string? FromBoard(string? model) => model is not null && Pattern().Match(model) is { Success: true } m ? m.Groups[1].Value.ToUpperInvariant() : null;

    /// <summary>Se o chipset permite overclock dos núcleos, segundo a segmentação do próprio fabricante.</summary>
    public static bool? AllowsOverclock(string? chipset, CpuVendor vendor) => (chipset, vendor) switch
    {
        (null, _) => null,
        (_, CpuVendor.Amd) => chipset[0] is 'B' or 'X' ? true : chipset[0] == 'A' ? false : null,
        (_, CpuVendor.Intel) => chipset[0] == 'Z' ? true : chipset[0] is 'B' or 'H' or 'Q' ? false : null,
        _ => null,
    };

    [GeneratedRegex(@"(?<![A-Z0-9])([ABHQWXZ]\d{3})(?=E?M?(?:[^A-Z0-9]|$)|[EMI])", RegexOptions.IgnoreCase)]
    private static partial Regex Pattern();
}
