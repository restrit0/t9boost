using T9Boost.Core.Common;

namespace T9Boost.Core.Files;

/// <summary>Pasta que uma ferramenta de desenvolvimento recria com um comando. O código do projeto nunca faz parte dela.</summary>
/// <param name="LastActivityUtc">Última alteração em um arquivo do próprio projeto. Nulo quando não foi possível determinar.</param>
public sealed record DevelopmentResidue(string Path, string Project, string Kind, long Size, DateTime? LastActivityUtc, string Restore, string? Refusal)
{
    public string ProjectName => System.IO.Path.GetFileName(Project);
}

/// <summary>
/// Encontra e valida dependências e builds recriáveis. A lista de nomes é fechada e cada um exige, ao lado, o arquivo que prova como recriá-lo.
/// A mesma verificação é refeita a partir do disco imediatamente antes da remoção.
/// </summary>
public static class DevelopmentResidues
{
    /// <summary>Um projeto alterado neste período está em uso: suas dependências ficam protegidas.</summary>
    public static readonly TimeSpan ActiveWindow = TimeSpan.FromDays(30);

    private const int ActivityEntries = 20_000;

    private sealed record Rule(string Name, string Kind, string[] Markers, string? InnerMarker = null);

    private static readonly Rule[] Rules =
    [
        new("node_modules", "Dependências do Node.js", ["package.json"]),
        new(".next", "Build do Next.js", ["package.json"]),
        new(".nuxt", "Build do Nuxt", ["package.json"]),
        new(".svelte-kit", "Build do SvelteKit", ["package.json"]),
        new(".turbo", "Cache do Turborepo", ["package.json"]),
        new(".parcel-cache", "Cache do Parcel", ["package.json"]),
        new(".angular", "Cache do Angular", ["angular.json"]),
        new("target", "Build do Rust", ["Cargo.toml"], "CACHEDIR.TAG"),
    ];

    private static readonly HashSet<string> SkippedInActivity = new(Rules.Select(r => r.Name).Append(".git"), PathGuard.Comparer);

    /// <summary>Lê o mapa de armazenamento já pronto, sem percorrer o disco outra vez.</summary>
    public static IReadOnlyList<DevelopmentResidue> Find(FolderNode root, ProtectionPolicy policy, DateTime nowUtc, CancellationToken cancellation)
    {
        var found = new List<DevelopmentResidue>();
        var stack = new Stack<FolderNode>([root]);
        while (stack.TryPop(out var node))
        {
            cancellation.ThrowIfCancellationRequested();
            foreach (var child in node.Children)
            {
                if (RuleOf(child.Name) is not null)
                {
                    if (Describe(child.FullPath, child.Size, policy, nowUtc) is { } residue) found.Add(residue);
                    // Um node_modules não é percorrido: o que há dentro já faz parte dele.
                    if (child.Name.Equals("node_modules", PathGuard.Comparison)) continue;
                }

                if (!policy.CheckDirectoryLocation(child.FullPath).IsProtected) stack.Push(child);
            }
        }

        return [.. found.OrderByDescending(r => r.Size)];
    }

    /// <returns>Nulo quando a pasta não é um resíduo reconhecido. Um resíduo com <c>Refusal</c> existe, mas não pode ser removido.</returns>
    public static DevelopmentResidue? Describe(string path, long size, ProtectionPolicy policy, DateTime nowUtc)
    {
        try
        {
            var project = Path.GetDirectoryName(path);
            if (project is null || RuleOf(Path.GetFileName(path)) is not { } rule) return null;
            if (!rule.Markers.Any(m => File.Exists(Path.Combine(project, m)))) return null;
            if (rule.InnerMarker is not null && !File.Exists(Path.Combine(path, rule.InnerMarker))) return null;
            if (PathGuard.ContainsReparsePoint(path, Path.GetPathRoot(path)!)) return null;
            foreach (var directory in PathGuard.Ancestors(path))
                if (policy.CheckDirectoryLocation(directory).IsProtected || IsApplication(directory)) return null;

            var activity = LastActivity(project);
            var refusal = activity is { } last && nowUtc - last < ActiveWindow
                ? $"Projeto em uso: alterado {(nowUtc - last < TimeSpan.FromDays(1) ? "hoje" : $"há {Format.Age(last, nowUtc)}")}" : null;
            return new(path, project, rule.Kind, size, activity, RestoreCommand(rule, project), refusal);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static Rule? RuleOf(string name) => Array.Find(Rules, r => r.Name.Equals(name, PathGuard.Comparison));

    private static string RestoreCommand(Rule rule, string project) => rule.Name switch
    {
        "node_modules" when File.Exists(Path.Combine(project, "pnpm-lock.yaml")) => "pnpm install",
        "node_modules" when File.Exists(Path.Combine(project, "yarn.lock")) => "yarn install",
        "node_modules" when File.Exists(Path.Combine(project, "bun.lock")) || File.Exists(Path.Combine(project, "bun.lockb")) => "bun install",
        "node_modules" => "npm install",
        "target" => "cargo build",
        _ => "",
    };

    /// <summary>Programas instalados também trazem um node_modules, que não pode ser recriado.</summary>
    private static bool IsApplication(string directory)
    {
        bool executable = false, library = false;
        foreach (var file in Directory.EnumerateFiles(directory))
        {
            var name = Path.GetFileName(file);
            if (name.StartsWith("unins0", PathGuard.Comparison)) return true;
            executable |= name.EndsWith(".exe", PathGuard.Comparison);
            library |= name.EndsWith(".dll", PathGuard.Comparison);
            if (executable && library) return true;
        }

        return false;
    }

    private static DateTime? LastActivity(string project)
    {
        DateTime latest = default;
        foreach (var trace in new[] { "HEAD", "index", "FETCH_HEAD", Path.Combine("logs", "HEAD") })
        {
            var file = new FileInfo(Path.Combine(project, ".git", trace));
            if (file.Exists && file.LastWriteTimeUtc > latest) latest = file.LastWriteTimeUtc;
        }

        var items = new List<DirectoryItem>();
        var queue = new Queue<string>([project]);
        var visited = 0;
        while (queue.TryDequeue(out var directory))
        {
            if (!DirectoryReader.TryRead(directory, items)) return null;
            foreach (var item in items)
            {
                if (++visited > ActivityEntries) return null;
                if (item.IsReparsePoint || SkippedInActivity.Contains(item.Name) || item.Name.Contains(FileOperationNames.Removing, PathGuard.Comparison)) continue;
                if (item.IsDirectory) queue.Enqueue(Path.Combine(directory, item.Name));
                else if (item.ModifiedUtc > latest) latest = item.ModifiedUtc;
            }
        }

        return latest == default ? null : latest;
    }
}

internal static class FileOperationNames
{
    /// <summary>Sufixo de uma pasta cuja remoção já começou.</summary>
    public const string Removing = ".t9-removendo";
}
