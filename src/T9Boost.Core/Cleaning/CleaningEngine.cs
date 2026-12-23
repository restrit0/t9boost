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

        foreach (var item in WholeItems(rule, gate, cancellation))
        {
            files += item.Count;
            bytes += item.Bytes;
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

        if (!simulate) RemoveEmptyDirectories(emptied);

        foreach (var item in WholeItems(rule, gate, cancellation))
        {
            progress?.Report(item.Path);
            if (!simulate && IsBusy(item))
            {
                skipped += item.Count;
                continue;
            }

            if (simulate)
            {
                (removed, bytes) = (removed + item.Count, bytes + item.Bytes);
                continue;
            }

            foreach (var file in item.Files)
            {
                cancellation.ThrowIfCancellationRequested();
                if (TryDelete(file, clearReadOnly: true)) (removed, bytes) = (removed + 1, bytes + file.Length);
                else skipped++;
            }

            var gone = RemoveDirectories(item);
            if (item.Files.Count == 0) (removed, skipped) = gone ? (removed + 1, skipped) : (removed, skipped + 1);
        }

        return new(rule.Id, removed, bytes, skipped);
    }

    private string? BlockedBy(CleaningRule rule) =>
        rule.BlockingProcesses.Any(isProcessRunning) ? $"Feche o {rule.BlockingName ?? rule.Name} para limpar este item" : null;

    private readonly record struct Candidate(string Path, long Length, DateTime ModifiedUtc, TimeSpan MinimumAge);

    private IEnumerable<Candidate> Enumerate(CleaningRule rule, PauseGate gate, CancellationToken cancellation, HashSet<string>? visited)
    {
        var items = new List<DirectoryItem>();
        foreach (var target in rule.Targets(environment).Where(t => !t.WholeItems))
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

    /// <summary>Um arquivo ou subpasta da pasta Temp, com tudo o que há dentro. Links não são seguidos.</summary>
    private sealed record TempItem(string Path, List<Candidate> Files, List<string> Directories, List<string> Links)
    {
        /// <summary>Uma pasta vazia também conta como um item: ela ocupa a lista que o usuário vê.</summary>
        public long Count => Math.Max(1, Files.Count);
        public long Bytes => Files.Sum(f => f.Length);
    }

    /// <summary>
    /// Pastas que vários programas dividem dentro de Temp: a unidade passa a ser cada item delas, para que um arquivo em uso não segure o resto.
    /// O Claude Code guarda ali o trabalho de sessões que podem continuar abertas; por isso recebe um prazo maior.
    /// </summary>
    private static readonly Dictionary<string, TimeSpan> SharedTempFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Adobe"] = TimeSpan.Zero, ["Low"] = TimeSpan.Zero, ["claude"] = TimeSpan.FromDays(3),
    };

    /// <summary>Um repositório Git dentro de Temp costuma ser uma cópia descartável, mas só sai depois de uma semana parado.</summary>
    private static readonly TimeSpan RepositoryAge = TimeSpan.FromDays(7);

    private IEnumerable<TempItem> WholeItems(CleaningRule rule, PauseGate gate, CancellationToken cancellation)
    {
        foreach (var target in rule.Targets(environment).Where(t => t.WholeItems))
        {
            // A variável TEMP pode ter sido apontada para outro lugar. Fora de uma pasta com esse nome, nada é considerado descartável.
            if (!target.Directory.Split(Path.DirectorySeparatorChar).TakeLast(2).Any(s => s.ToUpperInvariant() is "TEMP" or "TMP")) continue;
            foreach (var root in Expand(target.Directory))
            {
                var roots = new Queue<(string Path, TimeSpan Age)>([(root, target.MinimumAge)]);
                while (roots.TryDequeue(out var folder))
                {
                    var entries = new List<DirectoryItem>();
                    if (!DirectoryReader.TryRead(folder.Path, entries)) continue;
                    foreach (var entry in entries.Where(e => !e.IsReparsePoint))
                    {
                        cancellation.ThrowIfCancellationRequested();
                        gate.Wait(cancellation);
                        var path = Path.Combine(folder.Path, entry.Name);
                        if (entry.IsDirectory && folder.Path == root && SharedTempFolders.TryGetValue(entry.Name, out var age))
                            roots.Enqueue((path, age > folder.Age ? age : folder.Age));
                        else if (ReadItem(path, entry, folder.Age, cancellation) is { } item)
                            yield return item;
                    }
                }
            }
        }
    }

    /// <returns>Nulo quando algo dentro do item é recente demais ou não pôde ser lido.</returns>
    private TempItem? ReadItem(string path, DirectoryItem entry, TimeSpan minimum, CancellationToken cancellation)
    {
        var item = new TempItem(path, [], [], []);
        if (!IsOldEnough(entry.CreatedUtc, entry.ModifiedUtc, minimum)) return null;
        if (!entry.IsDirectory)
        {
            item.Files.Add(new(path, entry.Length, entry.ModifiedUtc, minimum));
            return item;
        }

        var stack = new Stack<(string Path, int Depth)>([(path, 0)]);
        var children = new List<DirectoryItem>();
        var newest = Newest(entry);
        var repository = false;
        while (stack.TryPop(out var current))
        {
            cancellation.ThrowIfCancellationRequested();
            if (current.Depth > MaximumDepth || !DirectoryReader.TryRead(current.Path, children)) return null;
            item.Directories.Add(current.Path);
            foreach (var child in children)
            {
                var childPath = Path.Combine(current.Path, child.Name);
                if (child.IsReparsePoint)
                {
                    item.Links.Add(childPath);
                    continue;
                }

                if (!IsOldEnough(child.CreatedUtc, child.ModifiedUtc, minimum)) return null;
                if (Newest(child) > newest) newest = Newest(child);
                repository |= child.Name.Equals(".git", StringComparison.OrdinalIgnoreCase);
                if (child.IsDirectory) stack.Push((childPath, current.Depth + 1));
                else item.Files.Add(new(childPath, child.Length, child.ModifiedUtc, minimum));
            }
        }

        return repository && !IsOldEnough(newest, newest, RepositoryAge) ? null : item;
        static DateTime Newest(DirectoryItem i) => i.CreatedUtc > i.ModifiedUtc ? i.CreatedUtc : i.ModifiedUtc;
    }

    /// <summary>
    /// Verdadeiro se qualquer arquivo do item estiver aberto. Pedir escrita, sem gravar nada, também revela programas em execução:
    /// o Windows permite ler um executável carregado, mas não abri-lo para alteração.
    /// </summary>
    private static bool IsBusy(TempItem item)
    {
        foreach (var file in item.Files)
        {
            try
            {
                var readOnly = (File.GetAttributes(file.Path) & FileAttributes.ReadOnly) != 0;
                using var stream = new FileStream(file.Path, FileMode.Open, readOnly ? FileAccess.Read : FileAccess.ReadWrite, FileShare.None, 1);
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
            {
                // Removido pelo próprio programa.
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return true;
            }
        }

        return false;
    }

    private static bool RemoveDirectories(TempItem item)
    {
        foreach (var path in item.Links.Concat(item.Directories.OrderByDescending(d => d.Length)))
        {
            try
            {
                // Em um link, remove apenas o próprio link. Em uma pasta, falha se restar qualquer coisa dentro.
                if ((File.GetAttributes(path) & FileAttributes.Directory) != 0) Directory.Delete(path, recursive: false);
                else if (item.Links.Contains(path)) File.Delete(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Em uso ou sem permissão: permanece.
            }
        }

        return !Path.Exists(item.Path);
    }

    private bool IsOldEnough(DateTime created, DateTime modified, TimeSpan minimum) =>
        minimum == TimeSpan.Zero || _clock.GetUtcNow().UtcDateTime - (created > modified ? created : modified) >= minimum;

    private bool TryDelete(Candidate file, bool clearReadOnly = false)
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

            if (clearReadOnly && info.IsReadOnly) info.IsReadOnly = false;
            File.Delete(file.Path);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void RemoveEmptyDirectories(HashSet<string> visited)
    {
        foreach (var directory in visited.OrderByDescending(d => d.Length))
        {
            try
            {
                if (Directory.EnumerateFileSystemEntries(directory).Any()) continue;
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
