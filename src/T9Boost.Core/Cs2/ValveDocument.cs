using System.Text;
using System.Text.RegularExpressions;

namespace T9Boost.Core.Cs2;

/// <summary>
/// Arquivo de configuração da Valve aberto para alterar valores que já existem. Cada linha é guardada como veio: ordem, comentários,
/// espaços e chaves desconhecidas continuam iguais. Um arquivo com qualquer linha fora do formato esperado não é aberto.
/// </summary>
public sealed partial class ValveDocument
{
    private const int Largest = 1024 * 1024;
    private static readonly UTF8Encoding Strict = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private readonly List<string> _lines;
    private readonly Dictionary<string, int> _index;
    private readonly bool _mark;

    private ValveDocument(List<string> lines, Dictionary<string, int> index, bool mark) => (_lines, _index, _mark) = (lines, index, mark);

    /// <summary>Chaves com valor. Uma chave repetida em outra seção é ambígua e fica de fora.</summary>
    public IEnumerable<string> Keys => _index.Where(i => i.Value >= 0).Select(i => i.Key);

    public string? this[string key] => _index.TryGetValue(key, out var line) && line >= 0 ? Pair().Match(_lines[line]).Groups["value"].Value : null;

    public static ValveDocument? Parse(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length is 0 or > Largest) return null;
        var mark = bytes.StartsWith(Encoding.UTF8.Preamble);
        string text;
        try
        {
            text = Strict.GetString(mark ? bytes[3..] : bytes);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }

        // Só o \n separa: um \r antes dele continua no fim da linha e é devolvido como veio.
        var lines = text.Split('\n').ToList();
        var index = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var (depth, sections, named) = (0, 0, false);
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i].Trim();
            if (line.Length == 0 || line.StartsWith("//", StringComparison.Ordinal)) continue;
            if (line == "{")
            {
                if (!named) return null;
                (depth, sections, named) = (depth + 1, sections + 1, false);
            }
            else if (line == "}")
            {
                if (named || --depth < 0) return null;
            }
            else if (!named && depth > 0 && Pair().Match(lines[i]) is { Success: true } pair)
            {
                var key = pair.Groups["key"].Value;
                index[key] = index.ContainsKey(key) ? -1 : i;
            }
            else if (!named && Name().IsMatch(line)) named = true;
            else return null;
        }

        return depth == 0 && sections > 0 && !named ? new(lines, index, mark) : null;
    }

    /// <summary>Só troca o valor de uma chave que já existe. Criar chaves seria adivinhar o que esta versão do jogo aceita.</summary>
    public bool Set(string key, string value)
    {
        if (!_index.TryGetValue(key, out var line) || line < 0 || !Value().IsMatch(value)) return false;
        _lines[line] = Pair().Replace(_lines[line], m => m.Groups["start"].Value + value + m.Groups["end"].Value, 1);
        return true;
    }

    public byte[] ToBytes()
    {
        var body = Strict.GetBytes(string.Join('\n', _lines));
        return _mark ? [.. Encoding.UTF8.Preamble, .. body] : body;
    }

    [GeneratedRegex("""^(?<start>\s*"(?<key>[^"\\]+)"\s*")(?<value>[^"\\]*)(?<end>"\s*(//.*)?)$""", RegexOptions.ExplicitCapture)]
    private static partial Regex Pair();

    [GeneratedRegex("""^"[^"\\]+"$""")]
    private static partial Regex Name();

    [GeneratedRegex(@"^-?\d{1,6}(\.\d{1,6})?$")]
    private static partial Regex Value();
}
