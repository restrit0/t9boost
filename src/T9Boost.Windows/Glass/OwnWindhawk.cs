using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
using T9Boost.Core.Common;
using T9Boost.Core.Glass;

namespace T9Boost.Windows.Glass;

/// <summary>
/// Cópia do Windhawk usada só pelo T9Boost, na pasta de dados dele: sem administrador, sem serviço e sem registro de instalação.
/// O motor é limitado aos processos da interface do Windows; em qualquer outro, inclusive jogos e anticheats, ele não entra.
/// </summary>
internal sealed class OwnWindhawk(string directory, GlassFiles files)
{
    private const string LeftoverPrefix = "remover-";
    private string Staging => Path.Combine(directory, "instalando");

    public string Root => Path.Combine(directory, "Windhawk");
    private string Executable => Path.Combine(Root, "windhawk.exe");
    private static string DataOf(string root) => Path.Combine(root, "AppData", "Engine");
    public IniModuleStore Store => new(DataOf(Root));

    /// <summary>A pasta só recebe este nome depois de completa.</summary>
    public bool IsInstalled => File.Exists(Executable);

    /// <summary>As bibliotecas saíram do compilador, que não existe mais: se faltarem, só reinstalando.</summary>
    public bool IsComplete => IsInstalled && GlassCatalog.Libraries.All(l => File.Exists(Path.Combine(DataOf(Root), "Mods", WindhawkLocator.IsArm64 ? "arm64" : "64", l.Target)));

    public string CompilerPath => Path.Combine(Root, "Compiler");

    public Process? Find()
    {
        foreach (var process in Process.GetProcessesByName("windhawk"))
        {
            if (string.Equals(ProcessProbe.PathOf((uint)process.Id), Executable, StringComparison.OrdinalIgnoreCase)) return process;
            process.Dispose();
        }

        return null;
    }

    public bool IsRunning
    {
        get
        {
            using var process = Find();
            return process is not null;
        }
    }

    public async Task InstallAsync(IProgress<string>? progress, CancellationToken cancellation)
    {
        CleanLeftovers();
        Directory.CreateDirectory(directory);
        if (new DriveInfo(Path.GetPathRoot(Path.GetFullPath(directory))!).AvailableFreeSpace < GlassCatalog.SpaceNeeded)
            throw new GlassException($"São necessários {Format.Bytes(GlassCatalog.SpaceNeeded)} livres durante a instalação. No fim, ficam menos de 50 MB.");
        try
        {
            progress?.Report("Baixando os componentes...");
            var setup = Path.Combine(Staging, "windhawk_setup.exe");
            await files.DownloadAsync(GlassCatalog.SetupAddress, GlassCatalog.SetupSha256, setup, GlassCatalog.SetupSize, cancellation).ConfigureAwait(false);
            if (!Signature.IsValid(setup, GlassCatalog.SetupSigner)) throw new GlassException("A assinatura digital do Windhawk não foi reconhecida. Nada foi instalado.");

            var root = Path.Combine(Staging, "Windhawk");
            Directory.CreateDirectory(root);
            GrantToWindowsInterface(root, FileSystemRights.ReadAndExecute);
            progress?.Report("Instalando componentes necessários...");
            await ExtractAsync(setup, root, cancellation).ConfigureAwait(false);
            if (WindhawkLocator.Read(root) is not { IsPortable: true } extracted || extracted.EngineData != DataOf(root)) throw new GlassException("O Windhawk não foi preparado como esperado. Nada foi alterado.");

            progress?.Report("Baixando os efeitos...");
            await files.PrepareModulesAsync(extracted.EngineData, extracted.CompilerPath, GlassCatalog.Modules, cancellation).ConfigureAwait(false);
            Directory.CreateDirectory(Path.Combine(extracted.EngineData, "ModsWritable"));
            GrantToWindowsInterface(Path.Combine(extracted.EngineData, "ModsWritable"), FileSystemRights.Modify);

            // O compilador e o editor só servem para criar módulos: ocupam quase 800 MB e não são usados.
            Directory.Delete(extracted.CompilerPath, recursive: true);
            Directory.Delete(Path.Combine(root, "UI"), recursive: true);
            IniModuleStore.Save(Path.Combine(root, "AppData", "settings.ini"), new IniDocument().Add("Settings",
                [new("Language", "pt-BR"), new("DisableUpdateCheck", "1"), new("HideTrayIcon", "1"), new("DontAutoShowToolkit", "1"), new("DisableToolkitHotkey", "1"), new("ModTasksDialogDelay", "600000")]));
            IniModuleStore.Save(Path.Combine(extracted.EngineData, "settings.ini"), new IniDocument().Add("Settings", [new("Include", string.Join('|', GlassCatalog.Processes)), new("Exclude", "*")]));
            cancellation.ThrowIfCancellationRequested();
            if (Directory.Exists(Root)) Discard(Root);
            Directory.Move(root, Root);
        }
        finally
        {
            // Depois de um cancelamento, o Windows ainda segura por instantes o instalador que acabou de ser encerrado.
            for (var i = 0; i < 20 && !CleanLeftovers(); i++) await Task.Delay(500, CancellationToken.None).ConfigureAwait(false);
        }
    }

    public void Start()
    {
        if (IsRunning) return;
        using var process = Process.Start(new ProcessStartInfo(Executable, "-tray-only") { UseShellExecute = false, WorkingDirectory = Root })
            ?? throw new GlassException("O Windhawk não iniciou. Suas configurações foram preservadas.");
    }

    /// <summary>Encerra o motor. Ao sair, ele mesmo retira os módulos do Explorador, que continua aberto.</summary>
    public async Task<bool> StopAsync()
    {
        if (!IsInstalled) return true;
        using var running = Find();
        if (running is null) return true;
        using (var request = Process.Start(new ProcessStartInfo(Executable, "-exit -wait -timeout 20000") { UseShellExecute = false, WorkingDirectory = Root }))
            if (request is not null) await WaitAsync(request, TimeSpan.FromSeconds(25)).ConfigureAwait(false);
        if (await WaitAsync(running, TimeSpan.FromSeconds(3)).ConfigureAwait(false))
        {
            await LeftExplorerAsync().ConfigureAwait(false);
            return true;
        }

        // Só o processo do próprio T9Boost. Sem ele, o motor se retira dos processos da mesma forma.
        LocalLog.Error("O Windhawk do T9Boost não respondeu ao pedido de encerramento.");
        running.Kill();
        var ended = await WaitAsync(running, TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        await LeftExplorerAsync().ConfigureAwait(false);
        return ended;
    }

    /// <summary>
    /// O motor sai do Explorador logo depois de encerrar, mas espera a vez se o Explorador acabou de iniciar e ainda está ocupado. A
    /// aparência só está restaurada quando isso termina.
    /// </summary>
    private async Task LeftExplorerAsync()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (clock.Elapsed < TimeSpan.FromSeconds(60))
        {
            if (!WindowsInterface.ExplorerUses(Root))
            {
                if (clock.Elapsed > TimeSpan.FromSeconds(10)) LocalLog.Info($"O motor do Windows Glass levou {clock.Elapsed.TotalSeconds:0} s para sair do Explorador.");
                return;
            }

            await Task.Delay(200).ConfigureAwait(false);
        }

        LocalLog.Error("O motor do Windows Glass encerrou, mas o Explorador ainda não o descarregou.");
    }

    /// <summary>
    /// Os arquivos que a Microsoft fornece para localizar funções do Windows passam de 100 MB e só servem na primeira vez: o que foi
    /// encontrado neles já está guardado em ModsWritable. Numa versão nova do Windows, o motor baixa os dela.
    /// </summary>
    public void DiscardSymbols()
    {
        var symbols = Path.Combine(DataOf(Root), "Symbols");
        if (!Directory.Exists(symbols)) return;
        try
        {
            Directory.Delete(symbols, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Ainda em uso: fica para a próxima vez que o efeito for aplicado.
            LocalLog.Info($"Símbolos do Windows Glass em uso: {e.Message}");
        }
    }

    /// <returns>Falso quando sobrou algum arquivo em uso, que será removido depois.</returns>
    public bool Remove()
    {
        if (Directory.Exists(Root)) Discard(Root);
        return CleanLeftovers();
    }

    /// <summary>Restos de instalações interrompidas e de remoções com arquivos em uso.</summary>
    public bool CleanLeftovers()
    {
        if (!Directory.Exists(directory)) return true;
        var clean = true;
        foreach (var leftover in Directory.GetDirectories(directory, LeftoverPrefix + "*").Append(Staging).Where(Directory.Exists))
        {
            try
            {
                Directory.Delete(leftover, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // O Windows mantém suspensas partes da interface que ainda têm a biblioteca carregada.
                clean = false;
                LocalLog.Info($"Restos do Windows Glass em uso: {e.Message}");
            }
        }

        return clean;
    }

    // Um arquivo em uso não pode ser apagado, mas a pasta dele pode mudar de nome.
    private void Discard(string folder) => Directory.Move(folder, Path.Combine(directory, LeftoverPrefix + Guid.NewGuid().ToString("N")));

    private static async Task ExtractAsync(string setup, string root, CancellationToken cancellation)
    {
        // Parâmetros documentados do instalador: silencioso, portátil e pasta de destino, que precisa ser o último e sem aspas.
        using var process = Process.Start(new ProcessStartInfo(setup, $"/S /PORTABLE /LANG=1033 /D={root}") { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(setup) })
            ?? throw new GlassException("O instalador do Windhawk não iniciou. Nada foi alterado.");
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            timeout.CancelAfter(TimeSpan.FromMinutes(10));
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            if (process.ExitCode != 0) throw new GlassException($"O instalador do Windhawk terminou com o código {process.ExitCode}. Nada foi alterado.");
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            if (!cancellation.IsCancellationRequested) throw new GlassException("O instalador do Windhawk não terminou. Nada foi alterado.");
            throw;
        }
    }

    // O Menu Iniciar e a central de notificações rodam isolados e só leem pastas que os autorizam. Vale apenas para esta pasta.
    private static void GrantToWindowsInterface(string folder, FileSystemRights rights)
    {
        var information = new DirectoryInfo(folder);
        var security = information.GetAccessControl();
        foreach (var sid in new[] { "S-1-15-2-1", "S-1-15-2-2" })
            security.AddAccessRule(new(new SecurityIdentifier(sid), rights, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        information.SetAccessControl(security);
    }

    private static async Task<bool> WaitAsync(Process process, TimeSpan limit)
    {
        using var timeout = new CancellationTokenSource(limit);
        try
        {
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }
}
