using System.Text.RegularExpressions;

namespace T9Boost.Core.Search;

public readonly record struct Conversion(double From, string FromUnit, double To, string ToUnit)
{
    public string Text => $"{Calculator.Format(To)} {ToUnit}";
    public string Detail => $"{Calculator.Format(From)} {FromUnit}";
}

/// <summary>"10 km em milhas", "72 f para c", "2 tb em gb". Somente medidas fixas: moedas dependeriam de um serviço externo.</summary>
public static partial class UnitConverter
{
    private sealed record Unit(string Kind, string Symbol, double Factor, params string[] Names);

    private static readonly Unit[] Units =
    [
        new("m", "mm", 0.001, "mm", "milimetro", "milimetros"), new("m", "cm", 0.01, "cm", "centimetro", "centimetros"), new("m", "m", 1, "m", "metro", "metros"), new("m", "km", 1000, "km", "quilometro", "quilometros"),
        new("m", "pol", 0.0254, "pol", "polegada", "polegadas", "in", "\""), new("m", "pés", 0.3048, "ft", "pe", "pes"), new("m", "jardas", 0.9144, "yd", "jarda", "jardas"), new("m", "mi", 1609.344, "mi", "milha", "milhas"),
        new("g", "mg", 0.001, "mg", "miligrama", "miligramas"), new("g", "g", 1, "g", "grama", "gramas"), new("g", "kg", 1000, "kg", "quilo", "quilos", "quilograma", "quilogramas"), new("g", "t", 1e6, "t", "tonelada", "toneladas"),
        new("g", "lb", 453.59237, "lb", "lbs", "libra", "libras"), new("g", "oz", 28.349523125, "oz", "onca", "oncas"),
        new("l", "ml", 0.001, "ml", "mililitro", "mililitros"), new("l", "L", 1, "l", "litro", "litros"), new("l", "gal (EUA)", 3.785411784, "gal", "galao", "galoes"),
        new("s", "s", 1, "s", "seg", "segundo", "segundos"), new("s", "min", 60, "min", "minuto", "minutos"), new("s", "h", 3600, "h", "hora", "horas"), new("s", "dias", 86400, "dia", "dias"), new("s", "semanas", 604800, "semana", "semanas"),
        // Como o Windows mostra: múltiplos de 1024.
        new("b", "bytes", 1, "b", "byte", "bytes"), new("b", "KB", 1024, "kb"), new("b", "MB", 1048576, "mb", "mega", "megas"), new("b", "GB", 1073741824, "gb", "giga", "gigas"), new("b", "TB", 1099511627776, "tb", "tera", "teras"),
        new("v", "km/h", 1 / 3.6, "km/h", "kmh"), new("v", "m/s", 1, "m/s"), new("v", "mph", 0.44704, "mph", "mi/h"),
        new("c", "°C", 0, "c", "°c", "celsius"), new("c", "°F", 0, "f", "°f", "fahrenheit"), new("c", "K", 0, "k", "kelvin"),
    ];

    private static readonly Dictionary<string, Unit> ByName = Units.SelectMany(u => u.Names.Select(n => (n, u))).ToDictionary(p => p.n, p => p.u, StringComparer.Ordinal);

    public static Conversion? Convert(string text)
    {
        if (text.Length > 80 || Pattern().Match(SearchText.Fold(text)) is not { Success: true } match) return null;
        if (!Calculator.TryNumber(match.Groups["n"].Value, out var value) || !ByName.TryGetValue(match.Groups["from"].Value, out var from) || !ByName.TryGetValue(match.Groups["to"].Value, out var to) || from.Kind != to.Kind || from == to) return null;
        if (match.Groups["minus"].Success) value = -value;
        if (value < 0 && from.Kind != "c") return null;
        var result = from.Kind == "c" ? FromKelvin(ToKelvin(value, from.Symbol), to.Symbol) : value * from.Factor / to.Factor;
        return from.Kind == "c" && ToKelvin(value, from.Symbol) < 0 ? null : new(value, from.Symbol, result, to.Symbol);
    }

    private static double ToKelvin(double value, string unit) => unit switch { "°C" => value + 273.15, "°F" => ((value - 32) / 1.8) + 273.15, _ => value };
    private static double FromKelvin(double value, string unit) => unit switch { "°C" => value - 273.15, "°F" => ((value - 273.15) * 1.8) + 32, _ => value };

    [GeneratedRegex(@"^\s*(?<minus>-)?(?<n>[\d.,]+)\s*(?<from>[^\d\s]+)\s+(?:em|para|in|to|=)\s+(?<to>[^\d\s]+)\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();
}
