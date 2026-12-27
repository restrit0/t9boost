using System.Text.RegularExpressions;
using T9Boost.Core.Widgets;

namespace T9Boost.Core.StartMenu;

/// <summary>
/// A previsão que o Windows já mostra na barra de tarefas, lida do texto que ele oferece aos leitores de tela. Nada é pedido à internet, e o
/// que não é a condição de agora, como um aviso para amanhã ou uma notícia, é recusado em vez de adivinhado.
/// </summary>
/// <param name="Temperature">Com o grau e sem a unidade, como "30°".</param>
/// <param name="Condition">Texto do próprio Windows. Vazio quando ele só mostra a temperatura.</param>
/// <param name="Sky">Nulo quando a condição não tem um desenho correspondente.</param>
public sealed partial record TaskbarWeather(string Temperature, string Condition, WeatherSky? Sky, bool? IsDay)
{
    private static readonly string[] NotNow = ["amanha", "tomorrow", "hoje a noite", "tonight", "maxima", "minima", "high", "low of", "ate ", "until", "recorde", "record", "vai ", "will", "em breve", "soon", "mais tarde", "later"];

    // A ordem importa: "chuva com trovoadas" é tempestade, e "parcialmente ensolarado" não é céu limpo.
    private static readonly (WeatherSky Sky, string[] Words)[] Skies =
    [
        (WeatherSky.Storm, ["trovoa", "tempestade", "trovej", "raios", "thunder", "t-storm", "storm"]),
        (WeatherSky.Snow, ["neve", "nevasca", "granizo", "snow", "sleet", "hail", "flurr", "gelo", "ice"]),
        (WeatherSky.Rain, ["chuva", "chuvisco", "garoa", "pancada", "aguaceiro", "rain", "drizzle", "shower"]),
        (WeatherSky.Fog, ["neblina", "nevoeiro", "nevoa", "neblin", "bruma", "fumaca", "poeira", "fog", "mist", "haze", "hazy", "smoke", "dust"]),
        (WeatherSky.PartlyCloudy, ["parc", "partly", "partial", "predominantemente ensolarado", "mostly sunny", "mostly clear", "algumas nuvens", "poucas nuvens"]),
        (WeatherSky.Cloudy, ["nublado", "nuvens", "encoberto", "nebulos", "cloud", "overcast"]),
        (WeatherSky.Clear, ["ensolarado", "sol", "limpo", "claro", "sunny", "clear", "fair"]),
    ];

    /// <param name="texts">O nome do botão e os textos dentro dele, na ordem em que aparecem.</param>
    public static TaskbarWeather? Parse(IReadOnlyList<string> texts)
    {
        foreach (var text in texts)
        {
            if (Degrees().Match(text) is not { Success: true } match) continue;
            var before = Clean(text[..match.Index]);
            var after = Clean(text[(match.Index + match.Length)..]);
            if (IsLater(text) || before.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length > 3 || Degrees().IsMatch(after)) continue;
            // Quando a temperatura vem sozinha, a condição é um dos outros textos do botão.
            var condition = after.Length > 0 ? after : texts.Select(Clean).FirstOrDefault(t => t.Length is > 2 and < 40 && !Degrees().IsMatch(t) && !IsLater(t) && SkyOf(t) is not null) ?? (SkyOf(before) is null ? "" : before);
            if (condition.Length > 40) continue; // Uma notícia, não uma condição.
            return new(match.Groups[1].Value.Replace('−', '-') + "°", condition, SkyOf(condition), DayOf(condition));
        }

        return null;
    }

    private static readonly string[] Alerts = ["alerta", "aviso", "onda de calor", "onda de frio", "alert", "warning", "advisory", "heat wave", "watch"];

    /// <summary>O alerta que o Windows mostra no lugar da previsão, com as palavras dele. Notícias e textos longos ficam de fora.</summary>
    public static string? AlertIn(IReadOnlyList<string> texts)
    {
        foreach (var text in texts)
            foreach (var line in Clean(text).Split(['\r', '\n', '|'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                if (Clean(line) is { Length: > 4 and <= 44 } alert && !Degrees().IsMatch(alert) && StartCatalog.Normalize(alert) is var plain && Alerts.Any(a => WordStarts(plain, a))) return alert;
        return null;
    }

    internal static WeatherSky? SkyOf(string text)
    {
        var plain = StartCatalog.Normalize(text);
        foreach (var (sky, words) in Skies) if (words.Any(w => WordStarts(plain, w))) return sky;
        return null;
    }

    private static bool? DayOf(string text) => StartCatalog.Normalize(text) is var plain && (WordStarts(plain, "ensolarado") || WordStarts(plain, "sunny") || WordStarts(plain, "sol")) ? true : null;

    private static bool IsLater(string text) => StartCatalog.Normalize(text) is var plain && NotNow.Any(w => WordStarts(plain, w));

    private static bool WordStarts(string text, string word)
    {
        for (var at = text.IndexOf(word, StringComparison.Ordinal); at >= 0; at = text.IndexOf(word, at + 1, StringComparison.Ordinal)) if (at == 0 || !char.IsLetter(text[at - 1])) return true;
        return false;
    }

    private static string Clean(string text) => WidgetsWord().Replace(text, "").Trim(' ', ',', '.', ';', ':', '-', '–', '|', '\r', '\n', '\t', '\u200e', '\u200f');

    [GeneratedRegex(@"(?<![\d.,/])([-−]?\d{1,3})\s?[°º](?:\s?[CF]\b)?")]
    private static partial Regex Degrees();

    [GeneratedRegex(@"\bWidgets?\b", RegexOptions.IgnoreCase)]
    private static partial Regex WidgetsWord();
}
