using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace T9Boost.Core.StartMenu;

/// <summary>
/// Deixa em um SVG só o desenho. O arquivo vem de fora e o formato permite programas, endereços da internet e outros arquivos do computador:
/// nada disso chega a quem desenha.
/// </summary>
public static partial class SvgCleaner
{
    private const long Largest = 8 * 1024 * 1024;
    private static readonly HashSet<string> Removed = new(StringComparer.OrdinalIgnoreCase) { "script", "foreignObject", "iframe", "audio", "video", "a" };

    /// <summary>Nulo quando o arquivo não é um SVG que dê para ler.</summary>
    public static byte[]? Clean(Stream source)
    {
        try
        {
            // Alguns programas antigos declaram abreviações no começo do arquivo; elas valem, com limite, e nenhum endereço é aberto.
            using var reader = XmlReader.Create(source, new XmlReaderSettings { DtdProcessing = DtdProcessing.Parse, XmlResolver = null, MaxCharactersFromEntities = 100_000, MaxCharactersInDocument = Largest, IgnoreComments = true, IgnoreProcessingInstructions = true });
            var document = XDocument.Load(reader);
            if (document.Root is not { Name.LocalName: "svg" } root) return null;
            document.DocumentType?.Remove();
            foreach (var link in root.Descendants().Where(e => e.Name.LocalName == "a").ToList()) link.ReplaceWith(link.Nodes()); // O desenho dentro de um link continua.
            foreach (var element in root.Descendants().Where(e => Removed.Contains(e.Name.LocalName)).ToList()) element.Remove();
            foreach (var element in root.DescendantsAndSelf().ToList())
            {
                foreach (var attribute in element.Attributes().Where(a => !a.IsNamespaceDeclaration).ToList())
                {
                    var name = attribute.Name.LocalName;
                    if (name.StartsWith("on", StringComparison.OrdinalIgnoreCase) || (name is "href" or "src" && !IsInside(attribute.Value)) || attribute.Name == XNamespace.Xml + "base") attribute.Remove();
                    else if (attribute.Value.Contains("url", StringComparison.OrdinalIgnoreCase) || attribute.Value.Contains('\\')) attribute.Value = CleanStyle(attribute.Value);
                }

                if (element.Name.LocalName == "style") element.Value = CleanStyle(element.Value);
            }

            using var clean = new MemoryStream();
            document.Save(clean, SaveOptions.DisableFormatting);
            return clean.ToArray();
        }
        catch (Exception e) when (e is XmlException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Uma parte do próprio desenho ou uma imagem guardada dentro dele.</summary>
    private static bool IsInside(string address) => address.TrimStart() is var a && (a.StartsWith('#') || a.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase));

    private static string CleanStyle(string style) =>
        Address().Replace(Import().Replace(style.Replace("\\", "", StringComparison.Ordinal), ""), m => IsInside(m.Groups[1].Value.Trim(' ', '"', '\'')) ? m.Value : "none");

    [GeneratedRegex(@"@import[^;]*;?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Import();

    [GeneratedRegex(@"url\(([^)]*)\)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Address();
}
