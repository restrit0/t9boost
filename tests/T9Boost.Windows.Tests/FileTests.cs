using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using T9Boost.Core.Common;
using T9Boost.Core.Files;
using T9Boost.Core.Recovery;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace T9Boost.Windows.Tests;

/// <summary>Comportamentos que só existem em um Windows real com NTFS. Usa apenas pastas descartáveis.</summary>
public sealed class FileTests : IDisposable
{
    private readonly Sandbox _box = new();
    private readonly WindowsFilePlatform _platform = new();

    public void Dispose() => _box.Dispose();

    [Fact]
    public void Junction_e_link_simbolico_sao_resolvidos_para_o_destino_real()
    {
        var target = _box.Dir("Users", "Teste", "AppData", "Local", "Segredo");
        Sandbox.Write(Path.Combine(target, "dados.zip"));
        var junction = Path.Combine(_box.Downloads, "atalho");
        Run("cmd.exe", $"/c mklink /J \"{junction}\" \"{target}\"");
        var link = Path.Combine(_box.Downloads, "link");
        Directory.CreateSymbolicLink(link, target);

        Assert.Equal(Path.Combine(target, "dados.zip"), _platform.ResolveFinalPath(Path.Combine(junction, "dados.zip")), ignoreCase: true);
        Assert.Equal(Path.Combine(target, "dados.zip"), _platform.ResolveFinalPath(Path.Combine(link, "dados.zip")), ignoreCase: true);
    }

    [Fact]
    public async Task Quarentena_recusa_arquivo_alcancado_por_junction()
    {
        var target = _box.Dir("Users", "Teste", "AppData", "Local", "Segredo");
        var file = Sandbox.Write(Path.Combine(target, "dados.zip"));
        Run("cmd.exe", $"/c mklink /J \"{Path.Combine(_box.Downloads, "atalho")}\" \"{target}\"");

        var report = await _box.QuarantineAsync(Operations(), Path.Combine(_box.Downloads, "atalho", "dados.zip"));

        Assert.Equal(0, report.Completed);
        Assert.True(File.Exists(file));
    }

    [Fact]
    public void Limpeza_da_Temp_preserva_programa_em_execucao_e_arquivo_aberto()
    {
        var temp = _box.Locations.TempDirectory;
        var program = Path.Combine(temp, "programa", "espera.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(program)!);
        File.Copy(Path.Combine(Environment.SystemDirectory, "cmd.exe"), program);
        var beside = Sandbox.Write(Path.Combine(temp, "programa", "recursos", "dados.bin"));
        var opened = Sandbox.Write(Path.Combine(temp, "documento", "aberto.docx"));
        var loose = Sandbox.Write(Path.Combine(temp, "resto", "velho.tmp"));
        var engine = new T9Boost.Core.Cleaning.CleaningEngine(_box.CleaningEnvironment, _platform, _ => false, new Tomorrow());
        using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(program, "/q /k") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true })!;
        try
        {
            using (File.Open(opened, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                var result = engine.Execute(T9Boost.Core.Cleaning.CleaningCatalog.Find("user.temp")!, false, T9Boost.Core.Common.PauseGate.AlwaysOpen, default);
                Assert.Equal((1L, 3L), (result.Removed, result.Skipped));
            }

            Assert.True(File.Exists(program) && File.Exists(beside) && File.Exists(opened));
            Assert.False(Directory.Exists(Path.GetDirectoryName(loose)));
        }
        finally
        {
            process.Kill();
            process.WaitForExit();
        }
    }

    private sealed class Tomorrow : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow.AddDays(1);
    }

    [Fact]
    public async Task Exclusao_definitiva_recusa_junction_e_arquivo_em_uso()
    {
        var target = _box.Dir("Users", "Teste", "AppData", "Local", "Segredo");
        var file = Sandbox.Write(Path.Combine(target, "dados.zip"));
        Run("cmd.exe", $"/c mklink /J \"{Path.Combine(_box.Downloads, "atalho")}\" \"{target}\"");
        var used = Sandbox.Write(Path.Combine(_box.Downloads, "em uso.zip"));
        using (File.Open(used, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete))
        {
            var report = await Operations().DeleteAsync([Sandbox.Item(Path.Combine(_box.Downloads, "atalho", "dados.zip")), Sandbox.Item(used)],
                _box.Policy, [_box.Downloads], false, null, default);
            Assert.Equal(0, report.Completed);
            Assert.Equal(2, report.Failures.Count);
        }

        Assert.True(File.Exists(file) && File.Exists(used));
    }

    [Fact]
    public async Task Exclusao_definitiva_remove_so_o_nome_escolhido_de_um_hard_link()
    {
        var chosen = Sandbox.Write(Path.Combine(_box.Downloads, "escolhido.zip"));
        var other = Path.Combine(_box.Downloads, "outro nome.zip");
        Assert.True(CreateHardLink(other, chosen));
        File.SetAttributes(chosen, FileAttributes.ReadOnly);

        var report = await Operations().DeleteAsync([Sandbox.Item(chosen)], _box.Policy, [_box.Downloads], false, null, default);

        Assert.Equal(1, report.Completed);
        Assert.False(File.Exists(chosen));
        Assert.True(File.Exists(other));
        File.SetAttributes(other, FileAttributes.Normal);
    }

    [Fact]
    public async Task Analise_nao_atravessa_junction()
    {
        var target = _box.Dir("fora");
        Sandbox.Write(Path.Combine(target, "externo.zip"));
        Sandbox.Write(Path.Combine(_box.Downloads, "interno.zip"));
        Run("cmd.exe", $"/c mklink /J \"{Path.Combine(_box.Downloads, "atalho")}\" \"{target}\"");

        var result = await new OldFileScanner(_box.Policy, _platform).ScanAsync(new() { Roots = [_box.Downloads], CutoffUtc = DateTime.UtcNow.AddMonths(-5) }, null, PauseGate.AlwaysOpen, default);

        Assert.Equal(["interno.zip"], result.Candidates.Select(c => c.Name));
    }

    [Fact]
    public async Task Analise_nao_altera_a_data_de_ultimo_acesso()
    {
        var a = Sandbox.Write(Path.Combine(_box.Downloads, "a.zip"), new string('x', 2 << 20));
        var b = Sandbox.Write(Path.Combine(_box.Downloads, "b.zip"), new string('x', 2 << 20));
        var before = File.GetLastAccessTimeUtc(a);

        var duplicates = await new DuplicateFinder(_box.Policy, _platform).FindAsync([_box.Downloads], 1 << 20, null, PauseGate.AlwaysOpen, default);

        Assert.Single(duplicates.Groups);
        Assert.Equal(before, File.GetLastAccessTimeUtc(a));
        Assert.Equal(before, File.GetLastAccessTimeUtc(b), TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task Hard_links_nao_sao_duplicatas_nem_contam_espaco_duas_vezes()
    {
        var original = Sandbox.Write(Path.Combine(_box.Downloads, "original.iso"), new string('x', 5 << 20));
        Assert.True(CreateHardLink(Path.Combine(_box.Downloads, "outro nome.iso"), original));

        var duplicates = await new DuplicateFinder(_box.Policy, _platform).FindAsync([_box.Downloads], 1 << 20, null, PauseGate.AlwaysOpen, default);
        var storage = await new StorageScanner(_platform, _box.Locations).ScanAsync(_box.Downloads, null, PauseGate.AlwaysOpen, default);

        Assert.Empty(duplicates.Groups);
        Assert.Equal(1, duplicates.HardLinksIgnored);
        Assert.Equal(2, _platform.GetIdentity(original)!.Value.LinkCount);
        Assert.InRange(storage.Root.Size, 5 << 20, (5 << 20) + 8192);
        Assert.Equal(5 << 20, storage.HardLinkedBytesIgnored);
    }

    [Fact]
    public async Task Caminho_com_mais_de_260_caracteres_vai_e_volta()
    {
        var folder = _box.Downloads;
        while (folder.Length < 320) folder = Path.Combine(folder, new string('p', 40));
        var file = Sandbox.Write(Path.Combine(folder, "relatorio longo.zip"), "conteúdo longo");
        var service = Operations();

        var moved = await _box.QuarantineAsync(service, file);
        Assert.Equal(1, moved.Completed);
        Assert.False(File.Exists(file));

        var restored = await service.RestoreAsync(_box.Journal.Items(OperationKind.Quarantine, ItemState.Completed), ConflictPolicy.Skip, false, null, default);
        Assert.Equal(1, restored.Completed);
        Assert.Equal("conteúdo longo", File.ReadAllText(file));
    }

    [Fact]
    public async Task Arquivo_aberto_por_outro_programa_permanece_no_lugar()
    {
        var file = Sandbox.Write(Path.Combine(_box.Downloads, "em uso.zip"));
        using (File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var report = await _box.QuarantineAsync(Operations(), file);
            Assert.Equal(0, report.Completed);
            Assert.Equal(MoveStatus.Locked, Assert.Single(report.Failures).Status);
        }

        Assert.True(File.Exists(file));
    }

    [Fact]
    public async Task Arquivo_sem_permissao_e_informado_e_permanece()
    {
        var file = Sandbox.Write(Path.Combine(_box.Downloads, "negado.zip"));
        var info = new FileInfo(file);
        var user = WindowsIdentity.GetCurrent().User!;
        var rule = new FileSystemAccessRule(user, FileSystemRights.Delete | FileSystemRights.ReadData | FileSystemRights.WriteAttributes, AccessControlType.Deny);
        var folderRule = new FileSystemAccessRule(user, FileSystemRights.DeleteSubdirectoriesAndFiles, AccessControlType.Deny);
        var folder = new DirectoryInfo(_box.Downloads);
        Change(info, folder, add: true);
        try
        {
            var report = await _box.QuarantineAsync(Operations(), file);
            Assert.Equal(0, report.Completed);
            Assert.Single(report.Failures);
            Assert.True(File.Exists(file));
        }
        finally
        {
            Change(info, folder, add: false);
        }

        void Change(FileInfo f, DirectoryInfo d, bool add)
        {
            var fs = f.GetAccessControl();
            var ds = d.GetAccessControl();
            if (add) (fs, ds).Apply(rule, folderRule, AccessControlModification.Add);
            else (fs, ds).Apply(rule, folderRule, AccessControlModification.Remove);
            f.SetAccessControl(fs);
            d.SetAccessControl(ds);
        }
    }

    [Fact]
    public void Pasta_da_quarentena_so_da_acesso_ao_usuario_sistema_e_administradores()
    {
        _platform.CreatePrivateDirectory(_box.Quarantine);
        var security = new DirectoryInfo(_box.Quarantine).GetAccessControl();
        var allowed = security.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().Select(r => r.IdentityReference.Value).ToHashSet();
        Assert.True(security.AreAccessRulesProtected);
        Assert.Equal(new[] { "S-1-5-18", "S-1-5-32-544", WindowsIdentity.GetCurrent().User!.Value }.ToHashSet(), allowed);
    }

    [WindowsFact(NeedsSecondVolume = true)]
    public async Task Entre_discos_reais_a_copia_e_verificada_e_preserva_metadados()
    {
        var other = SecondVolume.Find()!;
        var quarantine = Path.Combine(other, "t9t-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var content = RandomNumberGenerator.GetBytes(5_000_000);
            var file = Path.Combine(_box.Downloads, "grande.zip");
            File.WriteAllBytes(file, content);
            File.WriteAllText(file + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3");
            Sandbox.Age(file, Sandbox.Old);
            var (created, modified) = (File.GetCreationTimeUtc(file), File.GetLastWriteTimeUtc(file));
            File.SetAttributes(file, FileAttributes.ReadOnly);
            Assert.False(_platform.AreOnSameVolume(file, quarantine));

            var service = Operations();
            var moved = await service.QuarantineAsync([Sandbox.Item(file)], _box.Policy, [_box.Profile], quarantine, 30, 0, false, null, default);
            Assert.Equal(1, moved.Completed);
            Assert.Equal(content.Length, moved.FreedBytes);
            Assert.False(File.Exists(file));

            var item = Assert.Single(_box.Journal.Items(OperationKind.Quarantine, ItemState.Completed));
            Assert.Equal(Convert.ToHexString(SHA256.HashData(content)), item.Sha256, ignoreCase: true);
            var restored = await service.RestoreAsync([item], ConflictPolicy.Skip, false, null, default);
            Assert.Equal(1, restored.Completed);
            Assert.Equal(content, File.ReadAllBytes(file));
            Assert.Equal("[ZoneTransfer]\r\nZoneId=3", File.ReadAllText(file + ":Zone.Identifier"));
            Assert.Equal(created, File.GetCreationTimeUtc(file));
            Assert.Equal(modified, File.GetLastWriteTimeUtc(file));
            Assert.True(File.GetAttributes(file).HasFlag(FileAttributes.ReadOnly));
        }
        finally
        {
            if (Directory.Exists(quarantine)) Directory.Delete(quarantine, true);
        }
    }

    /// <summary>Usa um disco virtual pequeno, criado pelo pipeline, para esgotar o espaço de verdade.</summary>
    [WindowsFact(NeedsSmallVolume = true)]
    public async Task Disco_de_destino_cheio_nao_perde_o_original()
    {
        var small = Environment.GetEnvironmentVariable("T9BOOST_SMALL_VOLUME")!;
        var quarantine = Path.Combine(small, "quarentena");
        var file = Path.Combine(_box.Downloads, "maior que o disco.zip");
        var content = RandomNumberGenerator.GetBytes(80 << 20);
        File.WriteAllBytes(file, content);
        Sandbox.Age(file, Sandbox.Old);

        var checkedFirst = await Operations().QuarantineAsync([Sandbox.Item(file)], _box.Policy, [_box.Profile], quarantine, 30, 0, false, null, default);
        Assert.Equal(MoveStatus.NotEnoughSpace, Assert.Single(checkedFirst.Failures).Status);

        // Mesmo que o espaço acabe no meio da cópia, depois da conferência inicial.
        var optimistic = new OptimisticPlatform();
        var service = new FileOperationService(_box.Journal, new SafeFileMover(optimistic) { ReservedSpace = 0 }, optimistic);
        var filled = await service.QuarantineAsync([Sandbox.Item(file)], _box.Policy, [_box.Profile], quarantine, 30, 0, false, null, default);
        Assert.Equal(MoveStatus.NotEnoughSpace, Assert.Single(filled.Failures).Status);
        Assert.Equal(content, File.ReadAllBytes(file));
        Assert.Empty(Directory.GetFiles(quarantine, "*" + SafeFileMover.PartialSuffix, SearchOption.AllDirectories));
    }

    private FileOperationService Operations() => _box.Operations(_platform);

    private static void Run(string file, string arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(file, arguments) { UseShellExecute = false, CreateNoWindow = true })!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, EntryPoint = "CreateHardLinkW")]
    private static extern bool CreateHardLinkNative(string name, string existing, nint reserved);

    private static bool CreateHardLink(string name, string existing) => CreateHardLinkNative(name, existing, 0);
}

internal static class SecurityExtensions
{
    public static void Apply(this (FileSecurity File, DirectorySecurity Directory) security, FileSystemAccessRule file, FileSystemAccessRule directory, AccessControlModification modification)
    {
        security.File.ModifyAccessRule(modification, file, out _);
        security.Directory.ModifyAccessRule(modification, directory, out _);
    }
}

/// <summary>Plataforma real que sempre informa espaço de sobra, para que a falha aconteça durante a gravação.</summary>
internal sealed class OptimisticPlatform : IFilePlatform
{
    private readonly WindowsFilePlatform _real = new();
    public string? ResolveFinalPath(string path) => _real.ResolveFinalPath(path);
    public FileIdentity? GetIdentity(string path) => _real.GetIdentity(path);
    public bool AreOnSameVolume(string path, string otherPath) => _real.AreOnSameVolume(path, otherPath);
    public long GetAvailableSpace(string path) => long.MaxValue / 2;
    public void CopyAlternateStreams(string source, string destination) => _real.CopyAlternateStreams(source, destination);
    public void CreatePrivateDirectory(string path) => _real.CreatePrivateDirectory(path);
    public IDisposable BeginBackgroundWork() => _real.BeginBackgroundWork();
}

internal static class SecondVolume
{
    public static string? Find() => HardwareProbe.Volumes().FirstOrDefault(v => v.FileSystem == "NTFS" && v.Free > 1L << 30
        && !string.Equals(v.Root, Path.GetPathRoot(AppContext.BaseDirectory), StringComparison.OrdinalIgnoreCase))?.Root;
}

/// <summary>Teste ignorado, com o motivo no relatório, quando a máquina não tem o recurso necessário.</summary>
public sealed class WindowsFactAttribute : FactAttribute
{
    public bool NeedsSecondVolume
    {
        get => false;
        set => Skip = value && SecondVolume.Find() is null ? "Exige um segundo volume NTFS." : Skip;
    }

    public bool NeedsSmallVolume
    {
        get => false;
        set => Skip = value && Environment.GetEnvironmentVariable("T9BOOST_SMALL_VOLUME") is not { Length: > 0 } ? "Exige T9BOOST_SMALL_VOLUME, um disco descartável de até 64 MB." : Skip;
    }

    public string? NeedsElevatedHelper
    {
        get => null;
        set => Skip = ElevatedTests.HelperDirectory is null ? value : Skip;
    }
}
