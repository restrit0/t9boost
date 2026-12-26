using System.Text;

namespace T9Boost.Core.Search;

/// <summary>
/// Consulta ao índice do Windows. O texto do usuário vira apenas letras, números e espaços antes de entrar nela: aspas, curingas e
/// operadores não passam.
/// </summary>
public static class IndexQuery
{
    private const int MaximumWords = 6, MaximumLength = 100;

    /// <returns>Nulo quando não sobra nada para procurar.</returns>
    public static string? Build(string text, bool contents, int limit)
    {
        var words = Words(text);
        if (words.Count == 0) return null;
        var all = string.Join(" AND ", words.Select(w => $"\"{w}*\""));
        var where = $"CONTAINS(System.ItemNameDisplay, '{all}')";
        if (contents) where = $"({where} OR CONTAINS(System.Search.Contents, '{all}'))";
        return $"SELECT TOP {Math.Clamp(limit, 1, 50)} System.ItemPathDisplay, System.ItemNameDisplay, System.ItemType, System.DateModified FROM SystemIndex WHERE SCOPE='file:' AND {where} ORDER BY System.DateModified DESC";
    }

    public static IReadOnlyList<string> Words(string text)
    {
        var clean = new StringBuilder();
        foreach (var c in text.Take(MaximumLength)) clean.Append(char.IsLetterOrDigit(c) ? c : ' ');
        return [.. clean.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(MaximumWords)];
    }
}
