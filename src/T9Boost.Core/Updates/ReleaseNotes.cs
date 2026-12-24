namespace T9Boost.Core.Updates;

public enum NoteKind
{
    Paragraph,
    Heading,
    Item,
}

public enum NoteStyle
{
    Normal,
    Strong,
    Code,
}

public sealed record NoteSpan(string Text, NoteStyle Style);

public sealed record NoteBlock(NoteKind Kind, IReadOnlyList<NoteSpan> Spans);

/// <summary>Lê o pouco de Markdown usado nas notas de versão: títulos, listas, negrito, código e links. O resto aparece como texto.</summary>
public static class ReleaseNotes
{
    public static IReadOnlyList<NoteBlock> Parse(string? notes)
    {
        var blocks = new List<NoteBlock>();
        foreach (var raw in (notes ?? "").Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            var title = line.TrimStart('#');
            if (title.Length < line.Length && title.StartsWith(' ')) blocks.Add(new(NoteKind.Heading, Spans(title.Trim())));
            else if (line.StartsWith("- ", StringComparison.Ordinal) || line.StartsWith("* ", StringComparison.Ordinal)) blocks.Add(new(NoteKind.Item, Spans(line[2..].Trim())));
            else blocks.Add(Spans(line) is [{ Style: NoteStyle.Strong }] whole ? new(NoteKind.Heading, whole) : new(NoteKind.Paragraph, Spans(line)));
        }

        return blocks;
    }

    private static List<NoteSpan> Spans(string text)
    {
        var spans = new List<NoteSpan>();
        var plain = new System.Text.StringBuilder();
        for (var i = 0; i < text.Length;)
        {
            if (Between(text, i, "**", "**") is { } strong) Add(strong, NoteStyle.Strong, strong.Length + 4);
            else if (Between(text, i, "`", "`") is { } code) Add(code, NoteStyle.Code, code.Length + 2);
            else if (Between(text, i, "[", "](") is { } label && text.IndexOf(')', i + label.Length + 3) is > 0 and var end)
            {
                plain.Append(label);
                i = end + 1;
            }
            else plain.Append(text[i++]);

            void Add(string value, NoteStyle style, int length)
            {
                Flush();
                spans.Add(new(value, style));
                i += length;
            }
        }

        Flush();
        return spans;

        void Flush()
        {
            if (plain.Length > 0) spans.Add(new(plain.ToString(), NoteStyle.Normal));
            plain.Clear();
        }
    }

    /// <summary>Texto entre os marcadores que começam nesta posição. Marcador sem par fica como texto comum.</summary>
    private static string? Between(string text, int start, string open, string close)
    {
        if (string.CompareOrdinal(text, start, open, 0, open.Length) != 0) return null;
        var from = start + open.Length;
        var end = text.IndexOf(close, from, StringComparison.Ordinal);
        return end > from ? text[from..end] : null;
    }
}
