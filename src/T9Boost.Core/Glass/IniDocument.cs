using System.Text;

namespace T9Boost.Core.Glass;

/// <summary>Arquivos INI no formato lido pelo Windhawk: UTF-16 com marca inicial, seções e "nome=valor".</summary>
public sealed class IniDocument
{
    private readonly List<(string Name, List<KeyValuePair<string, string>> Values)> _sections = [];

    public static Encoding Encoding { get; } = new UnicodeEncoding(bigEndian: false, byteOrderMark: true);

    public IniDocument Add(string section, IEnumerable<KeyValuePair<string, string>> values)
    {
        var list = values.ToList();
        if (list.Any(v => v.Key.Length == 0 || v.Key[0] is '[' or ';' || v.Key.Contains('=') || (v.Key + v.Value).AsSpan().IndexOfAny('\r', '\n', '\0') >= 0)) throw new ArgumentException("Valor inválido para um arquivo INI.", nameof(values));
        _sections.Add((section, list));
        return this;
    }

    public string? Get(string section, string name) =>
        _sections.Where(s => s.Name.Equals(section, StringComparison.OrdinalIgnoreCase)).SelectMany(s => s.Values).Where(v => v.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Select(v => v.Value).FirstOrDefault();

    public static IniDocument Parse(string text)
    {
        var document = new IniDocument();
        List<KeyValuePair<string, string>>? current = null;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim().TrimStart('\uFEFF');
            if (line.Length == 0 || line[0] == ';') continue;
            if (line[0] == '[' && line[^1] == ']')
            {
                document._sections.Add((line[1..^1], current = []));
                continue;
            }

            var equals = line.IndexOf('=');
            if (equals <= 0 || current is null) continue;
            var value = line[(equals + 1)..].Trim();
            if (value.Length >= 2 && (value[0] is '"' or '\'') && value[^1] == value[0]) value = value[1..^1];
            current.Add(new(line[..equals].TrimEnd(), value));
        }

        return document;
    }

    public override string ToString()
    {
        var text = new StringBuilder();
        foreach (var (name, values) in _sections)
        {
            text.Append('[').Append(name).Append("]\r\n");
            foreach (var (key, value) in values)
            {
                // O Windows retira um par de aspas ou espaços nas pontas: com aspas em volta, o valor chega inteiro.
                var quote = value.Length > 0 && (value[0] is '"' or '\'' or ' ' || value[^1] == ' ');
                text.Append(key).Append('=').Append(quote ? $"\"{value}\"" : value).Append("\r\n");
            }
        }

        return text.ToString();
    }
}
