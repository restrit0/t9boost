using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32;
using T9Boost.Core.Common;
using T9Boost.Core.Performance;
using T9Boost.Windows.Glass;

namespace T9Boost.Windows;

/// <summary>
/// Instala e remove o driver de leitura do processador. As mudanças só acontecem no processo administrativo, que não recebe endereço,
/// caminho nem versão: tudo vem de <see cref="CpuDriver"/>.
/// </summary>
public static class CpuDriverInstaller
{
    private const string InstalledKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO";
    private const string ParentKey = @"SOFTWARE\T9Boost", OwnKey = ParentKey + @"\PawnIO", VersionName = "Versao";
    private const int Success = 0, AlreadyExists = 183, RestartRequired = 3010;

    /// <summary>Lida do Windows a cada consulta. A biblioteca de sensores só procura o driver uma vez por processo.</summary>
    public static CpuDriverStatus Status => CpuDriver.Classify(Read(InstalledKey, "DisplayVersion"));

    /// <summary>O driver presente é o que o T9Boost instalou. Se outro programa o atualizou, deixa de ser nosso.</summary>
    public static bool IsOurs => Read(OwnKey, VersionName) is { } ours && Read(InstalledKey, "DisplayVersion") == ours;

    private static string InstalledDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), CpuDriver.Name);

    public static async Task InstallAsync(HttpClient http, IProgress<string>? progress, CancellationToken cancellation)
    {
        switch (Status)
        {
            case CpuDriverStatus.Ready: return;
            case CpuDriverStatus.Outdated: throw new InvalidOperationException("Há uma versão antiga do PawnIO, instalada por outro programa. Atualize por ele ou remova o PawnIO em Aplicativos instalados.");
        }

        var folder = CreateProtectedDirectory();
        try
        {
            progress?.Report("Baixando o leitor de temperatura do endereço oficial...");
            var setup = Path.Combine(folder.FullName, "PawnIO_setup.exe");
            await new GlassFiles(http).DownloadAsync(CpuDriver.Address, CpuDriver.Sha256, setup, CpuDriver.MaximumSize, cancellation).ConfigureAwait(false);
            if (!Signature.IsValid(setup, CpuDriver.Signer)) throw new InvalidOperationException("A assinatura digital do PawnIO não foi reconhecida. Nada foi instalado.");
            progress?.Report("Instalando o leitor de temperatura...");
            // Registrado antes: uma interrupção nunca deixa um driver sem dono conhecido.
            using (var key = Registry.LocalMachine.CreateSubKey(OwnKey)) key.SetValue(VersionName, CpuDriver.Version + ".0");
            var code = Run(setup, "-install -silent");
            if (code is not (Success or AlreadyExists or RestartRequired) || !WaitFor(() => Status == CpuDriverStatus.Ready))
                throw new InvalidOperationException($"O Windows não aceitou o driver (código {code}). Nada mudou.");
            if (code == RestartRequired) throw new InvalidOperationException("O driver foi instalado. Reinicie o PC para a temperatura aparecer.");
        }
        finally
        {
            if (Status == CpuDriverStatus.Missing) Disown();
            folder.Delete(recursive: true);
        }
    }

    /// <summary>Remove somente o que o T9Boost instalou, pelo desinstalador oficial.</summary>
    public static void Remove()
    {
        if (!IsOurs)
        {
            Disown();
            return;
        }

        var uninstaller = Path.Combine(InstalledDirectory, "uninstall.exe");
        if (!Signature.IsValid(uninstaller, CpuDriver.Signer)) throw new InvalidOperationException("O desinstalador do PawnIO não foi reconhecido. Remova o PawnIO em Aplicativos instalados.");
        var code = Run(uninstaller, "-uninstall -silent");
        var removed = WaitFor(() => Status == CpuDriverStatus.Missing);
        if (removed) Disown();
        if (!removed) throw new InvalidOperationException($"O driver não foi removido (código {code}). Feche outros programas de temperatura e tente de novo.");
        if (code is not (Success or RestartRequired)) throw new InvalidOperationException($"O driver foi removido, mas sobraram arquivos em {InstalledDirectory} (código {code}).");
    }

    private static void Disown()
    {
        Registry.LocalMachine.DeleteSubKeyTree(OwnKey, throwOnMissingSubKey: false);
        using (var parent = Registry.LocalMachine.OpenSubKey(ParentKey))
            if (parent is null or not { SubKeyCount: 0, ValueCount: 0 }) return;
        Registry.LocalMachine.DeleteSubKey(ParentKey, throwOnMissingSubKey: false);
    }

    /// <summary>Só administradores escrevem aqui: nenhum programa comum pode trocar o arquivo entre a conferência e a execução.</summary>
    private static DirectoryInfo CreateProtectedDirectory()
    {
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        foreach (var identity in new[] { WellKnownSidType.BuiltinAdministratorsSid, WellKnownSidType.LocalSystemSid })
            security.AddAccessRule(new(new SecurityIdentifier(identity, null), FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        security.SetOwner(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null));
        return security.CreateDirectory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp", "T9Boost-" + Guid.NewGuid().ToString("N")));
    }

    private static int Run(string file, string arguments)
    {
        // A pasta de trabalho fica em uso pelo processo: se fosse a do driver, o desinstalador não conseguiria apagá-la.
        using var process = Process.Start(new ProcessStartInfo(file, arguments) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Environment.SystemDirectory })!;
        // Nunca encerrado à força: interromper a instalação de um driver no meio é pior do que esperar.
        process.WaitForExit();
        return process.ExitCode;
    }

    private static bool WaitFor(Func<bool> condition)
    {
        for (var i = 0; i < 60; i++)
        {
            if (condition()) return true;
            Thread.Sleep(500);
        }

        return false;
    }

    private static string? Read(string path, string name)
    {
        using var key = Registry.LocalMachine.OpenSubKey(path);
        return key?.GetValue(name) as string;
    }
}
