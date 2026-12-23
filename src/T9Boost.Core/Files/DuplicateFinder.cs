using System.Collections.Concurrent;
using T9Boost.Core.Common;

namespace T9Boost.Core.Files;

public sealed record DuplicateFile(string Path, long Size, DateTime CreatedUtc, DateTime ModifiedUtc)
{
    public FileExpectation ToExpectation() => new(Path, Size, ModifiedUtc);
}

public sealed record DuplicateGroup(string Sha256, long Size, IReadOnlyList<DuplicateFile> Files)
{
    public long RecoverableBytes => Size * (Files.Count - 1);
}

public sealed record DuplicateScanResult(IReadOnlyList<DuplicateGroup> Groups, long FilesCompared, long HardLinksIgnored, long Unreadable, TimeSpan Duration)
{
    public long RecoverableBytes => Groups.Sum(g => g.RecoverableBytes);
}

/// <summary>
/// Encontra cópias idênticas: agrupa por tamanho, compara as extremidades e confirma com SHA-256 do conteúdo completo.
/// Hard links do mesmo arquivo não ocupam espaço adicional e por isso não são tratados como duplicatas.
/// </summary>
public sealed class DuplicateFinder(ProtectionPolicy policy, IFilePlatform platform)
{
    private const int EdgeBytes = 64 * 1024;

    public Task<DuplicateScanResult> FindAsync(IReadOnlyList<string> roots, long minimumSize, IProgress<ScanProgress>? progress, PauseGate gate, CancellationToken cancellation) =>
        Task.Factory.StartNew(() => Find(roots, minimumSize, progress, gate, cancellation), cancellation, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private DuplicateScanResult Find(IReadOnlyList<string> roots, long minimumSize, IProgress<ScanProgress>? progress, PauseGate gate, CancellationToken cancellation)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var bySize = new ConcurrentDictionary<long, ConcurrentBag<DuplicateFile>>();
        long files = 0, directories = 0, bytes = 0;

        ParallelWalk.Run(OldFileScanner.Deduplicate(roots), 2, platform, gate, cancellation, (directory, items, enqueue) =>
        {
            if (policy.CheckDirectoryLocation(directory).IsProtected || !DirectoryReader.TryRead(directory, items)) return;
            if (policy.CheckDirectoryContents(directory, items.Select(i => i.Name)).IsProtected) return;
            foreach (var item in items)
            {
                var path = Path.Combine(directory, item.Name);
                if (item.IsDirectory)
                {
                    if (!item.IsReparsePoint) enqueue(path);
                    continue;
                }

                if (item.Length < Math.Max(1, minimumSize) || policy.CheckFile(path, item.Attributes).IsProtected) continue;
                bySize.GetOrAdd(item.Length, _ => []).Add(new(path, item.Length, item.CreatedUtc, item.ModifiedUtc));
                Interlocked.Increment(ref files);
            }

            if (Interlocked.Increment(ref directories) % 64 == 0) progress?.Report(new(files, directories, bytes, directory));
        });

        using var background = platform.BeginBackgroundWork();
        var groups = new List<DuplicateGroup>();
        long hardLinks = 0, unreadable = 0;
        foreach (var (size, sameSize) in bySize.Where(g => g.Value.Count > 1).OrderByDescending(g => g.Key))
        {
            var distinct = new List<DuplicateFile>();
            var identities = new HashSet<(ulong, UInt128)>();
            foreach (var file in sameSize.OrderBy(f => f.Path, PathGuard.Comparer))
            {
                if (platform.GetIdentity(file.Path) is { LinkCount: > 1 } id && !identities.Add((id.Volume, id.FileId))) hardLinks++;
                else distinct.Add(file);
            }

            if (distinct.Count < 2) continue;
            foreach (var sameEdges in GroupByHash(distinct, size > 2 * EdgeBytes ? EdgeHash : FullHash))
            {
                var confirmed = size > 2 * EdgeBytes ? GroupByHash(sameEdges.Files, FullHash) : [sameEdges];
                groups.AddRange(confirmed.Select(g => new DuplicateGroup(g.Hash, size, [.. g.Files.OrderBy(f => f.CreatedUtc < f.ModifiedUtc ? f.CreatedUtc : f.ModifiedUtc)])));
            }
        }

        return new([.. groups.OrderByDescending(g => g.RecoverableBytes)], files, hardLinks, unreadable, watch.Elapsed);

        List<(string Hash, List<DuplicateFile> Files)> GroupByHash(List<DuplicateFile> source, Func<DuplicateFile, string> hash)
        {
            var map = new Dictionary<string, List<DuplicateFile>>();
            foreach (var file in source)
            {
                gate.Wait(cancellation);
                try
                {
                    var key = hash(file);
                    if (!map.TryGetValue(key, out var list)) map[key] = list = [];
                    list.Add(file);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    unreadable++;
                }
            }

            return [.. map.Where(m => m.Value.Count > 1).Select(m => (m.Key, m.Value))];
        }

        string FullHash(DuplicateFile file) => WithoutTouchingAccessTime(file.Path, stream =>
        {
            progress?.Report(new(files, directories, Interlocked.Add(ref bytes, file.Size), file.Path));
            return Convert.ToHexStringLower(SafeFileMover.Hash(stream, cancellation));
        });
    }

    private static string EdgeHash(DuplicateFile file) => WithoutTouchingAccessTime(file.Path, stream =>
    {
        var buffer = new byte[EdgeBytes * 2];
        stream.ReadExactly(buffer, 0, EdgeBytes);
        stream.Seek(-EdgeBytes, SeekOrigin.End);
        stream.ReadExactly(buffer, EdgeBytes, EdgeBytes);
        return Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(buffer));
    });

    /// <summary>Lê um arquivo e devolve a data de último acesso original, para que a análise não pareça utilização.</summary>
    public static T WithoutTouchingAccessTime<T>(string path, Func<Stream, T> read)
    {
        var accessed = File.GetLastAccessTimeUtc(path);
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);
            return read(stream);
        }
        finally
        {
            try
            {
                if (File.GetLastAccessTimeUtc(path) != accessed) File.SetLastAccessTimeUtc(path, accessed);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Sem permissão de escrita de atributos: a leitura continua válida.
            }
        }
    }
}
