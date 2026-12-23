using System.Collections.Concurrent;
using T9Boost.Core.Common;

namespace T9Boost.Core.Files;

public enum SafetyClass
{
    Safe,
    Review,
    Protected,
}

public enum EvidenceConfidence
{
    Low,
    Medium,
    High,
}

/// <summary>Retrato de um arquivo no momento da análise. Se algo mudar até a operação, o arquivo é ignorado.</summary>
public sealed record FileExpectation(string Path, long Size, DateTime ModifiedUtc, bool IsDirectory = false);

public sealed class OldFileCandidate
{
    public required string Path { get; init; }
    public required long Size { get; init; }
    public required DateTime CreatedUtc { get; init; }
    public required DateTime ModifiedUtc { get; init; }

    /// <summary>Nulo quando o Windows não mantém essa informação de forma confiável no volume.</summary>
    public DateTime? AccessedUtc { get; init; }

    /// <summary>A evidência de utilização mais recente encontrada entre todas as fontes.</summary>
    public required DateTime LastEvidenceUtc { get; init; }

    public required string EvidenceSource { get; init; }
    public required FileCategory Category { get; init; }
    public required EvidenceConfidence Confidence { get; init; }
    public required string Reason { get; init; }
    public SafetyClass Safety => SafetyClass.Review;
    public string Name => System.IO.Path.GetFileName(Path);
    public string Directory => System.IO.Path.GetDirectoryName(Path) ?? "";
    public string Extension => Category == FileCategory.EmptyFolder ? "" : System.IO.Path.GetExtension(Path).ToLowerInvariant();
    public FileExpectation ToExpectation() => new(Path, Size, ModifiedUtc, Category == FileCategory.EmptyFolder);
}

public sealed record OldFileScanOptions
{
    public required IReadOnlyList<string> Roots { get; init; }
    public required DateTime CutoffUtc { get; init; }

    /// <summary>Se a data de último acesso é mantida pelo Windows neste computador.</summary>
    public bool LastAccessReliable { get; init; }

    /// <summary>Arquivos abertos recentemente segundo a lista "Recentes" do próprio Windows (caminho → data).</summary>
    public IReadOnlyDictionary<string, DateTime> RecentUsage { get; init; } = new Dictionary<string, DateTime>();

    public long MinimumSize { get; init; }
    public int Parallelism { get; init; } = Math.Clamp(Environment.ProcessorCount / 2, 1, 4);
}

public sealed record ScanProgress(long Files, long Directories, long Bytes, string CurrentDirectory);

public sealed record OldFileScanResult(
    IReadOnlyList<OldFileCandidate> Candidates,
    long FilesAnalyzed,
    long DirectoriesAnalyzed,
    IReadOnlyDictionary<ProtectionReason, long> ProtectedItems,
    long UnreadableDirectories,
    TimeSpan Duration);

/// <summary>Encontra arquivos pessoais sem evidência de utilização desde a data de corte. Nunca altera nada.</summary>
public sealed class OldFileScanner(ProtectionPolicy policy, IFilePlatform platform)
{
    public static DateTime DefaultCutoff(DateTime nowUtc) => nowUtc.AddMonths(-5);

    public Task<OldFileScanResult> ScanAsync(OldFileScanOptions options, IProgress<ScanProgress>? progress, PauseGate gate, CancellationToken cancellation) =>
        Task.Run(() => Scan(options, progress, gate, cancellation), cancellation);

    private OldFileScanResult Scan(OldFileScanOptions options, IProgress<ScanProgress>? progress, PauseGate gate, CancellationToken cancellation)
    {
        var started = System.Diagnostics.Stopwatch.StartNew();
        var candidates = new ConcurrentBag<OldFileCandidate>();
        var protectedItems = new ConcurrentDictionary<ProtectionReason, long>();
        long files = 0, directories = 0, bytes = 0, unreadable = 0;

        void CountProtected(ProtectionReason reason) => protectedItems.AddOrUpdate(reason, 1, (_, v) => v + 1);

        ParallelWalk.Run(Deduplicate(options.Roots), options.Parallelism, platform, gate, cancellation, (directory, items, enqueue) =>
        {
            var location = policy.CheckDirectoryLocation(directory);
            if (location.IsProtected)
            {
                CountProtected(location.Reason);
                return;
            }

            if (!DirectoryReader.TryRead(directory, items))
            {
                Interlocked.Increment(ref unreadable);
                return;
            }

            var contents = policy.CheckDirectoryContents(directory, items.Select(i => i.Name));
            if (contents.IsProtected)
            {
                CountProtected(contents.Reason);
                return;
            }

            var directoryCount = Interlocked.Increment(ref directories);
            foreach (var item in items)
            {
                var path = Path.Combine(directory, item.Name);
                if (item.IsDirectory)
                {
                    if (item.IsReparsePoint) CountProtected(ProtectionReason.Link);
                    else enqueue(path);
                    continue;
                }

                Interlocked.Increment(ref files);
                Interlocked.Add(ref bytes, item.Length);
                var verdict = policy.CheckFile(path, item.Attributes);
                if (verdict.IsProtected)
                {
                    CountProtected(verdict.Reason);
                    continue;
                }

                if (item.Length >= options.MinimumSize && Evaluate(path, item, options) is { } candidate) candidates.Add(candidate);
            }

            if (items.Count == 0 && !policy.IsPersonalRoot(directory) && EvaluateEmptyFolder(directory, options) is { } empty) candidates.Add(empty);

            if (directoryCount % 64 == 0)
                progress?.Report(new(Interlocked.Read(ref files), directoryCount, Interlocked.Read(ref bytes), directory));
        });

        progress?.Report(new(files, directories, bytes, ""));
        return new([.. candidates.OrderByDescending(c => c.Size)], files, directories, new Dictionary<ProtectionReason, long>(protectedItems), unreadable, started.Elapsed);
    }

    internal static OldFileCandidate? Evaluate(string path, DirectoryItem item, OldFileScanOptions options)
    {
        var (latest, source) = (item.ModifiedUtc, "última modificação");
        if (item.CreatedUtc > latest) (latest, source) = (item.CreatedUtc, "criação ou cópia para esta pasta");
        if (options.LastAccessReliable && item.AccessedUtc > latest) (latest, source) = (item.AccessedUtc, "último acesso registrado pelo Windows");
        if (options.RecentUsage.TryGetValue(path, out var recent) && recent > latest) (latest, source) = (recent, "lista de arquivos recentes do Windows");
        if (latest >= options.CutoffUtc) return null;

        var category = FileKinds.Classify(path);
        var confidence = options.LastAccessReliable ? EvidenceConfidence.High
            : category is FileCategory.IncompleteDownload || (category == FileCategory.Installer && FileKinds.LooksLikeInstaller(path)) ? EvidenceConfidence.Medium
            : EvidenceConfidence.Low;
        var what = category switch
        {
            FileCategory.Installer when FileKinds.LooksLikeInstaller(path) => "Instalador que normalmente não é mais necessário após a instalação.",
            FileCategory.Installer => "Executável avulso. Confirme se não é um programa portátil que você usa.",
            FileCategory.Archive => "Arquivo compactado sem utilização recente.",
            FileCategory.DiskImage => "Imagem de disco, normalmente usada uma única vez.",
            FileCategory.IncompleteDownload => "Download que nunca foi concluído.",
            FileCategory.Recording => "Gravação antiga.",
            FileCategory.Export => "Exportação antiga de um projeto.",
            FileCategory.Temporary => "Arquivo temporário ou de registro esquecido.",
            _ => "Sem evidência de utilização no período.",
        };
        var caveat = options.LastAccessReliable ? "" : " O Windows não registra o último acesso neste computador: abrir o arquivo sem alterá-lo pode não ter deixado evidência.";
        return new OldFileCandidate
        {
            Path = path,
            Size = item.Length,
            CreatedUtc = item.CreatedUtc,
            ModifiedUtc = item.ModifiedUtc,
            AccessedUtc = options.LastAccessReliable ? item.AccessedUtc : null,
            LastEvidenceUtc = latest,
            EvidenceSource = source,
            Category = category,
            Confidence = confidence,
            Reason = what + caveat,
        };
    }

    private static OldFileCandidate? EvaluateEmptyFolder(string directory, OldFileScanOptions options)
    {
        var info = new DirectoryInfo(directory);
        var (created, modified) = (info.CreationTimeUtc, info.LastWriteTimeUtc);
        var latest = created > modified ? created : modified;
        if (latest >= options.CutoffUtc) return null;
        return new OldFileCandidate
        {
            Path = directory,
            Size = 0,
            CreatedUtc = created,
            ModifiedUtc = modified,
            LastEvidenceUtc = latest,
            EvidenceSource = "última alteração da pasta",
            Category = FileCategory.EmptyFolder,
            Confidence = EvidenceConfidence.High,
            Reason = "Pasta vazia, sem alterações no período.",
        };
    }

    /// <summary>Remove raízes repetidas ou contidas em outras, para que nenhum arquivo seja contado duas vezes.</summary>
    public static List<string> Deduplicate(IEnumerable<string> roots)
    {
        var result = new List<string>();
        foreach (var root in roots.Select(r => PathGuard.TryNormalize(r, out var n) ? n : null).OfType<string>().Distinct(PathGuard.Comparer).OrderBy(r => r.Length))
            if (!result.Any(r => PathGuard.IsInside(root, r))) result.Add(root);
        return result;
    }
}
