using T9Boost.Core.Analysis;
using T9Boost.Core.Cleaning;
using T9Boost.Core.Common;
using T9Boost.Core.Files;
using T9Boost.Core.Programs;
using T9Boost.Core.Recovery;

namespace T9Boost.Core.Tests;

public class AnalysisTests
{
    private static readonly DateTime Now = DateTime.UtcNow;

    private static OldFileCandidate Old(string path, long size, FileCategory category = FileCategory.Archive) => new()
    {
        Path = path, Size = size, CreatedUtc = Sandbox.Old, ModifiedUtc = Sandbox.Old, LastEvidenceUtc = Sandbox.Old, EvidenceSource = "", Category = category, Confidence = EvidenceConfidence.Low, Reason = "",
    };

    private static DuplicateGroup Group(long size, params string[] paths) => new("hash" + size, size, [.. paths.Select((p, i) => new DuplicateFile(p, size, Now.AddDays(-100 + i), Now.AddDays(-100 + i)))]);

    private static string P(params string[] parts) => Path.Combine([Path.GetPathRoot(Path.GetTempPath())!, .. parts]);

    [Fact]
    public void SameFileIsCountedOnceAcrossCategories()
    {
        var (a, copy, video, dump) = (P("d", "a.zip"), P("d", "a (1).zip"), P("d", "v.mp4"), P("temp", "x.bin"));
        var group = Group(100, a, copy);
        var result = AnalysisResult.Create(
        [
            .. AnalysisComposer.Duplicates(group), AnalysisComposer.OldFile(Old(a, 100), true, Now), AnalysisComposer.OldFile(Old(video, 1000), true, Now),
            AnalysisComposer.LargeFile(new(video, 1000, Now), ProtectionVerdict.None, true, Now), AnalysisComposer.LargeFile(new(dump, 5000, Now), ProtectionVerdict.None, true, Now),
            AnalysisComposer.LargeFile(new(P("jogo.pak"), 9000, Now), new(ProtectionReason.Game, "Biblioteca de jogos"), true, Now),
        ], [P("temp")], P());

        Assert.Equal(4, result.Items.Count);
        Assert.Equal(AnalysisCategory.OldFiles, Assert.Single(result.Items, i => i.Id == video).Category);
        Assert.Equal(1100, result.Totals.Recoverable); // O vídeo e uma das duas cópias; protegidos e arquivos em uso não entram.
        Assert.Equal(1000, result.Totals.Transferable);
        Assert.False(result.Items.Single(i => i.Safety == SafetyClass.Protected).CanSelect);
        Assert.Equal(0, AnalysisResult.Sum(result.Items, null).Transferable);
    }

    [Fact]
    public void OnlyDisposableItemsComePreselected()
    {
        using var box = new Sandbox();
        var rule = CleaningCatalog.Find("user.temp")!;
        var item = AnalysisComposer.Cleaning(new(rule, 3, 300, null), box.CleaningEnvironment, true)!;
        Assert.True(item is { Preselected: true, Safety: SafetyClass.Safe, CanSelect: true });
        Assert.Contains(item.Details, d => d.Value == box.Locations.TempDirectory);
        Assert.False(AnalysisComposer.Cleaning(new(rule, 3, 300, "Feche o programa"), box.CleaningEnvironment, true)!.CanSelect);
        Assert.Null(AnalysisComposer.Cleaning(new(rule, 0, 0, null), box.CleaningEnvironment, true));
        Assert.False(AnalysisComposer.OldFile(Old(P("a.zip"), 1), true, Now).Preselected);
    }

    [Theory]
    [InlineData("Win11_24H2_BrazilianPortuguese_x64.iso", FileCategory.DiskImage, "Imagem de instalação do Windows 11.")]
    [InlineData("Windows 10.iso", FileCategory.DiskImage, "Imagem de instalação do Windows 10.")]
    [InlineData("projeto.iso", FileCategory.DiskImage, "Imagem de disco.")]
    [InlineData("node-v22-x64.msi", FileCategory.Installer, "Instalador de programa.")]
    [InlineData("ferramenta.exe", FileCategory.Installer, "Executável avulso. Pode ser um programa que roda sem instalar.")]
    [InlineData("coisa.xyz", FileCategory.Other, null)]
    public void PurposeIsOnlyStatedWhenKnown(string name, FileCategory category, string? expected)
    {
        var explanation = ItemExplainer.OldFile(Old(P(name), 1, category), Now);
        Assert.Equal(expected, explanation.What);
        Assert.NotEmpty(explanation.Consequence);
    }

    [Fact]
    public void KeepRuleIsExplicitAndNeverRemovesEveryCopy()
    {
        using var box = new Sandbox();
        var original = Sandbox.Write(Path.Combine(box.Profile, "Videos", "filme.mp4"), "igual");
        var copy = Sandbox.Write(Path.Combine(box.Downloads, "filme (1).mp4"), "igual", Sandbox.Old.AddDays(-30));
        var files = new[] { copy, original }.Select(p => new DuplicateFile(p, 5, File.GetLastWriteTimeUtc(p), File.GetLastWriteTimeUtc(p))).ToList();
        var group = new DuplicateGroup("h", 5, files);

        Assert.Equal(original, DuplicateKeeper.Keep(group, KeepRule.BestPlace).Path);
        Assert.Equal(original, DuplicateKeeper.Keep(group, KeepRule.Newest).Path);
        Assert.Equal(copy, DuplicateKeeper.Keep(group, KeepRule.Oldest).Path);

        Assert.True(DuplicateKeeper.KeepsOne(group, new HashSet<string> { copy }));
        Assert.False(DuplicateKeeper.KeepsOne(group, new HashSet<string> { copy, original }));
        File.Delete(original); // A cópia que ficaria sumiu depois da análise.
        Assert.False(DuplicateKeeper.KeepsOne(group, new HashSet<string> { copy }));
    }

    private static string Project(Sandbox box, string name, DateTime activity, params string[] parent)
    {
        var project = Path.Combine([box.Root, .. parent, name]);
        Sandbox.Write(Path.Combine(project, "package.json"), "{}", activity);
        Sandbox.Write(Path.Combine(project, "src", "index.js"), "codigo", activity);
        Sandbox.Write(Path.Combine(project, "node_modules", "lib", "index.js"), "12345");
        return project;
    }

    [Fact]
    public async Task DependenciesOfIdleProjectsAreFoundAndRemovedWithoutTouchingTheCode()
    {
        using var box = new Sandbox();
        var idle = Project(box, "parado", Sandbox.Old, "Projetos");
        Sandbox.Write(Path.Combine(idle, "pnpm-lock.yaml"));
        var active = Project(box, "atual", DateTime.UtcNow.AddDays(-2), "Projetos");
        Project(box, "ferramenta", Sandbox.Old, "Program Files");
        var portable = Project(box, "app", Sandbox.Old, "Portatil");
        Sandbox.Write(Path.Combine(box.Root, "Portatil", "app.exe"));
        Sandbox.Write(Path.Combine(box.Root, "Portatil", "lib.dll"));
        Sandbox.Write(Path.Combine(box.Root, "solto", "node_modules", "x.js")); // Sem package.json ao lado, nada prova que dá para recriar.

        // Um link dentro das dependências sai sem que o destino dele seja tocado.
        var outside = Sandbox.Write(Path.Combine(box.Root, "fora", "importante.txt"));
        Directory.CreateSymbolicLink(Path.Combine(idle, "node_modules", "atalho"), Path.GetDirectoryName(outside)!);

        var root = new FolderNode(box.Root, null);
        Mirror(box.Root, root);
        var found = DevelopmentResidues.Find(root, box.Policy, DateTime.UtcNow, default);
        Assert.Equal([active, idle], found.Select(f => f.Project).Order());
        Assert.Contains("em uso", found.Single(f => f.Project == active).Refusal);
        Assert.Equal("pnpm install", found.Single(f => f.Project == idle).Restore);

        var service = box.Operations();
        var simulated = await service.DeleteResiduesAsync(found, box.Policy, [box.Root], true, null, default);
        Assert.Equal((1, 1), (simulated.Completed, simulated.Failures.Count));
        Assert.True(Directory.Exists(Path.Combine(idle, "node_modules")));

        var report = await service.DeleteResiduesAsync([.. found, new(Path.Combine(portable, "node_modules"), portable, "", 1, null, "", null), new(Path.Combine(idle, "src"), idle, "", 1, null, "", null)], box.Policy, [box.Root], false, null, default);
        Assert.Equal((1, 3), (report.Completed, report.Failures.Count));
        Assert.False(Directory.Exists(Path.Combine(idle, "node_modules")));
        Assert.True(File.Exists(outside) && File.Exists(Path.Combine(idle, "src", "index.js")) && File.Exists(Path.Combine(idle, "package.json")));
        Assert.True(Directory.Exists(Path.Combine(active, "node_modules")) && Directory.Exists(Path.Combine(portable, "node_modules")));
        Assert.Empty(Directory.GetFileSystemEntries(idle, "*.t9-removendo"));
    }

    [Fact]
    public void InterruptedDependencyRemovalIsFinishedOnNextStart()
    {
        using var box = new Sandbox();
        var project = Project(box, "parado", Sandbox.Old, "Projetos");
        var path = Path.Combine(project, "node_modules");
        var session = box.Journal.BeginSession(OperationKind.Purge, "teste", false);
        box.Journal.AddPending(new("1", session, OperationKind.Purge, path, "", 5, default, null, "", ItemState.Pending, null, DateTime.UtcNow, null));
        Directory.Move(path, path + ".t9-removendo");

        Assert.Equal(1, box.Operations().RecoverInterrupted());
        Assert.False(Directory.Exists(path + ".t9-removendo"));
        Assert.Equal(ItemState.Purged, box.Journal.FindItem("1")!.State);
        Assert.True(File.Exists(Path.Combine(project, "src", "index.js")));
    }

    private static void Mirror(string path, FolderNode node)
    {
        foreach (var directory in new DirectoryInfo(path).EnumerateDirectories().Where(d => d.LinkTarget is null))
        {
            var child = new FolderNode(directory.Name, node);
            node.Children.Add(child);
            Mirror(directory.FullName, child);
        }
    }

    [Fact]
    public void ProgramUseRequiresEvidence()
    {
        InstalledProgram Make(string name, DateTime? installed = null, string? location = null) => new() { Id = name, Name = name, InstalledUtc = installed ?? Now.AddYears(-3), Location = location };
        ProgramUse Use(InstalledProgram p, params LaunchRecord[] launches) => ProgramCatalog.Assess(p, launches, [P("aberto", "app.exe")], Now).Use;
        var blender = new LaunchRecord(P("Blender", "blender.exe"), Now.AddDays(-400));

        Assert.Equal(ProgramUse.Unknown, Use(Make("Blender 4.1"))); // Instalado há anos, sem registro: não é "pouco usado".
        Assert.Equal(ProgramUse.Abandoned, Use(Make("Blender 4.1"), blender));
        Assert.Equal(ProgramUse.Rare, Use(Make("Blender 4.1"), blender with { LastUtc = Now.AddDays(-100) }));
        Assert.Equal(ProgramUse.Occasional, Use(Make("Blender 4.1", Now.AddDays(-10)), blender));
        // O navegador fixado na barra é registrado só pelo identificador, sem caminho.
        Assert.Equal(ProgramUse.Frequent, Use(Make("Google Chrome"), new(P("Chrome", "chrome.exe"), Now.AddDays(-300)), new("Chrome", Now.AddDays(-1))));
        Assert.Equal(ProgramUse.Active, Use(Make("Ferramenta", location: P("aberto"))));
        Assert.Equal(ProgramUse.Essential, Use(Make("Microsoft Visual C++ 2015-2022 Redistributable (x64)"), blender));
        Assert.Equal("Edição de imagens", ProgramCatalog.PurposeOf("Adobe Photoshop 2025"));
        Assert.Null(ProgramCatalog.PurposeOf("Digital Sales Suite")); // "git" dentro de uma palavra não identifica nada.
    }

    [Fact]
    public void CommandLinesAreSplitWithoutAShell()
    {
        bool Exists(string path) => path is @"C:\Program Files\App\uninst.exe" or @"C:\a.exe";
        Assert.True(CommandLine.TrySplit("\"C:\\Program Files\\App\\uninst.exe\" /S", Exists, out var file, out var arguments));
        Assert.Equal((@"C:\Program Files\App\uninst.exe", "/S"), (file, arguments));
        Assert.True(CommandLine.TrySplit(@"C:\Program Files\App\uninst.exe --x", Exists, out file, out arguments));
        Assert.Equal((@"C:\Program Files\App\uninst.exe", "--x"), (file, arguments));
        Assert.False(CommandLine.TrySplit(@"C:\Program Files\Sumiu\uninst.exe", Exists, out _, out _));
        Assert.Equal("{90160000-008C-0000-1000-0000000FF1CE}", CommandLine.MsiProduct("MsiExec.exe /I{90160000-008c-0000-1000-0000000ff1ce}"));
        Assert.Null(CommandLine.MsiProduct(@"C:\a.exe {90160000-008C-0000-1000-0000000FF1CE}"));
    }

    [Fact]
    public void ChangesKeepTheOriginalValueUntilReverted()
    {
        using var box = new Sandbox();
        var store = new ChangeStore(box.Database);
        var change = store.Add(ChangeKind.Startup, "Discord", "Run|Discord", "", "AwAAAA==");
        store.Forget(store.Add(ChangeKind.Startup, "Outro", "Run|Outro", "", "").Id);
        Assert.Equal((change.Id, ""), (Assert.Single(store.Active()).Id, store.Active()[0].Original));
        store.MarkReverted(change.Id);
        Assert.Empty(store.Active());
    }

    [Fact]
    public async Task UserPauseDoesNotReleaseAPauseCausedByAGame()
    {
        var game = new PauseGate();
        var user = new PauseGate(game);
        game.Pause();
        user.Pause();
        user.Resume();
        Assert.True(user.IsPaused);
        var waiting = Task.Run(() => user.Wait(default));
        Assert.NotSame(waiting, await Task.WhenAny(waiting, Task.Delay(150)));
        game.Resume();
        await waiting.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task FolderIsFoundInTheStorageMap()
    {
        using var box = new Sandbox();
        Sandbox.Write(Path.Combine(box.Root, "Program Files", "App", "dados.bin"), new string('x', 2 << 20));
        var scan = await new StorageScanner(new TestPlatform(), box.Locations).ScanAsync(box.Root, null, PauseGate.AlwaysOpen, default);
        Assert.Equal(2 << 20, scan.Root.Find(Path.Combine(box.Root, "Program Files", "App"))!.Size);
        Assert.Null(scan.Root.Find(Path.Combine(box.Root, "Program Files", "Outro")));
    }
}
