using System.Globalization;
using System.Text;

namespace T9Boost.Core.Search;

/// <summary>Comparação que ignora acentos e maiúsculas e entende iniciais, como "vsc" para Visual Studio Code.</summary>
public static class SearchText
{
    public static string Fold(string text)
    {
        var result = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) result.Append(char.ToLowerInvariant(c));
        return result.ToString();
    }

    /// <summary>Zero quando não corresponde. Quanto maior, mais perto do que foi digitado. Os dois textos já chegam por <see cref="Fold"/>.</summary>
    public static int Score(string query, string name)
    {
        query = query.Trim();
        if (query.Length == 0 || name.Length == 0) return 0;
        if (name == query) return 1000;
        if (name.StartsWith(query, StringComparison.Ordinal)) return 900 - Math.Min(200, name.Length - query.Length);
        var words = name.Split([' ', '-', '_', '.', '(', ')'], StringSplitOptions.RemoveEmptyEntries);
        var wanted = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        // Cada palavra digitada começa uma palavra do nome.
        if (wanted.All(q => words.Any(w => w.StartsWith(q, StringComparison.Ordinal)))) return 650 - Math.Min(150, name.Length - query.Length);
        if (query.Length >= 2 && string.Concat(words.Select(w => w[0])).StartsWith(query, StringComparison.Ordinal)) return 500 - Math.Min(100, words.Length);
        if (query.Length >= 3 && name.Contains(query, StringComparison.Ordinal)) return 300 - Math.Min(100, name.IndexOf(query, StringComparison.Ordinal));
        return 0;
    }

    /// <summary>Endereço digitado, como "youtube.com" ou "https://github.com/x". Só http e https.</summary>
    public static Uri? Address(string text)
    {
        text = text.Trim();
        if (text.Length is < 4 or > 2000 || text.Any(char.IsWhiteSpace) || text.Any(char.IsControl)) return null;
        var complete = text.Contains("://", StringComparison.Ordinal);
        if (!Uri.TryCreate(complete ? text : "https://" + text, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http") || uri.UserInfo.Length > 0) return null;
        if (complete) return uri;
        var end = uri.Host.LastIndexOf('.');
        // "relatorio.pdf" é um arquivo; "2.5" é um número.
        return end > 0 && uri.Host[(end + 1)..] is { Length: >= 2 } suffix && suffix.All(char.IsAsciiLetter) && !FileEndings.Contains(suffix) ? uri : null;
    }

    private static readonly HashSet<string> FileEndings = new(StringComparer.OrdinalIgnoreCase)
    {
        "pdf", "doc", "docx", "xls", "xlsx", "ppt", "pptx", "txt", "jpg", "jpeg", "png", "gif", "webp", "mp", "zip", "rar", "exe", "msi", "psd", "ai", "json", "xml", "csv", "html", "css", "js", "ts", "cs", "py", "md", "ini", "cfg", "log", "dll", "ico", "svg", "wav", "avi", "mkv",
    };
}
