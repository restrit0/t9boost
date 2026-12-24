using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using T9Boost.Core.Common;
using T9Boost.Core.Files;

namespace T9Boost.Core.Recovery;

public sealed record OperationItem(FileExpectation File, string Category);

public sealed record OperationProgress(int Done, int Total, long Bytes, long TotalBytes, string Current);

public sealed record OperationFailure(string Path, MoveStatus Status, string Message);

public sealed record OperationReport(string SessionId, OperationKind Kind, bool Simulated, SessionStatus Status, int Completed, long Bytes,
    long FreedBytes, IReadOnlyList<OperationFailure> Failures, TimeSpan Duration)
{
    public bool HasFailures => Failures.Count > 0;
}

public enum ConflictPolicy
{
    /// <summary>Se já existir um arquivo no local original, não restaura e informa.</summary>
    Skip,

    /// <summary>Restaura ao lado com outro nome. Nunca há opção de sobrescrever.</summary>
    Rename,
}

/// <summary>Ficha gravada ao lado de cada arquivo em quarentena. Permite recuperar tudo mesmo que o banco local seja perdido.</summary>
public sealed record QuarantineTicket(string Id, string OriginalPath, long Size, DateTime ModifiedUtc, DateTime QuarantinedUtc, string Category);

[JsonSerializable(typeof(QuarantineTicket))]
[JsonSourceGenerationOptions(WriteIndented = true)]
internal sealed partial class TicketJson : JsonSerializerContext;

/// <summary>
/// Quarentena, transferência entre discos, restauração e exclusão definitiva.
/// Cada arquivo é revalidado contra a política de proteção imediatamente antes de ser movido.
/// </summary>
public sealed class FileOperationService(Journal journal, SafeFileMover mover, IFilePlatform platform)
{
    private const string ContentSuffix = ".t9q";
    private const string TicketSuffix = ".json";

    public Task<OperationReport> QuarantineAsync(IReadOnlyList<OperationItem> items, ProtectionPolicy policy, IReadOnlyList<string> authorizedRoots,
        string quarantineRoot, int retentionDays, long limitBytes, bool simulate, IProgress<OperationProgress>? progress, CancellationToken cancellation) =>
        Background(() =>
        {
            if (!simulate) PrepareQuarantine(quarantineRoot);
            var used = journal.QuarantineTotals().Bytes;
            var now = DateTime.UtcNow;
            return Run(OperationKind.Quarantine, "Envio para a quarentena", items, simulate, progress, cancellation, (item, session, copied) =>
            {
                if (Authorize(item.File, policy, authorizedRoots) is { } refused) return refused;
                if (limitBytes > 0 && used + item.File.Size > limitBytes) return new(MoveStatus.NotEnoughSpace, "O limite de armazenamento da quarentena foi atingido.");
                var id = Guid.NewGuid().ToString("N");
                var destination = item.File.IsDirectory ? "" : Path.Combine(quarantineRoot, now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), id + ContentSuffix);
                var entry = new JournalItem(id, session, OperationKind.Quarantine, item.File.Path, destination, item.File.Size, item.File.ModifiedUtc, null,
                    item.Category, ItemState.Pending, null, now, now.AddDays(Math.Max(1, retentionDays)));
                var result = item.File.IsDirectory
                    ? RemoveEmptyFolder(entry, simulate)
                    : MoveJournaled(entry, item.File, destination, simulate, copied, cancellation, writeTicket: true);
                if (result.Succeeded) used += item.File.Size;
                return result;
            }, policy);
        });

    /// <summary>Transfere arquivos pessoais para outro disco, preservando a estrutura de pastas a partir da raiz autorizada.</summary>
    public Task<OperationReport> TransferAsync(IReadOnlyList<OperationItem> items, ProtectionPolicy policy, IReadOnlyList<string> authorizedRoots,
        string destinationRoot, bool simulate, IProgress<OperationProgress>? progress, CancellationToken cancellation) =>
        Background(() => Run(OperationKind.Transfer, $"Transferência para {destinationRoot}", items, simulate, progress, cancellation, (item, session, copied) =>
        {
            if (item.File.IsDirectory) return new(MoveStatus.Failed, "Pastas vazias não são transferidas.");
            if (Authorize(item.File, policy, authorizedRoots) is { } refused) return refused;
            var root = authorizedRoots.Where(r => PathGuard.IsInside(item.File.Path, r)).MaxBy(r => r.Length)!;
            var folderName = Path.GetFileName(Path.TrimEndingDirectorySeparator(root));
            if (folderName.Length == 0) folderName = "Disco " + root[0];
            var destination = Path.Combine(destinationRoot, folderName, Path.GetRelativePath(root, item.File.Path));
            if (PathGuard.IsInside(destination, root)) return new(MoveStatus.Failed, "O destino está dentro da pasta de origem.");
            destination = AvailableName(destination, "");
            var entry = new JournalItem(Guid.NewGuid().ToString("N"), session, OperationKind.Transfer, item.File.Path, destination, item.File.Size, item.File.ModifiedUtc,
                null, item.Category, ItemState.Pending, null, DateTime.UtcNow, null);
            return MoveJournaled(entry, item.File, destination, simulate, copied, cancellation, writeTicket: false);
        }, policy));

    /// <summary>Devolve itens da quarentena ou de uma transferência ao local original.</summary>
    public Task<OperationReport> RestoreAsync(IReadOnlyList<JournalItem> items, ConflictPolicy conflicts, bool simulate, IProgress<OperationProgress>? progress, CancellationToken cancellation) =>
        Background(() =>
        {
            var byPath = items.Where(i => i.State == ItemState.Completed).DistinctBy(i => i.Id)
                .Select(i => (Item: i, Operation: new OperationItem(new(i.IsEmptyFolder ? i.Source : i.Destination, i.Size, i.ModifiedUtc, i.IsEmptyFolder), i.Category)))
                .ToDictionary(p => p.Operation, p => p.Item, ReferenceEqualityComparer.Instance as IEqualityComparer<OperationItem>);
            return Run(OperationKind.Restore, "Restauração de arquivos", [.. byPath.Keys], simulate, progress, cancellation, (operation, _, copied) =>
            {
                var item = byPath[operation];
                if (item.IsEmptyFolder)
                {
                    if (simulate) return new(MoveStatus.Simulated);
                    Directory.CreateDirectory(item.Source);
                    journal.SetState(item.Id, ItemState.Reverted);
                    return new(MoveStatus.Success);
                }

                var target = item.Source;
                if (File.Exists(target) || Directory.Exists(target))
                {
                    if (conflicts == ConflictPolicy.Skip) return new(MoveStatus.DestinationExists, "Já existe um arquivo com esse nome no local original.");
                    target = AvailableName(target, " (restaurado)");
                }

                if (item.Sha256 is not null && File.Exists(item.Destination))
                {
                    using var stream = File.OpenRead(item.Destination);
                    if (Convert.ToHexStringLower(SafeFileMover.Hash(stream, cancellation)) != item.Sha256)
                        return new(MoveStatus.IntegrityMismatch, "O conteúdo guardado foi alterado desde o envio. O arquivo permanece onde está para análise.");
                }

                if (simulate) return mover.Validate(operation.File, target);
                var result = mover.Move(operation.File, target, copied, cancellation);
                if (!result.Succeeded) return result;
                journal.SetState(item.Id, ItemState.Reverted, target == item.Source ? null : $"Restaurado como {Path.GetFileName(target)}");
                if (item.Kind == OperationKind.Quarantine) TryDelete(TicketPath(item.Destination));
                return result;
            }, null);
        });

    /// <summary>Exclusão definitiva de itens em quarentena. Irreversível: a interface exige confirmação específica.</summary>
    public Task<OperationReport> PurgeAsync(IReadOnlyList<JournalItem> items, bool simulate, IProgress<OperationProgress>? progress, CancellationToken cancellation) =>
        Background(() =>
        {
            var lookup = items.Where(i => i is { Kind: OperationKind.Quarantine, State: ItemState.Completed }).DistinctBy(i => i.Id)
                .Select(i => (Item: i, Operation: new OperationItem(new(i.Destination, i.Size, i.ModifiedUtc, i.IsEmptyFolder), i.Category)))
                .ToDictionary(p => p.Operation, p => p.Item, ReferenceEqualityComparer.Instance as IEqualityComparer<OperationItem>);
            return Run(OperationKind.Purge, "Exclusão definitiva da quarentena", [.. lookup.Keys], simulate, progress, cancellation, (operation, _, _) =>
            {
                var item = lookup[operation];
                if (simulate) return new(MoveStatus.Simulated);
                if (!item.IsEmptyFolder)
                {
                    // Só apaga arquivos com o formato criado pela própria quarentena, dentro de uma pasta marcada por ela.
                    if (!IsQuarantineFile(item)) return new(MoveStatus.Protected, "O caminho não corresponde a um item da quarentena.");
                    if (File.Exists(item.Destination))
                    {
                        File.SetAttributes(item.Destination, FileAttributes.Normal);
                        File.Delete(item.Destination);
                    }

                    TryDelete(TicketPath(item.Destination));
                }

                journal.SetState(item.Id, ItemState.Purged);
                return new(MoveStatus.Success, Copied: true);
            }, null);
        });

    /// <summary>
    /// Exclui arquivos pessoais diretamente, sem passar pela quarentena. Irreversível: a interface exige confirmação específica.
    /// Valem a mesma política de proteção, as mesmas pastas autorizadas e o mesmo diário das demais operações.
    /// </summary>
    public Task<OperationReport> DeleteAsync(IReadOnlyList<OperationItem> items, ProtectionPolicy policy, IReadOnlyList<string> authorizedRoots,
        bool simulate, IProgress<OperationProgress>? progress, CancellationToken cancellation) =>
        Background(() => Run(OperationKind.Purge, "Exclusão definitiva", items, simulate, progress, cancellation, (item, session, _) =>
        {
            if (Authorize(item.File, policy, authorizedRoots) is { } refused) return refused;
            var entry = new JournalItem(Guid.NewGuid().ToString("N"), session, OperationKind.Purge, item.File.Path, "", item.File.Size, item.File.ModifiedUtc, null,
                item.Category, ItemState.Pending, null, DateTime.UtcNow, null);
            if (item.File.IsDirectory) return RemoveEmptyFolder(entry, simulate);
            var validation = mover.Delete(item.File, simulate: true);
            if (validation.Status != MoveStatus.Simulated || simulate) return validation;
            journal.AddPending(entry);
            var result = mover.Delete(item.File, simulate: false);
            journal.SetState(entry.Id, result.Succeeded ? ItemState.Purged : ItemState.Failed, result.Succeeded ? null : MoveResult.Describe(result.Status));
            return result;
        }, policy));

    /// <summary>
    /// Remove dependências e builds que o próprio projeto recria. É a única operação que alcança o interior de um projeto e, por isso, não usa
    /// a política geral: aceita somente o que <see cref="DevelopmentResidues"/> reconhece, conferido outra vez no disco antes de cada remoção.
    /// </summary>
    public Task<OperationReport> DeleteResiduesAsync(IReadOnlyList<DevelopmentResidue> items, ProtectionPolicy policy, IReadOnlyList<string> authorizedRoots,
        bool simulate, IProgress<OperationProgress>? progress, CancellationToken cancellation) =>
        Background(() => Run(OperationKind.Purge, "Dependências e builds de projetos parados", [.. items.Select(i => new OperationItem(new(i.Path, i.Size, default, IsDirectory: true), i.Kind))],
            simulate, progress, cancellation, (item, session, _) =>
            {
                var path = item.File.Path;
                if (Authorize(item.File, policy, authorizedRoots) is { } refused) return refused;
                if (!Directory.Exists(path)) return new(MoveStatus.Missing);
                if (DevelopmentResidues.Describe(path, item.File.Size, policy, DateTime.UtcNow) is not { } residue) return new(MoveStatus.Protected, "Não é uma pasta que o projeto recria");
                if (residue.Refusal is not null) return new(MoveStatus.Protected, residue.Refusal);
                if (simulate) return new(MoveStatus.Simulated);

                var entry = new JournalItem(Guid.NewGuid().ToString("N"), session, OperationKind.Purge, path, "", item.File.Size, item.File.ModifiedUtc, null, item.Category, ItemState.Pending, null, DateTime.UtcNow, null);
                journal.AddPending(entry);
                var removing = path + FileOperationNames.Removing;
                try
                {
                    if (Directory.Exists(removing)) DeleteTree(removing);
                    // O Windows recusa renomear uma pasta com qualquer arquivo aberto: ou ela sai inteira, ou nada muda.
                    Directory.Move(path, removing);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    journal.SetState(entry.Id, ItemState.Failed, e.Message);
                    return new(MoveStatus.Failed, "Há arquivos em uso. Feche o editor e os programas que usam o projeto");
                }

                DeleteTree(removing);
                journal.SetState(entry.Id, ItemState.Purged);
                return new(MoveStatus.Success, Copied: true);
            }, null));

    public IReadOnlyList<JournalItem> ExpiredQuarantine(DateTime nowUtc) =>
        [.. journal.Items(OperationKind.Quarantine, ItemState.Completed).Where(i => i.ExpiresUtc <= nowUtc)];

    /// <summary>Resolve operações interrompidas por queda de energia ou encerramento inesperado. Retorna quantas foram tratadas.</summary>
    public int RecoverInterrupted()
    {
        var pending = journal.PendingItems();
        foreach (var item in pending)
        {
            try
            {
                RecoverItem(item);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Continua pendente (por exemplo, disco externo desconectado) e será reavaliado na próxima abertura.
                LocalLog.Error($"Recuperação adiada: {item.Source}", e);
            }
        }

        if (journal.Sessions(50).Any(s => s is { Status: SessionStatus.Running, Kind: OperationKind.Restore })) RecoverInterruptedRestore();
        journal.InterruptRunningSessions();
        if (pending.Count > 0) journal.NotifyChanged();
        return pending.Count;
    }

    /// <summary>Reconstrói o registro da quarentena a partir das fichas em disco, caso o banco local tenha sido perdido.</summary>
    public int ReindexQuarantine(string quarantineRoot, int retentionDays)
    {
        if (!File.Exists(Path.Combine(quarantineRoot, ProtectionPolicy.QuarantineMarker))) return 0;
        var found = new List<JournalItem>();
        foreach (var file in Directory.EnumerateFiles(quarantineRoot, "*" + TicketSuffix, SearchOption.AllDirectories))
        {
            try
            {
                var ticket = JsonSerializer.Deserialize(File.ReadAllText(file), TicketJson.Default.QuarantineTicket);
                var content = Path.ChangeExtension(file, ContentSuffix);
                if (ticket is null || !File.Exists(content) || journal.FindItem(ticket.Id) is not null || !PathGuard.TryNormalize(ticket.OriginalPath, out var original)) continue;
                found.Add(new(ticket.Id, "", OperationKind.Quarantine, original, content, ticket.Size, ticket.ModifiedUtc, null, ticket.Category, ItemState.Completed, null,
                    ticket.QuarantinedUtc, DateTime.UtcNow.AddDays(Math.Max(1, retentionDays))));
            }
            catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
            {
                LocalLog.Warn($"Ficha de quarentena ilegível: {file}");
            }
        }

        if (found.Count == 0) return 0;
        var session = journal.BeginSession(OperationKind.Quarantine, "Quarentena reconstruída a partir do disco", simulated: false);
        foreach (var item in found) journal.AddPending(item with { SessionId = session });
        journal.EndSession(session, SessionStatus.Completed, found.Count, 0, found.Sum(f => f.Size), 0, "");
        return found.Count;
    }

    public void PrepareQuarantine(string root)
    {
        if (!PathGuard.TryNormalize(root, out var normalized) || Path.GetPathRoot(normalized) == normalized)
            throw new ArgumentException("Escolha uma pasta dentro de uma unidade para a quarentena.", nameof(root));
        platform.CreatePrivateDirectory(normalized);
        if (PathGuard.ContainsReparsePoint(normalized, Path.GetPathRoot(normalized)!)) throw new ArgumentException("A quarentena não pode ficar dentro de um link.", nameof(root));
        var marker = Path.Combine(normalized, ProtectionPolicy.QuarantineMarker);
        if (!File.Exists(marker)) File.WriteAllText(marker, "Pasta gerenciada pelo T9Boost.");
        var readme = Path.Combine(normalized, "LEIA-ME.txt");
        if (!File.Exists(readme))
            File.WriteAllText(readme, """
                QUARENTENA DO T9BOOST

                Os arquivos .t9q são os seus arquivos originais, sem nenhuma alteração de conteúdo.
                Use o T9Boost (Quarentena > Restaurar) para devolvê-los ao local de origem.

                Sem o T9Boost: cada arquivo .t9q possui uma ficha .json com o mesmo nome, contendo o
                caminho original. Basta copiar o .t9q de volta e renomeá-lo com o nome original.
                """);
    }

    private static MoveResult? Authorize(FileExpectation file, ProtectionPolicy policy, IReadOnlyList<string> roots)
    {
        if (!PathGuard.TryNormalize(file.Path, out var path)) return new(MoveStatus.Failed, "Caminho inválido.");
        return roots.Any(r => PathGuard.IsStrictlyInside(path, r)) ? null : new(MoveStatus.Protected, "Fora das pastas autorizadas.");
    }

    private OperationReport Run(OperationKind kind, string title, IReadOnlyList<OperationItem> items, bool simulate, IProgress<OperationProgress>? progress,
        CancellationToken cancellation, Func<OperationItem, string, IProgress<long>, MoveResult> execute, ProtectionPolicy? policy)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var session = journal.BeginSession(kind, title, simulate);
        var failures = new List<OperationFailure>();
        var revalidation = policy?.BeginRevalidation();
        var totalBytes = items.Sum(i => i.File.Size);
        int completed = 0, done = 0;
        long bytes = 0, freed = 0, processed = 0;
        var cancelled = false;

        foreach (var item in items)
        {
            if (cancellation.IsCancellationRequested)
            {
                cancelled = true;
                break;
            }

            var current = processed;
            progress?.Report(new(done, items.Count, current, totalBytes, item.File.Path));
            var copied = new InlineProgress(n => progress?.Report(new(done, items.Count, current += n, totalBytes, item.File.Path)));
            MoveResult result;
            try
            {
                var verdict = revalidation?.Check(item.File.Path) ?? ProtectionVerdict.None;
                result = verdict.IsProtected
                    ? verdict.Reason == ProtectionReason.Unverifiable && !Path.Exists(item.File.Path) ? new(MoveStatus.Missing) : new(MoveStatus.Protected, verdict.Detail)
                    : execute(item, session, copied);
            }
            catch (Exception e)
            {
                LocalLog.Error($"Falha em {kind}: {item.File.Path}", e);
                result = SafeFileMover.FromException(e);
            }

            done++;
            processed += item.File.Size;
            if (result.Status is MoveStatus.Success or MoveStatus.Simulated)
            {
                completed++;
                bytes += item.File.Size;
                if (result.Copied) freed += item.File.Size;
            }
            else if (result.Status == MoveStatus.Cancelled)
            {
                cancelled = true;
                break;
            }
            else
            {
                failures.Add(new(item.File.Path, result.Status, result.Error is null || result.Status is not (MoveStatus.Protected or MoveStatus.Failed or MoveStatus.IntegrityMismatch)
                    ? MoveResult.Describe(result.Status)
                    : $"{MoveResult.Describe(result.Status)}: {result.Error}"));
            }
        }

        progress?.Report(new(done, items.Count, processed, totalBytes, ""));
        var status = cancelled ? SessionStatus.Cancelled
            : failures.Count == 0 ? SessionStatus.Completed
            : completed == 0 ? SessionStatus.Failed
            : SessionStatus.CompletedWithFailures;
        journal.EndSession(session, status, completed, failures.Count, bytes, freed, string.Join('\n', failures.Take(200).Select(f => $"{f.Path} — {f.Message}")));
        return new(session, kind, simulate, status, completed, bytes, freed, failures, watch.Elapsed);
    }

    private MoveResult MoveJournaled(JournalItem entry, FileExpectation file, string destination, bool simulate, IProgress<long> copied, CancellationToken cancellation, bool writeTicket)
    {
        var validation = mover.Validate(file, destination);
        if (validation.Status != MoveStatus.Simulated || simulate) return validation;

        journal.AddPending(entry);
        if (writeTicket)
        {
            platform.CreatePrivateDirectory(Path.GetDirectoryName(destination)!);
            File.WriteAllText(TicketPath(destination), JsonSerializer.Serialize(
                new QuarantineTicket(entry.Id, entry.Source, entry.Size, entry.ModifiedUtc, entry.CreatedUtc, entry.Category), TicketJson.Default.QuarantineTicket));
        }

        var result = mover.Move(file, destination, copied, cancellation);
        if (result.Succeeded)
        {
            journal.SetState(entry.Id, ItemState.Completed, sha256: result.Sha256);
            return result;
        }

        if (writeTicket) TryDelete(TicketPath(destination));
        journal.SetState(entry.Id, ItemState.Failed, MoveResult.Describe(result.Status));
        return result;
    }

    private MoveResult RemoveEmptyFolder(JournalItem entry, bool simulate)
    {
        if (!Directory.Exists(entry.Source)) return new(MoveStatus.Missing);
        if (PathGuard.ContainsReparsePoint(entry.Source, Path.GetPathRoot(entry.Source)!)) return new(MoveStatus.LinkRefused);
        if (Directory.EnumerateFileSystemEntries(entry.Source).Any()) return new(MoveStatus.NotEmpty);
        if (simulate) return new(MoveStatus.Simulated);
        journal.AddPending(entry);
        try
        {
            Directory.Delete(entry.Source, recursive: false); // Falha se algo aparecer na pasta neste instante.
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            journal.SetState(entry.Id, ItemState.Failed, e.Message);
            return SafeFileMover.FromException(e);
        }

        journal.SetState(entry.Id, entry.Kind == OperationKind.Purge ? ItemState.Purged : ItemState.Completed);
        return new(MoveStatus.Success);
    }

    private void RecoverItem(JournalItem item)
    {
        if (item.Kind == OperationKind.Purge)
        {
            if (!Directory.Exists(Path.GetPathRoot(item.Source))) throw new IOException($"Unidade de {item.Source} indisponível.");
            if (Directory.Exists(item.Source + FileOperationNames.Removing)) DeleteTree(item.Source + FileOperationNames.Removing);
            if (Path.Exists(item.Source)) journal.SetState(item.Id, ItemState.Failed, "Interrompido antes da exclusão; o item permaneceu no lugar");
            else journal.SetState(item.Id, ItemState.Purged);
            return;
        }

        if (item.IsEmptyFolder)
        {
            if (Directory.Exists(item.Source)) journal.SetState(item.Id, ItemState.Failed, "Interrompido antes de remover a pasta");
            else journal.SetState(item.Id, ItemState.Completed);
            return;
        }

        var root = Path.GetPathRoot(item.Destination);
        if (root is not null && !Directory.Exists(root)) throw new IOException($"Unidade {root} indisponível.");
        TryDelete(item.Destination + SafeFileMover.PartialSuffix);

        var sourceExists = File.Exists(item.Source);
        var destinationExists = File.Exists(item.Destination);
        if (destinationExists && !sourceExists)
        {
            journal.SetState(item.Id, ItemState.Completed); // O arquivo chegou ao destino; faltou apenas confirmar.
            return;
        }

        if (destinationExists)
        {
            // Interrompido entre a cópia verificada e a remoção do original. O original continua intacto: desfaz a cópia,
            // mas somente se os dois forem de fato idênticos.
            using (var a = File.OpenRead(item.Source))
            using (var b = File.OpenRead(item.Destination))
            {
                if (a.Length != b.Length || !SafeFileMover.Hash(a, default).AsSpan().SequenceEqual(SafeFileMover.Hash(b, default)))
                {
                    journal.SetState(item.Id, ItemState.Completed, "Original e cópia são diferentes; ambos foram mantidos");
                    return;
                }
            }

            File.SetAttributes(item.Destination, FileAttributes.Normal);
            File.Delete(item.Destination);
        }

        if (item.Kind == OperationKind.Quarantine) TryDelete(TicketPath(item.Destination));
        journal.SetState(item.Id, ItemState.Failed, sourceExists ? "Interrompido; o arquivo original permaneceu no lugar" : "Interrompido; arquivo não encontrado na origem nem no destino");
    }

    private void RecoverInterruptedRestore()
    {
        foreach (var item in journal.Items(OperationKind.Quarantine, ItemState.Completed).Concat(journal.Items(OperationKind.Transfer, ItemState.Completed)).Where(i => !i.IsEmptyFolder))
        {
            TryDelete(item.Source + SafeFileMover.PartialSuffix);
            var original = new FileInfo(item.Source);
            if (!File.Exists(item.Destination) && original.Exists && original.Length == item.Size && SafeFileMover.SameTime(original.LastWriteTimeUtc, item.ModifiedUtc))
                journal.SetState(item.Id, ItemState.Reverted);
        }
    }

    private static bool IsQuarantineFile(JournalItem item)
    {
        if (!PathGuard.TryNormalize(item.Destination, out var path) || !path.Equals(item.Destination, PathGuard.Comparison)) return false;
        if (Path.GetFileName(path) != item.Id + ContentSuffix) return false;
        var root = Path.GetDirectoryName(Path.GetDirectoryName(path));
        return root is not null && File.Exists(Path.Combine(root, ProtectionPolicy.QuarantineMarker)) && !PathGuard.ContainsReparsePoint(path, Path.GetPathRoot(path)!);
    }

    private static string TicketPath(string content) => Path.ChangeExtension(content, TicketSuffix);

    internal static string AvailableName(string path, string suffix)
    {
        if (suffix.Length == 0 && !Path.Exists(path)) return path;
        var directory = Path.GetDirectoryName(path)!;
        var name = Path.GetFileNameWithoutExtension(path);
        var extension = Path.GetExtension(path);
        for (var i = suffix.Length == 0 ? 2 : 1; ; i++)
        {
            var candidate = Path.Combine(directory, name + suffix + (i == 1 ? "" : $" ({i})") + extension);
            if (!Path.Exists(candidate)) return candidate;
        }
    }

    /// <summary>Apaga uma pasta sem seguir links: o atalho sai, o destino dele não é tocado.</summary>
    private static void DeleteTree(string root)
    {
        foreach (var item in new DirectoryInfo(root).EnumerateFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false }))
        {
            var link = (item.Attributes & FileAttributes.ReparsePoint) != 0;
            if (item is DirectoryInfo && !link)
            {
                DeleteTree(item.FullName);
                continue;
            }

            if ((item.Attributes & FileAttributes.ReadOnly) != 0 && !link) item.Attributes = FileAttributes.Normal;
            if (item is DirectoryInfo) Directory.Delete(item.FullName, recursive: false);
            else File.Delete(item.FullName);
        }

        Directory.Delete(root, recursive: false);
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            LocalLog.Warn($"Arquivo auxiliar não removido: {path}");
        }
    }

    // Movimentações são pedidas pelo usuário e ficam em prioridade normal de disco: em segundo plano, cópias grandes demorariam demais.
    private static Task<OperationReport> Background(Func<OperationReport> work) =>
        Task.Factory.StartNew(work, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private sealed class InlineProgress(Action<long> report) : IProgress<long>
    {
        public void Report(long value) => report(value);
    }
}
