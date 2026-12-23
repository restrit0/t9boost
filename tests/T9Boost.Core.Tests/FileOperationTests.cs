using System.Text.Json;
using T9Boost.Core.Files;
using T9Boost.Core.Recovery;

namespace T9Boost.Core.Tests;

public class FileOperationTests
{
    public static TheoryData<bool> Volumes => [false, true];

    [Theory, MemberData(nameof(Volumes))]
    public async Task QuarantineAndRestorePreserveContentDatesAndAttributes(bool separate)
    {
        using var box = new Sandbox();
        var service = box.Operations(new TestPlatform { SeparateVolumes = separate });
        var file = Sandbox.Write(Path.Combine(box.Downloads, "pasta", "vídeo ç ✓.mp4"), new string('x', 3_000_000));
        File.SetAttributes(file, FileAttributes.ReadOnly);
        var modified = File.GetLastWriteTimeUtc(file);

        var report = await box.QuarantineAsync(service, file);
        Assert.Equal(SessionStatus.Completed, report.Status);
        Assert.False(File.Exists(file));
        Assert.Equal(separate ? 3_000_000 : 0, report.FreedBytes); // No mesmo disco nada é liberado, e o relatório diz isso.
        var item = Assert.Single(box.Journal.Items(OperationKind.Quarantine, ItemState.Completed));
        Assert.True(File.Exists(item.Destination));
        Assert.Equal(separate, item.Sha256 is not null);

        Directory.Delete(Path.GetDirectoryName(file)!); // A pasta original pode não existir mais.
        var restored = await service.RestoreAsync([item], ConflictPolicy.Skip, false, null, default);
        Assert.Equal(1, restored.Completed);
        Assert.Equal(3_000_000, new FileInfo(file).Length);
        Assert.True(SafeFileMover.SameTime(modified, File.GetLastWriteTimeUtc(file)));
        Assert.True((File.GetAttributes(file) & FileAttributes.ReadOnly) != 0);
        Assert.Equal(ItemState.Reverted, box.Journal.FindItem(item.Id)!.State);
        Assert.DoesNotContain(Directory.EnumerateFiles(box.Quarantine, "*", SearchOption.AllDirectories), f => f.EndsWith(".t9q") || f.EndsWith(".json"));
    }

    [Fact]
    public async Task SimulationChangesNothing()
    {
        using var box = new Sandbox();
        var file = Sandbox.Write(Path.Combine(box.Downloads, "a.zip"));
        var report = await box.Operations().QuarantineAsync([Sandbox.Item(file)], box.Policy, [box.Downloads], box.Quarantine, 30, long.MaxValue, true, null, default);
        Assert.True(report.Simulated);
        Assert.Equal(1, report.Completed);
        Assert.True(File.Exists(file));
        Assert.False(Directory.Exists(box.Quarantine));
        Assert.Empty(box.Journal.Items(OperationKind.Quarantine, ItemState.Completed));
    }

    [Fact]
    public async Task RefusesProtectedChangedMissingAndUnauthorizedFiles()
    {
        using var box = new Sandbox();
        var protectedFile = Sandbox.Write(Path.Combine(box.Downloads, "site", "a.png"));
        Directory.CreateDirectory(Path.Combine(box.Downloads, "site", ".git")); // Virou repositório depois da análise.
        var changed = Sandbox.Write(Path.Combine(box.Downloads, "b.zip"));
        var changedItem = Sandbox.Item(changed);
        File.AppendAllText(changed, "mais");
        var missing = Sandbox.Write(Path.Combine(box.Downloads, "c.zip"));
        var missingItem = Sandbox.Item(missing);
        File.Delete(missing);
        var outside = Sandbox.Write(Path.Combine(box.Root, "outro", "d.zip"));

        var report = await box.Operations().QuarantineAsync([Sandbox.Item(protectedFile), changedItem, missingItem, Sandbox.Item(outside)],
            box.Policy, [box.Downloads], box.Quarantine, 30, long.MaxValue, false, null, default);
        Assert.Equal(SessionStatus.Failed, report.Status);
        Assert.Equal(0, report.Completed);
        Assert.Equal([MoveStatus.Protected, MoveStatus.Changed, MoveStatus.Missing, MoveStatus.Protected], report.Failures.Select(f => f.Status));
        Assert.True(File.Exists(protectedFile) && File.Exists(changed) && File.Exists(outside));
    }

    [Theory, MemberData(nameof(Volumes))]
    public async Task LockedFileStaysInPlace(bool separate)
    {
        using var box = new Sandbox();
        var file = Sandbox.Write(Path.Combine(box.Downloads, "aberto.zip"));
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var report = await box.QuarantineAsync(box.Operations(new TestPlatform { SeparateVolumes = separate }), file);
            Assert.Equal(MoveStatus.Locked, Assert.Single(report.Failures).Status);
        }

        Assert.True(File.Exists(file));
        Assert.Empty(box.Journal.PendingItems());
    }

    [Fact]
    public async Task RefusesWhenDestinationIsFullOrQuarantineLimitIsReached()
    {
        using var box = new Sandbox();
        var file = Sandbox.Write(Path.Combine(box.Downloads, "grande.iso"), new string('x', 10_000));
        var full = await box.QuarantineAsync(box.Operations(new TestPlatform { SeparateVolumes = true, AvailableSpace = 9_000 }), file);
        Assert.Equal(MoveStatus.NotEnoughSpace, Assert.Single(full.Failures).Status);
        var limited = await box.Operations().QuarantineAsync([Sandbox.Item(file)], box.Policy, [box.Downloads], box.Quarantine, 30, 5_000, false, null, default);
        Assert.Equal(MoveStatus.NotEnoughSpace, Assert.Single(limited.Failures).Status);
        Assert.True(File.Exists(file));
    }

    [Fact]
    public async Task CorruptedCopyIsDiscardedAndOriginalKept()
    {
        using var box = new Sandbox();
        var file = Sandbox.Write(Path.Combine(box.Downloads, "foto.jpg"), "conteúdo original");
        // Corrompe a cópia entre a gravação e a verificação.
        var platform = new TestPlatform { SeparateVolumes = true, OnStreamsCopied = copy => { var b = File.ReadAllBytes(copy); b[0] ^= 1; File.WriteAllBytes(copy, b); } };
        var report = await box.QuarantineAsync(box.Operations(platform), file);
        Assert.Equal(MoveStatus.IntegrityMismatch, Assert.Single(report.Failures).Status);
        Assert.Equal("conteúdo original", File.ReadAllText(file));
        Assert.Empty(Directory.EnumerateFiles(box.Quarantine, "*" + SafeFileMover.PartialSuffix, SearchOption.AllDirectories));
    }

    [Fact]
    public async Task RestoreNeverOverwrites()
    {
        using var box = new Sandbox();
        var service = box.Operations();
        var file = Sandbox.Write(Path.Combine(box.Downloads, "a.txt"), "antigo");
        await box.QuarantineAsync(service, file);
        Sandbox.Write(file, "novo");
        var item = box.Journal.Items(OperationKind.Quarantine, ItemState.Completed)[0];

        var skipped = await service.RestoreAsync([item], ConflictPolicy.Skip, false, null, default);
        Assert.Equal(MoveStatus.DestinationExists, Assert.Single(skipped.Failures).Status);
        Assert.Equal("novo", File.ReadAllText(file));

        var renamed = await service.RestoreAsync([item], ConflictPolicy.Rename, false, null, default);
        Assert.Equal(1, renamed.Completed);
        Assert.Equal("novo", File.ReadAllText(file));
        Assert.Equal("antigo", File.ReadAllText(Path.Combine(box.Downloads, "a (restaurado).txt")));
    }

    [Fact]
    public async Task TamperedQuarantineContentIsNotRestored()
    {
        using var box = new Sandbox();
        var service = box.Operations(new TestPlatform { SeparateVolumes = true });
        var file = Sandbox.Write(Path.Combine(box.Downloads, "a.exe"), "original");
        await box.QuarantineAsync(service, file);
        var item = box.Journal.Items(OperationKind.Quarantine, ItemState.Completed)[0];
        Sandbox.Write(item.Destination, "0riginal", item.ModifiedUtc);
        var report = await service.RestoreAsync([item], ConflictPolicy.Skip, false, null, default);
        Assert.Equal(MoveStatus.IntegrityMismatch, Assert.Single(report.Failures).Status);
        Assert.False(File.Exists(file));
        Assert.True(File.Exists(item.Destination));
    }

    [Fact]
    public async Task EmptyFolderIsRemovedOnlyIfStillEmptyAndCanBeRecreated()
    {
        using var box = new Sandbox();
        var service = box.Operations();
        var empty = Directory.CreateDirectory(Path.Combine(box.Downloads, "vazia")).FullName;
        var filled = Directory.CreateDirectory(Path.Combine(box.Downloads, "cheia")).FullName;
        Sandbox.Write(Path.Combine(filled, "a.txt"));
        var report = await box.QuarantineAsync(service, empty, filled);
        Assert.Equal(1, report.Completed);
        Assert.Equal(MoveStatus.NotEmpty, Assert.Single(report.Failures).Status);
        Assert.False(Directory.Exists(empty));
        await service.RestoreAsync(box.Journal.Items(OperationKind.Quarantine, ItemState.Completed), ConflictPolicy.Skip, false, null, default);
        Assert.True(Directory.Exists(empty));
    }

    [Fact]
    public async Task TransferKeepsStructureNeverOverwritesAndCanBeReverted()
    {
        using var box = new Sandbox();
        var service = box.Operations(new TestPlatform { SeparateVolumes = true });
        var file = Sandbox.Write(Path.Combine(box.Downloads, "filmes", "a.mkv"), "novo");
        var target = box.Dir("Disco D", "Arquivo");
        Sandbox.Write(Path.Combine(target, "Downloads", "filmes", "a.mkv"), "já existia");
        var report = await service.TransferAsync([Sandbox.Item(file)], box.Policy, [box.Downloads], target, false, null, default);
        Assert.Equal(1, report.Completed);
        Assert.Equal("já existia", File.ReadAllText(Path.Combine(target, "Downloads", "filmes", "a.mkv")));
        Assert.Equal("novo", File.ReadAllText(Path.Combine(target, "Downloads", "filmes", "a (2).mkv")));
        await service.RestoreAsync(box.Journal.SessionItems(report.SessionId), ConflictPolicy.Skip, false, null, default);
        Assert.Equal("novo", File.ReadAllText(file));
    }

    [Fact]
    public async Task RefusesSourceBehindLink()
    {
        using var box = new Sandbox();
        var real = box.Dir("fora");
        Sandbox.Write(Path.Combine(real, "segredo.zip"));
        Directory.CreateSymbolicLink(Path.Combine(box.Downloads, "atalho"), real);
        var report = await box.QuarantineAsync(box.Operations(), Path.Combine(box.Downloads, "atalho", "segredo.zip"));
        Assert.Equal(0, report.Completed);
        Assert.True(File.Exists(Path.Combine(real, "segredo.zip")));
    }

    [Fact]
    public async Task PurgeRemovesOnlyQuarantineFiles()
    {
        using var box = new Sandbox();
        var service = box.Operations();
        var file = Sandbox.Write(Path.Combine(box.Downloads, "a.zip"));
        await box.QuarantineAsync(service, file);
        var item = box.Journal.Items(OperationKind.Quarantine, ItemState.Completed)[0];
        var victim = Sandbox.Write(Path.Combine(box.Desktop, "importante.docx"));

        var forged = await service.PurgeAsync([item with { Destination = victim }], false, null, default);
        Assert.Equal(MoveStatus.Protected, Assert.Single(forged.Failures).Status);
        Assert.True(File.Exists(victim));

        Assert.Equal(1, (await service.PurgeAsync([item], false, null, default)).Completed);
        Assert.False(File.Exists(item.Destination));
        Assert.Equal(ItemState.Purged, box.Journal.FindItem(item.Id)!.State);
    }

    [Fact]
    public async Task DeleteRemovesOnlyChosenFilesAndIsRecordedAsIrreversible()
    {
        using var box = new Sandbox();
        var service = box.Operations();
        var chosen = Sandbox.Write(Path.Combine(box.Downloads, "a.zip"));
        var neighbor = Sandbox.Write(Path.Combine(box.Downloads, "b.zip"));
        var readOnly = Sandbox.Write(Path.Combine(box.Downloads, "c.zip"));
        File.SetAttributes(readOnly, FileAttributes.ReadOnly);
        OperationItem[] items = [Sandbox.Item(chosen), Sandbox.Item(readOnly)];

        var simulated = await service.DeleteAsync(items, box.Policy, [box.Downloads], true, null, default);
        Assert.Equal(2, simulated.Completed);
        Assert.True(File.Exists(chosen) && File.Exists(readOnly));

        var report = await service.DeleteAsync(items, box.Policy, [box.Downloads], false, null, default);
        Assert.Equal(SessionStatus.Completed, report.Status);
        Assert.False(File.Exists(chosen) || File.Exists(readOnly));
        Assert.True(File.Exists(neighbor));
        Assert.Equal(items.Sum(i => i.File.Size), report.FreedBytes);
        var recorded = box.Journal.SessionItems(report.SessionId);
        Assert.All(recorded, i => Assert.Equal(ItemState.Purged, i.State));
        Assert.Equal(0, (await service.RestoreAsync(recorded, ConflictPolicy.Rename, false, null, default)).Completed);
    }

    [Fact]
    public async Task DeleteRefusesProtectedChangedLockedAndUnauthorizedFiles()
    {
        using var box = new Sandbox();
        var project = Sandbox.Write(Path.Combine(box.Downloads, "site", "a.png"));
        Directory.CreateDirectory(Path.Combine(box.Downloads, "site", ".git"));
        var changed = Sandbox.Write(Path.Combine(box.Downloads, "b.zip"));
        var changedItem = Sandbox.Item(changed);
        File.AppendAllText(changed, "mais");
        var outside = Sandbox.Write(Path.Combine(box.Root, "outro", "d.zip"));
        var locked = Sandbox.Write(Path.Combine(box.Downloads, "aberto.zip"));
        using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var report = await box.Operations().DeleteAsync([Sandbox.Item(project), changedItem, Sandbox.Item(outside), Sandbox.Item(locked)], box.Policy, [box.Downloads], false, null, default);
            Assert.Equal([MoveStatus.Protected, MoveStatus.Changed, MoveStatus.Protected, MoveStatus.Locked], report.Failures.Select(f => f.Status));
            Assert.Equal(0, report.Completed);
        }

        Assert.True(File.Exists(project) && File.Exists(changed) && File.Exists(outside) && File.Exists(locked));
        Assert.Empty(box.Journal.PendingItems());
    }

    [Fact]
    public void InterruptedDeleteIsResolvedByWhatIsOnDisk()
    {
        using var box = new Sandbox();
        var kept = Sandbox.Write(Path.Combine(box.Downloads, "ficou.zip"));
        var gone = Path.Combine(box.Downloads, "saiu.zip");
        var session = box.Journal.BeginSession(OperationKind.Purge, "Exclusão definitiva", false);
        foreach (var path in new[] { kept, gone })
            box.Journal.AddPending(new(Path.GetFileName(path), session, OperationKind.Purge, path, "", 1, DateTime.UtcNow, null, "Outros", ItemState.Pending, null, DateTime.UtcNow, null));

        Assert.Equal(2, box.Operations().RecoverInterrupted());
        Assert.True(File.Exists(kept));
        Assert.Equal(ItemState.Failed, box.Journal.FindItem("ficou.zip")!.State);
        Assert.Equal(ItemState.Purged, box.Journal.FindItem("saiu.zip")!.State);
    }

    [Fact]
    public async Task ExpirationOnlyListsNeverDeletes()
    {
        using var box = new Sandbox();
        var service = box.Operations();
        await box.QuarantineAsync(service, Sandbox.Write(Path.Combine(box.Downloads, "a.zip")));
        Assert.Empty(service.ExpiredQuarantine(DateTime.UtcNow.AddDays(29)));
        var expired = Assert.Single(service.ExpiredQuarantine(DateTime.UtcNow.AddDays(31)));
        Assert.True(File.Exists(expired.Destination));
    }

    [Theory]
    [InlineData(true, false)] // Interrompido durante a cópia
    [InlineData(true, true)] // Interrompido entre a cópia verificada e a remoção do original
    [InlineData(false, true)] // Interrompido entre a movimentação e a confirmação
    public void RecoversFromUnexpectedShutdown(bool sourceExists, bool destinationExists)
    {
        using var box = new Sandbox();
        var service = box.Operations();
        service.PrepareQuarantine(box.Quarantine);
        var session = box.Journal.BeginSession(OperationKind.Quarantine, "teste", false);
        var source = Path.Combine(box.Downloads, "a.zip");
        var id = Guid.NewGuid().ToString("N");
        var destination = Path.Combine(box.Quarantine, "2026-01-01", id + ".t9q");
        if (sourceExists) Sandbox.Write(source, "dados");
        if (destinationExists) Sandbox.Write(destination, "dados");
        Sandbox.Write(destination + SafeFileMover.PartialSuffix, "da");
        box.Journal.AddPending(new(id, session, OperationKind.Quarantine, source, destination, 5, Sandbox.Old, null, "", ItemState.Pending, null, DateTime.UtcNow, null));

        Assert.Equal(1, service.RecoverInterrupted());
        Assert.False(File.Exists(destination + SafeFileMover.PartialSuffix));
        Assert.Equal(sourceExists, File.Exists(source));
        Assert.Equal(!sourceExists, File.Exists(destination)); // Em nenhum caso os dados somem, e nunca sobram duas cópias.
        Assert.Equal(sourceExists ? ItemState.Failed : ItemState.Completed, box.Journal.FindItem(id)!.State);
        Assert.Equal(SessionStatus.Interrupted, box.Journal.FindSession(session)!.Status);
        Assert.Equal(0, service.RecoverInterrupted());
    }

    [Fact]
    public void RecoveringTransferNeverTouchesNeighborFiles()
    {
        using var box = new Sandbox();
        var service = box.Operations();
        var destination = Path.Combine(box.Root, "Disco D", "a.zip");
        var neighbor = Sandbox.Write(Path.Combine(box.Root, "Disco D", "a.json"), "do usuário");
        var source = Sandbox.Write(Path.Combine(box.Downloads, "a.zip"));
        var session = box.Journal.BeginSession(OperationKind.Transfer, "teste", false);
        box.Journal.AddPending(new("x", session, OperationKind.Transfer, source, destination, 5, Sandbox.Old, null, "", ItemState.Pending, null, DateTime.UtcNow, null));
        service.RecoverInterrupted();
        Assert.True(File.Exists(neighbor));
    }

    [Fact]
    public async Task QuarantineCanBeRebuiltWithoutTheDatabase()
    {
        using var box = new Sandbox();
        var file = Sandbox.Write(Path.Combine(box.Downloads, "a.zip"), "importante");
        await box.QuarantineAsync(box.Operations(), file);

        var journal = new Journal(new Persistence.Database(Path.Combine(box.Dir("dados2"), "novo.db")));
        var platform = new TestPlatform();
        var service = new FileOperationService(journal, new SafeFileMover(platform), platform);
        Assert.Equal(1, service.ReindexQuarantine(box.Quarantine, 30));
        Assert.Equal(0, service.ReindexQuarantine(box.Quarantine, 30));
        await service.RestoreAsync(journal.Items(OperationKind.Quarantine, ItemState.Completed), ConflictPolicy.Skip, false, null, default);
        Assert.Equal("importante", File.ReadAllText(file));
    }

    [Fact]
    public async Task CancellationKeepsRemainingFiles()
    {
        using var box = new Sandbox();
        using var source = new CancellationTokenSource();
        var files = Enumerable.Range(0, 5).Select(i => Sandbox.Write(Path.Combine(box.Downloads, $"{i}.zip"))).ToArray();
        var progress = new Synchronous(p => { if (p.Done == 2) source.Cancel(); });
        var report = await box.Operations().QuarantineAsync([.. files.Select(Sandbox.Item)], box.Policy, [box.Downloads], box.Quarantine, 30, long.MaxValue, false, progress, source.Token);
        Assert.Equal(SessionStatus.Cancelled, report.Status);
        Assert.Equal(5, files.Count(File.Exists) + box.Journal.QuarantineTotals().Count);
        Assert.InRange(files.Count(File.Exists), 2, 3);
    }

    [Fact]
    public void QuarantineAtDriveRootIsRefused()
    {
        using var box = new Sandbox();
        Assert.Throws<ArgumentException>(() => box.Operations().PrepareQuarantine(Path.GetPathRoot(box.Root)!));
    }

    [Fact]
    public async Task RealSecondVolumeWhenAvailable()
    {
        // Em Linux usa a memória compartilhada como segundo volume real; no Windows o equivalente está em T9Boost.Windows.Tests.
        if (OperatingSystem.IsWindows() || !Directory.Exists("/dev/shm")) return;
        using var box = new Sandbox();
        using var other = new Sandbox("/dev/shm");
        var platform = new PortableFilePlatform();
        Assert.False(platform.AreOnSameVolume(box.Root, other.Root));
        var file = Sandbox.Write(Path.Combine(box.Downloads, "a.zip"), new string('k', 2_500_000));
        var service = box.Operations(platform);
        var report = await service.QuarantineAsync([Sandbox.Item(file)], box.Policy, [box.Downloads], other.Quarantine, 30, long.MaxValue, false, null, default);
        Assert.Equal(2_500_000, report.FreedBytes);
        await service.RestoreAsync(box.Journal.SessionItems(report.SessionId), ConflictPolicy.Skip, false, null, default);
        Assert.Equal(2_500_000, new FileInfo(file).Length);
    }

    private sealed class Synchronous(Action<OperationProgress> action) : IProgress<OperationProgress>
    {
        public void Report(OperationProgress value) => action(value);
    }
}
