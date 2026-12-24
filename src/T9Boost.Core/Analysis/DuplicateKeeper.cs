using System.Text.RegularExpressions;
using T9Boost.Core.Files;

namespace T9Boost.Core.Analysis;

public enum KeepRule
{
    /// <summary>A cópia organizada: fora de Downloads e sem "cópia" ou "(1)" no nome.</summary>
    BestPlace,
    Newest,
    Oldest,
}

/// <summary>Escolhe qual cópia permanece. A data não prova qual é a original; por isso a regra é sempre visível e pode ser trocada.</summary>
public static partial class DuplicateKeeper
{
    private static readonly string[] PassingFolders = ["downloads", "temp", "tmp", "desktop"];

    public static DuplicateFile Keep(DuplicateGroup group, KeepRule rule) => rule switch
    {
        KeepRule.Newest => group.Files.OrderByDescending(f => f.ModifiedUtc).ThenByDescending(f => f.CreatedUtc).ThenBy(f => f.Path.Length).First(),
        KeepRule.Oldest => group.Files.OrderBy(f => f.CreatedUtc < f.ModifiedUtc ? f.CreatedUtc : f.ModifiedUtc).ThenBy(f => f.Path.Length).First(),
        _ => group.Files.OrderBy(Clutter).ThenBy(f => f.Path.Length).ThenBy(f => f.Path, PathGuard.Comparer).First(),
    };

    /// <summary>Imediatamente antes de remover: uma cópia que não foi escolhida precisa continuar no disco, com o tamanho e a data analisados.</summary>
    public static bool KeepsOne(DuplicateGroup group, IReadOnlySet<string> removing) => group.Files.Any(f =>
    {
        if (removing.Contains(f.Path)) return false;
        var info = new FileInfo(f.Path);
        return info.Exists && info.Length == f.Size && SafeFileMover.SameTime(info.LastWriteTimeUtc, f.ModifiedUtc);
    });

    private static int Clutter(DuplicateFile file)
    {
        var score = CopyName().IsMatch(Path.GetFileNameWithoutExtension(file.Path)) ? 2 : 0;
        return PathGuard.Ancestors(file.Path).Any(d => PassingFolders.Contains(Path.GetFileName(d).ToLowerInvariant())) ? score + 1 : score;
    }

    [GeneratedRegex(@"\(\d+\)$|\bc[oó]pia\b|\bcopy\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CopyName();
}
