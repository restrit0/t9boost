using System.Collections.Concurrent;
using T9Boost.Core.Common;

namespace T9Boost.Core.Files;

public sealed class FolderNode(string name, FolderNode? parent)
{
    private long _ownSize;
    private long _ownFiles;

    public string Name { get; } = name;
    public FolderNode? Parent { get; } = parent;
    public long Size { get; private set; }
    public long FileCount { get; private set; }
    public long OwnSize => _ownSize;
    public List<FolderNode> Children { get; private set; } = [];
    public string FullPath => Parent is null ? Name : Path.Combine(Parent.FullPath, Name);

    /// <summary>Procura uma pasta pelo caminho completo. Nulo quando ela não existe ou é pequena demais para constar no mapa.</summary>
    public FolderNode? Find(string path)
    {
        if (!PathGuard.IsInside(path, Name)) return null;
        var node = this;
        foreach (var segment in path[Name.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            node = node.Children.FirstOrDefault(c => c.Name.Equals(segment, PathGuard.Comparison));
            if (node is null) return null;
        }

        return node;
    }

    internal void AddOwn(long size, long files)
    {
        Interlocked.Add(ref _ownSize, size);
        Interlocked.Add(ref _ownFiles, files);
    }

    /// <summary>Soma os totais de baixo para cima e descarta pastas insignificantes para economizar memória.</summary>
    internal static void Aggregate(FolderNode root, long keepAbove)
    {
        var order = new List<FolderNode> { root };
        for (var i = 0; i < order.Count; i++) order.AddRange(order[i].Children);
        for (var i = order.Count - 1; i >= 0; i--)
        {
            var node = order[i];
            node.Size = node._ownSize + node.Children.Sum(c => c.Size);
            node.FileCount = node._ownFiles + node.Children.Sum(c => c.FileCount);
            node.Children = [.. node.Children.Where(c => c.Size >= keepAbove).OrderByDescending(c => c.Size)];
        }
    }
}

public sealed record LargeFile(string Path, long Size, DateTime ModifiedUtc);
public sealed record ExtensionUsage(string Extension, FileCategory Category, long Size, long Files);
public sealed record CategoryUsage(FileCategory Category, long Size, long Files);

public sealed record StorageScanResult(
    FolderNode Root,
    IReadOnlyList<LargeFile> LargestFiles,
    IReadOnlyList<FolderNode> LargestFolders,
    IReadOnlyList<ExtensionUsage> Extensions,
    IReadOnlyList<CategoryUsage> Categories,
    long UnreadableDirectories,
    long HardLinkedBytesIgnored,
    TimeSpan Duration);

/// <summary>
/// Mapa de armazenamento de uma unidade. Não segue links, conta hard links uma única vez
/// e não considera como ocupado o conteúdo que existe somente na nuvem.
/// </summary>
public sealed class StorageScanner(IFilePlatform platform, SystemLocations locations)
{
    private const int LargestCount = 200;
    private const long IdentityThreshold = 4 * 1024 * 1024;
    private const FileAttributes CloudOnly = (FileAttributes)0x00400000;

    public Task<StorageScanResult> ScanAsync(string root, IProgress<ScanProgress>? progress, PauseGate gate, CancellationToken cancellation) =>
        Task.Run(() => Scan(root, progress, gate, cancellation), cancellation);

    private StorageScanResult Scan(string rootPath, IProgress<ScanProgress>? progress, PauseGate gate, CancellationToken cancellation)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var root = new FolderNode(rootPath, null);
        var nodes = new ConcurrentDictionary<string, FolderNode>(PathGuard.Comparer) { [rootPath] = root };
        var extensions = new ConcurrentDictionary<string, (long Size, long Files)>(StringComparer.OrdinalIgnoreCase);
        var categories = new ConcurrentDictionary<FileCategory, (long Size, long Files)>();
        var largest = new PriorityQueue<LargeFile, long>();
        var identities = new ConcurrentDictionary<(ulong, UInt128), byte>();
        var systemFolders = locations.CriticalDirectories.Append(locations.WindowsDirectory).Append(locations.ProgramData).ToArray();
        // O WinSxS é composto por hard links para arquivos já contados em outras pastas do Windows.
        var componentStore = Path.Combine(locations.WindowsDirectory, "WinSxS");
        long files = 0, directories = 0, bytes = 0, unreadable = 0, hardLinked = 0;

        ParallelWalk.Run([rootPath], Math.Clamp(Environment.ProcessorCount / 2, 2, 6), platform, gate, cancellation, (directory, items, enqueue) =>
        {
            nodes.TryRemove(directory, out var node);
            if (!DirectoryReader.TryRead(directory, items))
            {
                Interlocked.Increment(ref unreadable);
                return;
            }

            var isSystem = systemFolders.Any(s => PathGuard.IsInside(directory, s));
            var inComponentStore = PathGuard.IsInside(directory, componentStore);
            long own = 0, ownFiles = 0;
            foreach (var item in items)
            {
                if (item.IsDirectory)
                {
                    if (item.IsReparsePoint) continue;
                    var child = new FolderNode(item.Name, node);
                    var childPath = Path.Combine(directory, item.Name);
                    node!.Children.Add(child); // Cada pasta é visitada por uma única thread.
                    nodes[childPath] = child;
                    enqueue(childPath);
                    continue;
                }

                var size = (item.Attributes & CloudOnly) != 0 ? 0 : item.Length;
                ownFiles++;
                if (size >= IdentityThreshold || (inComponentStore && size > 0))
                {
                    var path = Path.Combine(directory, item.Name);
                    if (platform.GetIdentity(path) is { LinkCount: > 1 } id && (inComponentStore || !identities.TryAdd((id.Volume, id.FileId), 0)))
                    {
                        Interlocked.Add(ref hardLinked, size);
                        continue;
                    }

                    if (size >= IdentityThreshold)
                        lock (largest)
                        {
                            if (largest.Count < LargestCount) largest.Enqueue(new(path, size, item.ModifiedUtc), size);
                            else if (largest.TryPeek(out _, out var smallest) && size > smallest) largest.EnqueueDequeue(new(path, size, item.ModifiedUtc), size);
                        }
                }

                own += size;
                var extension = Path.GetExtension(item.Name);
                if (extension.Length is 0 or > 12) extension = "(sem extensão)";
                extensions.AddOrUpdate(extension, _ => (size, 1), (_, v) => (v.Size + size, v.Files + 1));
                var category = isSystem ? FileCategory.System : FileKinds.FromExtension(item.Name);
                categories.AddOrUpdate(category, _ => (size, 1), (_, v) => (v.Size + size, v.Files + 1));
            }

            node!.AddOwn(own, ownFiles);
            Interlocked.Add(ref files, ownFiles);
            Interlocked.Add(ref bytes, own);
            if (Interlocked.Increment(ref directories) % 128 == 0) progress?.Report(new(files, directories, bytes, directory));
        });

        var folders = LargestFolders(root, keepAbove: Math.Max(1024 * 1024, bytes / 20_000));
        progress?.Report(new(files, directories, bytes, ""));
        return new(root,
            [.. largest.UnorderedItems.Select(i => i.Element).OrderByDescending(f => f.Size)],
            folders,
            [.. extensions.Select(e => new ExtensionUsage(e.Key.ToLowerInvariant(), FileKinds.FromExtension("x" + e.Key), e.Value.Size, e.Value.Files)).OrderByDescending(e => e.Size).Take(200)],
            [.. categories.Select(c => new CategoryUsage(c.Key, c.Value.Size, c.Value.Files)).OrderByDescending(c => c.Size)],
            unreadable, hardLinked, watch.Elapsed);
    }

    private static List<FolderNode> LargestFolders(FolderNode root, long keepAbove)
    {
        FolderNode.Aggregate(root, keepAbove);
        var all = new List<FolderNode>();
        var stack = new Stack<FolderNode>(root.Children);
        while (stack.TryPop(out var node))
        {
            all.Add(node);
            foreach (var child in node.Children) stack.Push(child);
        }

        return [.. all.OrderByDescending(n => n.Size).Take(LargestCount)];
    }
}
