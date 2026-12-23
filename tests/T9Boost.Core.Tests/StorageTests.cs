using T9Boost.Core.Common;
using T9Boost.Core.Files;

namespace T9Boost.Core.Tests;

public class StorageTests
{
    [Fact]
    public async Task TotalsMatchAndLinksAreNotFollowed()
    {
        using var box = new Sandbox();
        var root = box.Dir("disco");
        Sandbox.Write(Path.Combine(root, "a", "filme.mkv"), new string('x', 5_000_000));
        Sandbox.Write(Path.Combine(root, "a", "b", "foto.jpg"), new string('x', 2_000_000));
        Sandbox.Write(Path.Combine(root, "c.txt"), new string('x', 10));
        Directory.CreateSymbolicLink(Path.Combine(root, "a", "ciclo"), root);
        var result = await new StorageScanner(new TestPlatform(), box.Locations).ScanAsync(root, null, PauseGate.AlwaysOpen, default);
        Assert.Equal(7_000_010, result.Root.Size);
        Assert.Equal(3, result.Root.FileCount);
        Assert.Equal(Path.Combine(root, "a"), result.LargestFolders[0].FullPath);
        Assert.Equal(7_000_000, result.LargestFolders[0].Size);
        Assert.Equal("filme.mkv", Path.GetFileName(Assert.Single(result.LargestFiles).Path));
        Assert.Equal(FileCategory.Video, result.Categories[0].Category);
        Assert.Equal(".mkv", result.Extensions[0].Extension);
    }

    [Fact]
    public async Task FindsOnlyTrueDuplicates()
    {
        using var box = new Sandbox();
        var content = new string('a', 400_000);
        var older = Sandbox.Write(Path.Combine(box.Downloads, "video.mp4"), content, DateTime.UtcNow.AddYears(-1));
        var newer = Sandbox.Write(Path.Combine(box.Desktop, "video - cópia.mp4"), content);
        Sandbox.Write(Path.Combine(box.Desktop, "quase.mp4"), string.Concat(content.AsSpan(0, 200_000), "b", content.AsSpan(200_001))); // Mesmo tamanho e mesmas pontas
        Sandbox.Write(Path.Combine(box.Desktop, "projeto", "package.json"));
        Sandbox.Write(Path.Combine(box.Desktop, "projeto", "video.mp4"), content);
        Sandbox.Write(Path.Combine(box.Desktop, "Backup", "video.mp4"), content);
        var result = await new DuplicateFinder(box.Policy, new TestPlatform()).FindAsync([box.Downloads, box.Desktop], 1, null, PauseGate.AlwaysOpen, default);
        var group = Assert.Single(result.Groups);
        Assert.Equal([older, newer], group.Files.Select(f => f.Path));
        Assert.Equal(400_000, result.RecoverableBytes);
    }
}
