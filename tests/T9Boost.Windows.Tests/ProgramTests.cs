using Microsoft.Win32;
using T9Boost.Core.Persistence;
using T9Boost.Core.Programs;
using T9Boost.Core.Recovery;

namespace T9Boost.Windows.Tests;

/// <summary>Usa somente chaves descartáveis criadas pelo próprio teste, no registro do usuário.</summary>
public class ProgramTests
{
    private const string Uninstall = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\";

    [Fact]
    public void RealProgramsAreReadWithoutComponents()
    {
        var programs = InstalledPrograms.Read();
        Assert.NotEmpty(programs);
        Assert.All(programs, p => Assert.NotEmpty(p.Name));
        Assert.All(programs, p => Assert.NotNull(InstalledPrograms.Find(p.Id)));
        Assert.DoesNotContain(programs, p => p.Location is { } l && l.Equals(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task LaunchRecordsAreDecodedAndDated()
    {
        Assert.Equal("Microsoft.Windows.Explorer", InstalledPrograms.Decode("Zvpebfbsg.Jvaqbjf.Rkcybere"));
        Assert.All(await InstalledPrograms.LaunchesAsync(), l => Assert.InRange(l.LastUtc, new DateTime(2006, 1, 1), DateTime.UtcNow.AddDays(1)));
    }

    private static InstalledProgram Register(string name, string uninstaller)
    {
        using var key = Registry.CurrentUser.CreateSubKey(Uninstall + name);
        key.SetValue("DisplayName", name);
        key.SetValue("UninstallString", uninstaller);
        key.SetValue("EstimatedSize", 2048, RegistryValueKind.DWord);
        return InstalledPrograms.Read().Single(p => p.Name == name);
    }

    [Fact]
    public async Task OfficialUninstallerIsRunAndTheResultIsVerified()
    {
        var name = "T9Boost Teste " + Guid.NewGuid().ToString("N");
        var reg = Path.Combine(Environment.SystemDirectory, "reg.exe");
        try
        {
            var program = Register(name, $"\"{reg}\" delete \"HKCU\\{Uninstall}{name}\" /f");
            Assert.Equal(2 << 20, program.Size);
            Assert.True((await InstalledPrograms.UninstallAsync(program, default)).Removed);
            Assert.DoesNotContain(InstalledPrograms.Read(), p => p.Name == name);

            // Fechar o desinstalador sem concluir não pode ser informado como sucesso.
            var stubborn = Register(name, $"\"{reg}\" query \"HKCU\\{Uninstall}{name}\"");
            Assert.False((await InstalledPrograms.UninstallAsync(stubborn, default)).Removed);
            var missing = Register(name, @"C:\nao-existe\uninstall.exe");
            Assert.Contains("não foi encontrado", (await InstalledPrograms.UninstallAsync(missing, default)).Message);
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(Uninstall + name, throwOnMissingSubKey: false);
        }
    }

    [Fact]
    public async Task UninstallerThatContinuesInAnotherProcessIsAwaited()
    {
        var name = "T9Boost Teste " + Guid.NewGuid().ToString("N");
        var folder = Directory.CreateTempSubdirectory("t9boost-").FullName;
        try
        {
            // O primeiro processo termina na hora; quem remove é o filho, três segundos depois.
            var script = Path.Combine(folder, "remover.cmd");
            await File.WriteAllTextAsync(script, $"@ping -n 4 127.0.0.1 >nul\r\n@reg delete \"HKCU\\{Uninstall}{name}\" /f >nul\r\n@exit\r\n");
            var cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
            var program = Register(name, $"\"{cmd}\" /c start \"\" /min \"{cmd}\" /c \"{script}\"");
            Assert.True((await InstalledPrograms.UninstallAsync(program, default)).Removed);
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(Uninstall + name, throwOnMissingSubKey: false);
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void StartupIsDisabledAndRestoredExactly()
    {
        const string run = @"Software\Microsoft\Windows\CurrentVersion\Run";
        var name = "T9Boost Teste " + Guid.NewGuid().ToString("N");
        var folder = Directory.CreateTempSubdirectory("t9boost-").FullName;
        using var key = Registry.CurrentUser.CreateSubKey(run);
        try
        {
            var changes = new ChangeStore(new Database(Path.Combine(folder, "teste.db")));
            var manager = new StartupManager(changes);
            key.SetValue(name, @"C:\nao-existe\app.exe");
            Core.Diagnostics.StartupEntry Entry() => SystemProbe.Startup().Single(e => e.Name == name);

            Assert.True(Entry() is { Enabled: true, PerUser: true });
            Assert.True(manager.Disable(Entry()));
            Assert.False(Entry().Enabled);
            Assert.NotNull(key.GetValue(name)); // O registro do programa continua intacto.

            Assert.True(manager.Revert(Assert.Single(changes.Active())));
            Assert.True(Entry().Enabled);
            Assert.Empty(changes.Active());
            using var approved = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run");
            Assert.Null(approved?.GetValue(name)); // Não havia marca antes, então não sobra nenhuma.
            Assert.False(manager.Disable(Entry() with { PerUser = false }));
        }
        finally
        {
            key.DeleteValue(name, throwOnMissingValue: false);
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(folder, recursive: true);
        }
    }
}
