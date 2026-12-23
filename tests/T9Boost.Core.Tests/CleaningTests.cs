using T9Boost.Core.Cleaning;
using T9Boost.Core.Common;

namespace T9Boost.Core.Tests;

public class CleaningTests
{
    private static CleaningEngine Engine(Sandbox box, params string[] running) => new(box.CleaningEnvironment, new TestPlatform(), p => running.Contains(p));

    private static RuleResult Run(Sandbox box, string rule, bool simulate = false, params string[] running) =>
        Engine(box, running).Execute(CleaningCatalog.Find(rule)!, simulate, PauseGate.AlwaysOpen, default);

    [Fact]
    public void RemovesOnlyOldTemporaryFiles()
    {
        using var box = new Sandbox();
        var temp = box.Locations.TempDirectory;
        var old = Sandbox.Write(Path.Combine(temp, "x", "velho.tmp"), "12345");
        var recent = Sandbox.Write(Path.Combine(temp, "novo.tmp"), date: DateTime.UtcNow.AddDays(-1));
        var analysis = Engine(box).Analyze(CleaningCatalog.Find("user.temp")!, PauseGate.AlwaysOpen, default);
        if (OperatingSystem.IsWindows()) Assert.Equal((1L, 5L), (analysis.Files, analysis.Bytes));

        Assert.Equal(analysis.Files, Run(box, "user.temp", simulate: true).Removed);
        Assert.True(File.Exists(old));
        var result = Run(box, "user.temp");
        Assert.Equal(analysis.Bytes, result.Bytes);
        Assert.Equal(analysis.Files == 0, File.Exists(old));
        Assert.True(File.Exists(recent));
        Assert.True(Directory.Exists(temp));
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
        string[] disposable = ["Temp", "CrashDumps", "WER", "Minidump", "LiveKernelReports", "INetCache", "Explorer", "Cache_Data", "Code Cache", "GPUCache", "cache2", "Media Cache Files", "Peak Files", "_cacache", "adobeTemp"];
        Assert.Equal(CleaningCatalog.All.Count, CleaningCatalog.All.Select(r => r.Id).Distinct().Count());
        foreach (var rule in CleaningCatalog.All)
        {
            foreach (var target in rule.Targets(box.CleaningEnvironment))
            {
                var segments = target.Directory[box.Root.Length..].Split(Path.DirectorySeparatorChar);
                Assert.True(segments.Any(disposable.Contains) || (rule.Id == "windows.dumps" && target is { Pattern: "MEMORY.DMP", Recursive: false }), $"{rule.Id}: {target.Directory}");
                Assert.DoesNotContain(segments, s => s.Contains("shader", StringComparison.OrdinalIgnoreCase) || s.Equals("WinSxS", StringComparison.OrdinalIgnoreCase));
            }
        }
    }

    [Fact]
    public void OneClickDefaultsContainOnlySafeFileRules() =>
        Assert.All(CleaningCatalog.All.Where(r => r.EnabledByDefault), r => Assert.True(r is { Risk: CleaningRisk.Safe, Method: CleaningMethod.Files }));
}
