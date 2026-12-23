using T9Boost.Core.Common;
using T9Boost.Core.Files;

namespace T9Boost.Core.Tests;

public class OldFileScannerTests
{
    private static Task<OldFileScanResult> Scan(Sandbox box, bool reliable = false, Dictionary<string, DateTime>? recent = null, params string[] roots) =>
        new OldFileScanner(box.Policy, new TestPlatform()).ScanAsync(new OldFileScanOptions
        {
            Roots = roots.Length > 0 ? roots : [box.Downloads, box.Desktop],
            CutoffUtc = OldFileScanner.DefaultCutoff(DateTime.UtcNow),
            LastAccessReliable = reliable,
            RecentUsage = recent ?? [],
        }, null, PauseGate.AlwaysOpen, default);

    [Fact]
    public async Task FindsOldFilesAndNeverMarksThemAsSafe()
    {
        using var box = new Sandbox();
        var old = Sandbox.Write(Path.Combine(box.Downloads, "ChromeSetup.exe"));
        Sandbox.Write(Path.Combine(box.Downloads, "novo.zip"), date: DateTime.UtcNow.AddDays(-10));
        var result = await Scan(box);
        var found = Assert.Single(result.Candidates);
        Assert.Equal(old, found.Path);
        Assert.Equal(FileCategory.Installer, found.Category);
        Assert.Equal(SafetyClass.Review, found.Safety);
        Assert.Null(found.AccessedUtc);
        Assert.Contains("não registra o último acesso", found.Reason);
    }

    [Fact]
    public async Task DefaultPeriodIsFiveMonths()
    {
        using var box = new Sandbox();
        Sandbox.Write(Path.Combine(box.Downloads, "quatro.zip"), date: DateTime.UtcNow.AddMonths(-4));
        Sandbox.Write(Path.Combine(box.Downloads, "seis.zip"), date: DateTime.UtcNow.AddMonths(-6));
        Assert.Equal("seis.zip", Assert.Single((await Scan(box)).Candidates).Name);
    }

    [Fact]
    public async Task RecentlyCopiedFileWithOldModificationDateIsNotOld()
    {
        if (!OperatingSystem.IsWindows()) return; // Fora do NTFS a data de criação não é configurável.
        using var box = new Sandbox();
        var file = Sandbox.Write(Path.Combine(box.Downloads, "copiado.zip"));
        File.SetCreationTimeUtc(file, DateTime.UtcNow.AddDays(-1));
        Assert.Empty((await Scan(box)).Candidates);
    }

    [Fact]
    public async Task AccessTimeCountsOnlyWhenReliable()
    {
        using var box = new Sandbox();
        var file = Sandbox.Write(Path.Combine(box.Downloads, "video.mp4"));
        File.SetLastAccessTimeUtc(file, DateTime.UtcNow.AddDays(-2));
        Assert.Empty((await Scan(box, reliable: true)).Candidates);
        Assert.Single((await Scan(box, reliable: false)).Candidates);
    }

    [Fact]
    public async Task WindowsRecentListIsEvidenceOfUse()
    {
        using var box = new Sandbox();
        var file = Sandbox.Write(Path.Combine(box.Downloads, "contratempo.pdf"));
        Assert.Empty((await Scan(box, recent: new(PathGuard.Comparer) { [file.ToUpperInvariant()] = DateTime.UtcNow.AddDays(-3) })).Candidates);
    }

    [Fact]
    public async Task ProtectedContentIsCountedButNeverListed()
    {
        using var box = new Sandbox();
        Sandbox.Write(Path.Combine(box.Desktop, "site", ".git", "HEAD"));
        Sandbox.Write(Path.Combine(box.Desktop, "site", "logo.png"));
        Sandbox.Write(Path.Combine(box.Downloads, "chave.pem"));
        Sandbox.Write(Path.Combine(box.Profile, "OneDrive", "foto.jpg"));
        var result = await Scan(box, roots: box.Profile);
        Assert.Empty(result.Candidates);
        Assert.Equal(1, result.ProtectedItems[ProtectionReason.Project]);
        Assert.Equal(1, result.ProtectedItems[ProtectionReason.Credential]);
        Assert.Equal(1, result.ProtectedItems[ProtectionReason.Cloud]);
    }

    [Fact]
    public async Task DoesNotFollowLinksAndDoesNotCountOverlappingRootsTwice()
    {
        using var box = new Sandbox();
        var outside = box.Dir("fora");
        Sandbox.Write(Path.Combine(outside, "externo.zip"));
        Directory.CreateSymbolicLink(Path.Combine(box.Downloads, "atalho"), outside);
        Sandbox.Write(Path.Combine(box.Downloads, "sub", "a.zip"));
        var result = await Scan(box, roots: [box.Downloads, Path.Combine(box.Downloads, "sub"), box.Downloads]);
        Assert.Equal("a.zip", Assert.Single(result.Candidates).Name);
    }

    [Fact]
    public async Task ScanDoesNotChangeAccessTime()
    {
        using var box = new Sandbox();
        var file = Sandbox.Write(Path.Combine(box.Downloads, "a.zip"));
        var before = File.GetLastAccessTimeUtc(file);
        await Scan(box);
        Assert.Equal(before, File.GetLastAccessTimeUtc(file));
        DuplicateFinder.WithoutTouchingAccessTime(file, s => s.ReadByte());
        Assert.Equal(before, File.GetLastAccessTimeUtc(file));
    }

    [Fact]
    public async Task FindsOldEmptyFolders()
    {
        using var box = new Sandbox();
        var empty = Directory.CreateDirectory(Path.Combine(box.Downloads, "vazia")).FullName;
        Directory.SetCreationTimeUtc(empty, Sandbox.Old);
        Directory.SetLastWriteTimeUtc(empty, Sandbox.Old);
        if (!OperatingSystem.IsWindows() && Directory.GetCreationTimeUtc(empty) > Sandbox.Old.AddDays(1)) return;
        Assert.Equal(FileCategory.EmptyFolder, Assert.Single((await Scan(box)).Candidates).Category);
    }

    [Fact]
    public async Task CancellationStopsTheScan()
    {
        using var box = new Sandbox();
        for (var i = 0; i < 50; i++) box.Dir("Users", "Teste", "Downloads", "d" + i);
        using var source = new CancellationTokenSource();
        source.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new OldFileScanner(box.Policy, new TestPlatform()).ScanAsync(
            new OldFileScanOptions { Roots = [box.Downloads], CutoffUtc = DateTime.UtcNow }, null, PauseGate.AlwaysOpen, source.Token));
    }

    [Fact]
    public async Task PausedScanWaitsAndThenFinishes()
    {
        using var box = new Sandbox();
        Sandbox.Write(Path.Combine(box.Downloads, "a.zip"));
        var gate = new PauseGate();
        gate.Pause();
        var scan = new OldFileScanner(box.Policy, new TestPlatform()).ScanAsync(new OldFileScanOptions { Roots = [box.Downloads], CutoffUtc = DateTime.UtcNow }, null, gate, default);
        await Task.Delay(150);
        Assert.False(scan.IsCompleted);
        gate.Resume();
        Assert.Single((await scan).Candidates);
    }

    [Theory]
    [InlineData("OBS", "2025-01-02 10-20-30.mkv", FileCategory.Recording)]
    [InlineData("Counter-strike 2", "Counter-strike 2 2025.01.02 - 10.20.30.01.DVR.mp4", FileCategory.Recording)]
    [InlineData("Renders", "vinheta.mp4", FileCategory.Export)]
    [InlineData("Downloads", "filme.mkv", FileCategory.Video)]
    [InlineData("Downloads", "windows.iso", FileCategory.DiskImage)]
    [InlineData("Downloads", "jogo.zip.crdownload", FileCategory.IncompleteDownload)]
    public void ClassifiesPersonalFiles(string folder, string name, FileCategory expected) => Assert.Equal(expected, FileKinds.Classify(Path.Combine(folder, name)));
}
