using T9Boost.Core.Files;

namespace T9Boost.Core.Tests;

public class ProtectionTests
{
    private static ProtectionReason File(string name)
    {
        using var box = new Sandbox();
        return box.Policy.CheckFile(Path.Combine(box.Downloads, name), FileAttributes.Normal).Reason;
    }

    [Theory]
    [InlineData(".env", ProtectionReason.Credential)]
    [InlineData(".env.production", ProtectionReason.Credential)]
    [InlineData("id_ed25519", ProtectionReason.Credential)]
    [InlineData("servidor.pem", ProtectionReason.Credential)]
    [InlineData("certificado.PFX", ProtectionReason.Credential)]
    [InlineData("Minhas senhas.txt", ProtectionReason.Credential)]
    [InlineData("loja.sqlite", ProtectionReason.Database)]
    [InlineData("dump.sql", ProtectionReason.Database)]
    [InlineData("capa.psd", ProtectionReason.CreativeProject)]
    [InlineData("vinheta.aep", ProtectionReason.CreativeProject)]
    [InlineData("logo.ai", ProtectionReason.CreativeProject)]
    [InlineData("App.sln", ProtectionReason.Project)]
    [InlineData("config.yaml", ProtectionReason.Configuration)]
    [InlineData("NF-e 35240112345.pdf", ProtectionReason.Fiscal)]
    [InlineData("NFSe_março.pdf", ProtectionReason.Fiscal)]
    [InlineData("IRPF-2025.pdf", ProtectionReason.Fiscal)]
    [InlineData("Procuração assinada.pdf", ProtectionReason.Fiscal)]
    [InlineData("comprovante pix.png", ProtectionReason.Fiscal)]
    [InlineData("12345678900-IRPF-A-2025.DEC", ProtectionReason.Fiscal)]
    [InlineData("emails.pst", ProtectionReason.Backup)]
    [InlineData("Backup fotos.zip", ProtectionReason.Backup)]
    [InlineData("ChromeSetup.exe", ProtectionReason.None)]
    [InlineData("Foto das férias.jpg", ProtectionReason.None)]
    [InlineData("musicas.zip", ProtectionReason.None)]
    [InlineData("ubuntu-24.04.iso", ProtectionReason.None)]
    public void ClassifiesByNameAndExtension(string name, ProtectionReason expected) => Assert.Equal(expected, File(name));

    [Theory]
    [InlineData(0x00400000)] // RECALL_ON_DATA_ACCESS
    [InlineData(0x00040000)] // RECALL_ON_OPEN
    [InlineData((int)FileAttributes.Offline)]
    public void CloudOnlyFilesAreProtected(int attribute)
    {
        using var box = new Sandbox();
        Assert.Equal(ProtectionReason.Cloud, box.Policy.CheckFile(Path.Combine(box.Downloads, "a.zip"), (FileAttributes)attribute).Reason);
    }

    [Fact]
    public void SystemAppAndCloudFoldersAreProtected()
    {
        using var box = new Sandbox();
        var policy = box.Policy;
        Assert.True(policy.CheckDirectoryLocation(Path.Combine(box.Locations.WindowsDirectory, "System32")).IsProtected);
        Assert.True(policy.CheckDirectoryLocation(Path.Combine(box.Root, "Program Files", "Jogo")).IsProtected);
        Assert.True(policy.CheckDirectoryLocation(box.Locations.RoamingAppData).IsProtected);
        Assert.Equal(ProtectionReason.Cloud, policy.CheckDirectoryLocation(Path.Combine(box.Profile, "OneDrive", "Fotos")).Reason);
        Assert.Equal(ProtectionReason.Cloud, policy.CheckDirectoryLocation(Path.Combine(box.Profile, "OneDrive - Empresa")).Reason);
        Assert.Equal(ProtectionReason.Game, policy.CheckDirectoryLocation(Path.Combine(box.Root, "SteamLibrary")).Reason);
        Assert.Equal(ProtectionReason.Configuration, policy.CheckDirectoryLocation(Path.Combine(box.Profile, ".ssh")).Reason);
        Assert.False(policy.CheckDirectoryLocation(box.Downloads).IsProtected);
    }

    [Fact]
    public void SimilarNameIsNotInsideCriticalFolder()
    {
        using var box = new Sandbox();
        Assert.False(box.Policy.CheckDirectoryLocation(box.Locations.WindowsDirectory + " wallpapers").IsProtected);
    }

    [Fact]
    public void ProjectProtectsWholeTreeButLooseMarkerInDownloadsDoesNot()
    {
        using var box = new Sandbox();
        var asset = Sandbox.Write(Path.Combine(box.Desktop, "loja", "public", "img", "banner.png"));
        Sandbox.Write(Path.Combine(box.Desktop, "loja", "package.json"));
        Sandbox.Write(Path.Combine(box.Downloads, "package.json"));
        var installer = Sandbox.Write(Path.Combine(box.Downloads, "setup.exe"));
        var check = box.Policy.BeginRevalidation();
        Assert.Equal(ProtectionReason.Project, check.Check(asset).Reason);
        Assert.False(check.Check(installer).IsProtected);
    }

    [Fact]
    public void GitRepositoryIsProtectedEvenAtPersonalRoot()
    {
        using var box = new Sandbox();
        Directory.CreateDirectory(Path.Combine(box.Desktop, ".git"));
        var file = Sandbox.Write(Path.Combine(box.Desktop, "foto.png"));
        Assert.Equal(ProtectionReason.Project, box.Policy.BeginRevalidation().Check(file).Reason);
    }

    [Fact]
    public void MediaNextToEditingProjectAndPortableAppsAreProtected()
    {
        using var box = new Sandbox();
        var clip = Sandbox.Write(Path.Combine(box.Desktop, "Casamento", "brutos", "clip.mp4"));
        Sandbox.Write(Path.Combine(box.Desktop, "Casamento", "edicao.prproj"));
        var portable = Sandbox.Write(Path.Combine(box.Downloads, "ferramenta", "tool.exe"));
        Sandbox.Write(Path.Combine(box.Downloads, "ferramenta", "tool.dll"));
        var check = box.Policy.BeginRevalidation();
        Assert.Equal(ProtectionReason.CreativeProject, check.Check(clip).Reason);
        Assert.Equal(ProtectionReason.Application, check.Check(portable).Reason);
    }

    [Fact]
    public void UserExclusionsAreRespected()
    {
        using var box = new Sandbox();
        var folder = Path.Combine(box.Downloads, "clientes");
        var file = Sandbox.Write(Path.Combine(folder, "a", "b.zip"));
        var single = Sandbox.Write(Path.Combine(box.Downloads, "c.zip"));
        var policy = new ProtectionPolicy(box.Locations, [new(folder, ExclusionKind.Protect), new(single, ExclusionKind.Ignore)]);
        Assert.Equal(ProtectionReason.UserProtected, policy.BeginRevalidation().Check(file).Reason);
        Assert.Equal(ProtectionReason.UserIgnored, policy.BeginRevalidation().Check(single).Reason);
    }

    [Fact]
    public void MissingFileIsTreatedAsUnverifiable()
    {
        using var box = new Sandbox();
        Assert.Equal(ProtectionReason.Unverifiable, box.Policy.BeginRevalidation().Check(Path.Combine(box.Downloads, "nao-existe.zip")).Reason);
    }

    [Theory]
    [InlineData("relativo/arquivo.txt")]
    [InlineData("")]
    [InlineData(null)]
    public void RejectsAmbiguousPaths(string? path) => Assert.False(PathGuard.TryNormalize(path, out _));

    [Fact]
    public void RejectsTraversal()
    {
        using var box = new Sandbox();
        Assert.False(PathGuard.TryNormalize(box.Downloads + Path.DirectorySeparatorChar + ".." + Path.DirectorySeparatorChar + "x", out _));
        Assert.False(PathGuard.IsInside(box.Downloads + "2", box.Downloads));
        Assert.False(PathGuard.IsStrictlyInside(box.Downloads, box.Downloads));
    }
}
