using System.Diagnostics.CodeAnalysis;

namespace T9Boost.Core.Files;

/// <summary>Validação de caminhos. Toda operação que altera arquivos passa por aqui antes de tocar no disco.</summary>
public static class PathGuard
{
    public static readonly StringComparison Comparison = StringComparison.OrdinalIgnoreCase;
    public static readonly StringComparer Comparer = StringComparer.OrdinalIgnoreCase;

    /// <summary>
    /// Normaliza um caminho absoluto e recusa formas ambíguas: relativos, caminhos de dispositivo,
    /// fluxos alternativos e nomes terminados em ponto ou espaço, que o Win32 reinterpreta silenciosamente.
    /// </summary>
    public static bool TryNormalize(string? path, [NotNullWhen(true)] out string? normalized)
    {
        normalized = null;
        if (string.IsNullOrWhiteSpace(path) || path.Contains('\0')) return false;
        if (path.StartsWith(@"\\?\", StringComparison.Ordinal) || path.StartsWith(@"\\.\", StringComparison.Ordinal)) return false;
        if (!Path.IsPathFullyQualified(path)) return false;

        var root = Path.GetPathRoot(path)!;
        foreach (var segment in path[root.Length..].Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
        {
            if (segment is "." or "..") return false;
            if (OperatingSystem.IsWindows() && segment.Length > 0 && (segment[^1] is '.' or ' ' || segment.Contains(':'))) return false;
        }

        var full = Path.GetFullPath(path);
        normalized = full.Length > Path.GetPathRoot(full)!.Length ? Path.TrimEndingDirectorySeparator(full) : full;
        return true;
    }

    /// <summary>Verdadeiro quando <paramref name="path"/> é a própria raiz ou está dentro dela.</summary>
    public static bool IsInside(string path, string root)
    {
        if (!path.StartsWith(root, Comparison)) return false;
        return path.Length == root.Length
            || Path.EndsInDirectorySeparator(root)
            || path[root.Length] == Path.DirectorySeparatorChar;
    }

    public static bool IsStrictlyInside(string path, string root) =>
        IsInside(path, root) && Path.TrimEndingDirectorySeparator(path).Length > Path.TrimEndingDirectorySeparator(root).Length;

    /// <summary>Procura links simbólicos, junctions ou pontos de montagem entre a raiz (inclusive) e o caminho (inclusive).</summary>
    public static bool ContainsReparsePoint(string path, string root)
    {
        var current = path;
        while (current is not null && IsInside(current, root))
        {
            // Raízes de volume podem ser pontos de montagem legítimos e não são links.
            if (Path.GetPathRoot(current) == current) return false;
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) return true;
            current = Path.GetDirectoryName(current);
        }

        return false;
    }

    public static IEnumerable<string> Ancestors(string path)
    {
        for (var current = Path.GetDirectoryName(path); current is not null; current = Path.GetDirectoryName(current)) yield return current;
    }
}
