using System.Collections.Frozen;
using System.IO.Enumeration;
using T9Boost.Core.Common;
using T9Boost.Core.Files;

namespace T9Boost.Core.Cleaning;

public sealed record RuleAnalysis(CleaningRule Rule, long Files, long Bytes, string? Blocked, bool SizeUnknown = false)
{
    public bool CanRun => Blocked is null && (Files > 0 || SizeUnknown);
}

public sealed record RuleResult(string RuleId, long Removed, long Bytes, long Skipped, string? Message = null, bool Failed = false);

/// <summary>Executa as regras do catálogo. A mesma verificação é feita na análise e outra vez, por arquivo, na remoção.</summary>
public sealed class CleaningEngine(CleaningEnvironment environment, IFilePlatform platform, Func<string, bool> isProcessRunning, TimeProvider? clock = null)
{
    private const int MaximumDepth = 40;

    /// <summary>Segunda barreira: nomes que guardam dados do usuário nunca são removidos, mesmo que apareçam dentro de um cache.</summary>
    private static readonly FrozenSet<string> NeverRemove = new[]
    {
        "Cookies", "Cookies-journal", "Login Data", "Login Data For Account", "Web Data", "History", "Bookmarks", "Preferences", "Secure Preferences",
        "Local State", "Local Storage", "Session Storage", "Sessions", "IndexedDB", "Extensions", "Extension State", "Local Extension Settings",
        "Sync Extension Settings", "Network", "databases", "Service Worker", "File System", "key4.db", "logins.json", "cookies.sqlite", "places.sqlite",
        "sessionstore.jsonlz4", "User", "Backups", "Workspaces", "desktop.ini",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public RuleAnalysis Analyze(CleaningRule rule, PauseGate gate, CancellationToken cancellation)
    {
        if (rule.Method != CleaningMethod.Files) return new(rule, 0, 0, null, SizeUnknown: true);
        long files = 0, bytes = 0;
        foreach (var file in Enumerate(rule, gate, cancellation, null))
        {
            files++;
            bytes += file.Length;
        }

        return new(rule, files, bytes, files > 0 ? BlockedBy(rule) : null);
    }

    public RuleResult Execute(CleaningRule rule, bool simulate, PauseGate gate, CancellationToken cancellation, IProgress<string>? progress = null)
    {
        if (rule.Method != CleaningMethod.Files) throw new NotSupportedException($"A regra {rule.Id} usa um mecanismo próprio do Windows.");
        if (BlockedBy(rule) is { } blocked) return new(rule.Id, 0, 0, 0, blocked);

        using var background = platform.BeginBackgroundWork();
        long removed = 0, bytes = 0, skipped = 0;
        var emptied = new HashSet<string>(PathGuard.Comparer);
        foreach (var file in Enumerate(rule, gate, cancellation, emptied))
        {
            if (removed % 100 == 0) progress?.Report(file.Path);
            if (simulate || TryDelete(file))
            {
                removed++;
                bytes += file.Length;
            }
            else
            {
                skipped++;
            }
        }

        if (!simulate) RemoveEmptyDirectories(rule, emptied);
        return new(rule.Id, removed, bytes, skipped);
    }

    private string? BlockedBy(CleaningRule rule) =>
        rule.BlockingProcesses.Any(isProcessRunning) ? $"Feche o {rule.BlockingName ?? rule.Name} para limpar este item" : null;

    private readonly record struct Candidate(string Path, long Length, DateTime ModifiedUtc, TimeSpan MinimumAge);

    private IEnumerable<Candidate> Enumerate(CleaningRule rule, PauseGate gate, CancellationToken cancellation, HashSet<string>? visited)
    {
        var items = new List<DirectoryItem>();
        foreach (var target in rule.Targets(environment))
        {
            foreach (var root in Expand(target.Directory))
            {
                var stack = new Stack<(string Path, int Depth)>([(root, 0)]);
                while (stack.TryPop(out var current))
                {
                    cancellation.ThrowIfCancellationRequested();
                    gate.Wait(cancellation);
                    if (!DirectoryReader.TryRead(current.Path, items)) continue;
                    if (current.Depth > 0) visited?.Add(current.Path);
                    foreach (var item in items.ToArray())
                    {
                        if (item.IsReparsePoint || NeverRemove.Contains(item.Name)) continue;
                        var path = Path.Combine(current.Path, item.Name);
                        if (item.IsDirectory)
                        {
                            if (target.Recursive && current.Depth < MaximumDepth) stack.Push((path, current.Depth + 1));
                            continue;
                        }

                        if ((item.Attributes & FileAttributes.System) != 0 && target.Pattern == "*") continue;
                        if (!FileSystemName.MatchesSimpleExpression(target.Pattern, item.Name)) continue;
                        if (IsOldEnough(item.CreatedUtc, item.ModifiedUtc, target.MinimumAge)) yield return new(path, item.Length, item.ModifiedUtc, target.MinimumAge);
                    }
                }
            }
        }
    }

    private bool IsOldEnough(DateTime created, DateTime modified, TimeSpan minimum) =>
        minimum == TimeSpan.Zero || _clock.GetUtcNow().UtcDateTime - (created > modified ? created : modified) >= minimum;

    private bool TryDelete(Candidate file)
    {
        try
        {
            var info = new FileInfo(file.Path);
            if (!info.Exists || (info.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0) return false;
            if (info.Length != file.Length || info.LastWriteTimeUtc != file.ModifiedUtc || !IsOldEnough(info.CreationTimeUtc, info.LastWriteTimeUtc, file.MinimumAge)) return false;
            // Abrir sem compartilhamento falha se qualquer programa estiver com o arquivo aberto.
            using (new FileStream(file.Path, FileMode.Open, FileAccess.Read, FileShare.None, 1))
            {
            }

            File.Delete(file.Path);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void RemoveEmptyDirectories(CleaningRule rule, HashSet<string> visited)
    {
        foreach (var directory in visited.OrderByDescending(d => d.Length))
        {
            try
            {
                // Uma pasta que já estava vazia pode pertencer a um programa em execução; em pastas temporárias só remove as antigas.
                if (Directory.EnumerateFileSystemEntries(directory).Any()) continue;
                if (rule.Id.EndsWith(".temp", StringComparison.Ordinal) && Directory.GetCreationTimeUtc(directory) > DateTime.UtcNow.AddDays(-3)) continue;
                Directory.Delete(directory, recursive: false);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Em uso ou sem permissão: permanece.
            }
        }
    }

    /// <summary>Expande curingas de pasta e recusa qualquer alvo que passe por link simbólico ou junction.</summary>
    private static IEnumerable<string> Expand(string directory)
    {
        var root = Path.GetPathRoot(directory)!;
        IEnumerable<string> current = [root];
        foreach (var segment in directory[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            current = segment.Contains('*')
                ? current.SelectMany(d => SafeDirectories(d, segment)).ToArray()
                : current.Select(d => Path.Combine(d, segment)).Where(Directory.Exists).ToArray();
        }

        return current.Where(d =>
        {
            try
            {
                return !PathGuard.ContainsReparsePoint(d, root);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        });
    }

    private static string[] SafeDirectories(string parent, string pattern)
    {
        try
        {
            return Directory.GetDirectories(parent, pattern);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
