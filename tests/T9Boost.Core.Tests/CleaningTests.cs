using T9Boost.Core.Cleaning;
using T9Boost.Core.Common;

namespace T9Boost.Core.Tests;

public class CleaningTests
{
    private static CleaningEngine Engine(Sandbox box, params string[] running) => new(box.CleaningEnvironment, new TestPlatform(), p => running.Contains(p));

    private static RuleResult Run(Sandbox box, string rule, bool simulate = false, params string[] running) =>
        Engine(box, running).Execute(CleaningCatalog.Find(rule)!, simulate, PauseGate.AlwaysOpen, default);

    /// <summary>Relógio adiantado: fora do Windows a data de criação não pode ser retroagida.</summary>
    private sealed class Later(TimeSpan by) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow + by;
    }

    private static CleaningEngine TempEngine(Sandbox box, TimeSpan later) => new(box.CleaningEnvironment, new TestPlatform(), _ => false, new Later(later));

    [Fact]
    public void TemporaryFolderIsEmptiedIncludingFoldersAndSensitiveNames()
    {
        using var box = new Sandbox();
        var temp = box.Locations.TempDirectory;
        Directory.CreateDirectory(Path.Combine(temp, ".tmp1aRh7E")); // Pasta vazia, como as que instaladores deixam.
        Sandbox.Write(Path.Combine(temp, "x", "y", "velho.tmp"), "12345");
        File.SetAttributes(Sandbox.Write(Path.Combine(temp, "perfil", "Cookies"), "1"), FileAttributes.ReadOnly);
        Sandbox.Write(Path.Combine(temp, "Adobe", "After Effects", "cache.aec"), "22");
        var rule = CleaningCatalog.Find("user.temp")!;
        var engine = TempEngine(box, TimeSpan.FromHours(2));

        var analysis = engine.Analyze(rule, PauseGate.AlwaysOpen, default);
        Assert.Equal((4L, 8L), (analysis.Files, analysis.Bytes));
        Assert.Equal(4, engine.Execute(rule, true, PauseGate.AlwaysOpen, default).Removed);
        Assert.Equal(4, Directory.GetFileSystemEntries(temp).Length);

        var result = engine.Execute(rule, false, PauseGate.AlwaysOpen, default);
        Assert.Equal((4L, 8L, 0L), (result.Removed, result.Bytes, result.Skipped));
        Assert.Equal([Path.Combine(temp, "Adobe")], Directory.GetFileSystemEntries(temp)); // A pasta compartilhada fica, vazia.
        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(temp, "Adobe")));
    }

    [Fact]
    public void TemporaryItemStaysWholeWhenAnythingInsideIsRecent()
    {
        using var box = new Sandbox();
        var temp = box.Locations.TempDirectory;
        var old = Sandbox.Write(Path.Combine(temp, "programa", "biblioteca.dll"));
        var recent = Path.Combine(temp, "programa", "dados", "agora.log");
        Sandbox.Write(recent);
        File.SetLastWriteTimeUtc(recent, DateTime.UtcNow.AddMinutes(90));
        var session = Sandbox.Write(Path.Combine(temp, "claude", "projeto", "tarefa.txt"));
        var repository = Sandbox.Write(Path.Combine(temp, "copia", ".git", "HEAD"));
        var loose = Sandbox.Write(Path.Combine(temp, "solto.tmp"));

        Assert.Equal(1, TempEngine(box, TimeSpan.FromHours(2)).Execute(CleaningCatalog.Find("user.temp")!, false, PauseGate.AlwaysOpen, default).Removed);
        Assert.True(File.Exists(old) && File.Exists(recent) && File.Exists(session) && File.Exists(repository));
        Assert.False(File.Exists(loose));

        TempEngine(box, TimeSpan.FromDays(8)).Execute(CleaningCatalog.Find("user.temp")!, false, PauseGate.AlwaysOpen, default);
        Assert.False(File.Exists(session) || File.Exists(repository) || File.Exists(old));
    }

    [Fact]
    public void TemporaryCleaningRemovesLinksWithoutTouchingTheirTargets()
    {
        using var box = new Sandbox();
        var temp = box.Locations.TempDirectory;
        var outside = Sandbox.Write(Path.Combine(box.Desktop, "importante", "tese.docx"));
        Sandbox.Write(Path.Combine(temp, "pacote", "a.js"));
        Directory.CreateSymbolicLink(Path.Combine(temp, "pacote", "link"), Path.GetDirectoryName(outside)!);
        Directory.CreateSymbolicLink(Path.Combine(temp, "direto"), Path.GetDirectoryName(outside)!);

        TempEngine(box, TimeSpan.FromHours(2)).Execute(CleaningCatalog.Find("user.temp")!, false, PauseGate.AlwaysOpen, default);
        Assert.False(Directory.Exists(Path.Combine(temp, "pacote")));
        Assert.True(File.Exists(outside));
    }

    [Fact]
    public void TemporaryRuleIgnoresAFolderThatIsNotTemp()
    {
        using var box = new Sandbox();
        var file = Sandbox.Write(Path.Combine(box.Downloads, "foto.jpg"));
        var engine = new CleaningEngine(box.CleaningEnvironment with { TempDirectory = box.Downloads }, new TestPlatform(), _ => false, new Later(TimeSpan.FromDays(30)));
        Assert.Equal(0, engine.Execute(CleaningCatalog.Find("user.temp")!, false, PauseGate.AlwaysOpen, default).Removed);
        Assert.True(File.Exists(file));
    }

    [Fact]
    public void SavedSelectionReceivesNewDefaultsOnlyOnce()
    {
        var migrated = CleaningCatalog.InitialSelection(["user.temp", "app.chrome", "bin.empty"], 0);
        Assert.Equal(["app.adobe.installers", "app.adobe.media", "bin.empty", "gpu.installers", "user.temp"], migrated.Order());
        Assert.Equal(["app.chrome"], CleaningCatalog.InitialSelection(["app.chrome"], CleaningCatalog.SelectionRevision));
        var defaults = CleaningCatalog.InitialSelection(null, 0);
        Assert.DoesNotContain(defaults, id => id is "gpu.shaders" or "app.chrome" or "app.edge" or "app.brave" or "app.firefox" or "bin.empty");
        Assert.All(migrated.Concat(defaults), id => Assert.NotNull(CleaningCatalog.Find(id)));
    }

    [Fact]
    public void BrowserCleaningPreservesUserData()
    {
        using var box = new Sandbox();
        var data = Path.Combine(box.Locations.LocalAppData, "Google", "Chrome", "User Data");
        string[] keep =
        [
            "Local State", "Default/Login Data", "Default/Preferences", "Default/Bookmarks", "Default/History", "Default/Network/Cookies", "Default/Sessions/Session_1",
            "Default/Extensions/abc/manifest.json", "Default/IndexedDB/site/1.ldb", "Default/Local Storage/leveldb/1.ldb", "Default/Service Worker/CacheStorage/x",
            "Profile 1/Login Data", "Default/Cache/Cache_Data/Cookies", // Mesmo um nome sensível dentro do cache é preservado.
        ];
        string[] remove = ["Default/Cache/Cache_Data/f_000001", "Default/Code Cache/js/abc_0", "Default/GPUCache/data_1", "Profile 1/Cache/Cache_Data/f_1"];
        foreach (var f in keep.Concat(remove)) Sandbox.Write(Path.Combine(data, f));

        Assert.Equal(remove.Length, Run(box, "app.chrome").Removed);
        Assert.All(keep, f => Assert.True(File.Exists(Path.Combine(data, f)), f));
        Assert.All(remove, f => Assert.False(File.Exists(Path.Combine(data, f)), f));
    }

    [Fact]
    public void AdobeInstallerLeftoversRespectAgeAndRunningInstaller()
    {
        using var box = new Sandbox();
        var old = Sandbox.Write(Path.Combine(box.Root, "adobeTemp", "ETR1", "pacote.pimx"));
        var recent = Sandbox.Write(Path.Combine(box.Root, "adobeTemp", "ETR2", "baixando.zip"), date: DateTime.UtcNow.AddDays(-2));
        var sibling = Sandbox.Write(Path.Combine(box.Root, "outra", "pacote.pimx"));

        Assert.Contains("instalador da Adobe", Run(box, "app.adobe.installers", running: "Set-up").Message);
        Assert.True(File.Exists(old));
        // A data de criação só pode ser retroagida em todos os sistemas no Windows; fora dele, o arquivo conta como recente.
        Assert.Equal(OperatingSystem.IsWindows() ? 1 : Run(box, "app.adobe.installers", simulate: true).Removed, Run(box, "app.adobe.installers").Removed);
        if (OperatingSystem.IsWindows()) Assert.False(File.Exists(old));
        Assert.True(File.Exists(recent) && File.Exists(sibling));
    }

    [Fact]
    public void RunningApplicationBlocksTheRule()
    {
        using var box = new Sandbox();
        var file = Sandbox.Write(Path.Combine(box.Locations.RoamingAppData, "discord", "Cache", "Cache_Data", "f_1"));
        var result = Run(box, "app.discord", running: "Discord");
        Assert.Equal(0, result.Removed);
        Assert.NotNull(result.Message);
        Assert.True(File.Exists(file));
        Assert.NotNull(Engine(box, "Discord").Analyze(CleaningCatalog.Find("app.discord")!, PauseGate.AlwaysOpen, default).Blocked);
    }

    [Fact]
    public void NeverFollowsLinks()
    {
        using var box = new Sandbox();
        var outside = Sandbox.Write(Path.Combine(box.Desktop, "importante", "tese.docx"));
        var cache = Path.Combine(box.Locations.RoamingAppData, "discord");
        Directory.CreateDirectory(Path.Combine(cache, "Cache"));
        Directory.CreateSymbolicLink(Path.Combine(cache, "GPUCache"), Path.GetDirectoryName(outside)!); // Alvo da regra é um link
        Directory.CreateSymbolicLink(Path.Combine(cache, "Cache", "Cache_Data"), Path.GetDirectoryName(outside)!);
        Sandbox.Write(Path.Combine(cache, "Code Cache", "js", "a"));
        Directory.CreateSymbolicLink(Path.Combine(cache, "Code Cache", "link"), Path.GetDirectoryName(outside)!); // Link dentro do alvo
        Assert.Equal(1, Run(box, "app.discord").Removed);
        Assert.True(File.Exists(outside));
    }

    [Fact]
    public void FilesInUseAreSkipped()
    {
        using var box = new Sandbox();
        var file = Sandbox.Write(Path.Combine(box.Locations.RoamingAppData, "discord", "GPUCache", "data_0"));
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            if (!OperatingSystem.IsWindows()) return; // O bloqueio obrigatório só existe no Windows.
            Assert.Equal(1, Run(box, "app.discord").Skipped);
        }

        Assert.True(File.Exists(file));
    }

    [Fact]
    public void CatalogStaysInsideDisposableFolders()
    {
        using var box = new Sandbox();
        string[] disposable = ["Temp", "CrashDumps", "WER", "Minidump", "LiveKernelReports", "INetCache", "Explorer", "Cache_Data", "Code Cache", "GPUCache", "cache2", "Media Cache Files", "Peak Files", "_cacache", "adobeTemp", "Download", "NVIDIA", "AMD", "D3DSCache"];
        Assert.Equal(CleaningCatalog.All.Count, CleaningCatalog.All.Select(r => r.Id).Distinct().Count());
        foreach (var rule in CleaningCatalog.All)
        {
            foreach (var target in rule.Targets(box.CleaningEnvironment))
            {
                var segments = target.Directory[box.Root.Length..].Split(Path.DirectorySeparatorChar);
                Assert.True(segments.Any(disposable.Contains) || (rule.Id == "windows.dumps" && target is { Pattern: "MEMORY.DMP", Recursive: false }), $"{rule.Id}: {target.Directory}");
                Assert.DoesNotContain(segments, s => s.Equals("WinSxS", StringComparison.OrdinalIgnoreCase));
            }
        }
    }

    [Fact]
    public void OneClickDefaultsContainOnlySafeFileRules() =>
        Assert.All(CleaningCatalog.All.Where(r => r.EnabledByDefault), r => Assert.True(r is { Risk: CleaningRisk.Safe, Method: CleaningMethod.Files }));
}
