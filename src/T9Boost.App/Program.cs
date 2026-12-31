using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using T9Boost.App.Services;
using T9Boost.Core.Common;
using T9Boost.Core.Updates;
using T9Boost.Windows;

namespace T9Boost.App;

/// <summary>
/// Entrada do aplicativo. Decide antes de carregar a interface: instância única, inicialização com o Windows
/// e retorno à versão anterior quando uma atualização não consegue abrir.
/// </summary>
public static partial class Program
{
    private const string MutexName = "T9Boost";
    private const string ShowEventName = "T9Boost.Abrir";
    private const string QuitEventName = "T9Boost.Encerrar";

    [STAThread]
    public static int Main(string[] args)
    {
        // A interface é sempre em português: números e datas seguem o mesmo idioma, qualquer que seja a região do Windows.
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = Format.Culture;
        if (args is ["--ativar-inicializacao"])
        {
            Shell.StartsWithWindows = true;
            return 0;
        }

        if (args is ["--desativar-inicializacao"])
        {
            Shell.StartsWithWindows = false;
            return 0;
        }

        if (args is ["--encerrar"])
        {
            // Usado pelo instalador: pede à instância aberta que feche da forma normal.
            foreach (var name in new[] { QuitEventName, GlassCommands.QuitEventName })
                if (EventWaitHandle.TryOpenExisting(name, out var running))
                    using (running) running.Set();
            return 0;
        }

        if (args is [Windows.Glass.WindowsInterface.RunArgument]) return GlassCommands.Run(remove: false);
        if (args is ["--remover-glass"]) return GlassCommands.Run(remove: true);
        if (args is ["--permitir-leitor"])
        {
            // Do instalador, já autorizado: quem lê a temperatura do processador não autoriza de novo a cada atualização ou vez que liga o PC.
            LocalLog.Initialize(AppPaths.Default.LogDirectory);
            try
            {
                return ElevatedRunner.IsAdministrator && Services.CpuTemperatureSetup.AllowFromInstaller(AppPaths.Default, Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory)) ? 0 : 1;
            }
            catch (Exception e) when (SensorTask.IsExpected(e) || e is Microsoft.Data.Sqlite.SqliteException)
            {
                LocalLog.Error("Autorização do leitor na instalação.", e);
                return 1;
            }
        }

        if (args is ["--remover-tarefa-leitor"])
        {
            // Também do desinstalador: a permissão permanente nunca sobrevive ao T9Boost.
            try
            {
                SensorTask.Remove();
                return 0;
            }
            catch (Exception e) when (SensorTask.IsExpected(e))
            {
                return 1;
            }
        }

        if (args is ["--restaurar-icones"])
        {
            // Do desinstalador: os ícones do Windows não podem apontar para arquivos de um programa que saiu.
            try
            {
                if (AppServices.CreateIcons(AppPaths.Default, new(new Core.Persistence.Database(AppPaths.Default.DatabaseFile))).Restore()) T9Boost.Windows.Icons.ExplorerReload.RunAsync(reopen: false).GetAwaiter().GetResult();
                return 0;
            }
            catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
            {
                return 1;
            }
        }

        if (args is ["--restaurar-cursor"])
        {
            // Do desinstalador: o ponteiro não pode apontar para arquivos de um programa que saiu.
            try
            {
                AppServices.CreateCursors(AppPaths.Default, new(new Core.Persistence.Database(AppPaths.Default.DatabaseFile))).Restore();
                return 0;
            }
            catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
            {
                return 1;
            }
        }

        if (args is ["--restaurar-energia"])
        {
            // Também do desinstalador: o plano criado pelo CPU Boost não fica para trás.
            try
            {
                var database = new Core.Persistence.Database(AppPaths.Default.DatabaseFile);
                var manager = new Core.CpuBoost.PowerProfileManager(new WindowsPowerSchemes(), new(database), new(database), _ => Task.FromResult<double?>(null));
                manager.RestoreAsync().GetAwaiter().GetResult();
                return 0;
            }
            catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
            {
                return 1;
            }
        }

        if (args is ["--restaurar-gpu"])
        {
            // Do desinstalador: sem o T9Boost, ninguém ajustaria nem devolveria o limite de FPS do CS2.
            try
            {
                GpuBoostService.RestoreForUninstall(AppPaths.Default);
                return 0;
            }
            catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
            {
                return 1;
            }
        }

        if (args is ["--autoteste-leitor", var folder, var part]) return SensorSelfTest.Run(folder, part);
        if (args is ["--remover-driver"])
        {
            // Usado pelo desinstalador, que já é administrador e já perguntou.
            try
            {
                CpuDriverInstaller.Remove();
                return 0;
            }
            catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException or System.Security.SecurityException or System.ComponentModel.Win32Exception)
            {
                return 1;
            }
        }

        if (args is ["--autoteste-icones", var shown]) return SelfTest.WriteShownIcons(shown);
        if (args is ["--autoteste-glass", var results, var stage]) return GlassSelfTest.Run(results, stage);

        using var mutex = new Mutex(initiallyOwned: true, MutexName, out var first);
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        if (!first)
        {
            show.Set();
            return 0;
        }

        using var quit = new EventWaitHandle(false, EventResetMode.AutoReset, QuitEventName);
        var paths = AppPaths.Default;
        LocalLog.Initialize(paths.LogDirectory);
        LocalLog.Info($"T9Boost {AppServices.Version} iniciado.");
        try
        {
            if (new UpdateMarker(paths.UpdatesDirectory).RegisterStart(AppServices.Version) is { } broken && OfferRollback(paths, broken)) return 0;
            using var services = new AppServices(paths);
            var (tests, group) = args switch
            {
                ["--autoteste", var all] => (all, null),
                ["--autoteste", var some, var one] => (some, one),
                ["--autoteste-menu", var menu] => (menu, "menu"),
                _ => ((string?)null, (string?)null),
            };
            var app = new App(services, show, quit, startHidden: args is ["--bandeja" or "--segundo-plano"], startedByWindows: args is ["--bandeja"], selfTest: tests) { SelfTestGroup = group };
            app.InitializeComponent();
            return app.Run();
        }
        catch (Exception e)
        {
            LocalLog.Error("Falha ao abrir.", e);
            if (args is not ["--autoteste" or "--autoteste-menu", ..]) MessageBox(0, $"O T9Boost não conseguiu abrir.\n\n{e.Message}\n\nO registro está em {paths.LogDirectory}.", "T9Boost", 0x10);
            return 1;
        }
        finally
        {
            mutex.ReleaseMutex();
        }
    }

    private static bool OfferRollback(AppPaths paths, PendingUpdate broken)
    {
        LocalLog.Error($"A versão {broken.To} não abriu nas últimas tentativas.");
        const int yes = 6;
        if (MessageBox(0, $"A versão {broken.To} não conseguiu abrir nas últimas tentativas.\n\nDeseja voltar para a versão {broken.From}? Suas configurações e a quarentena serão mantidas.", "T9Boost", 0x34) != yes)
        {
            new UpdateMarker(paths.UpdatesDirectory).Clear();
            return false;
        }

        using var http = UpdateService.CreateHttpClient(AppServices.Version);
        var updates = new UpdateService(http, new AttestationVerifier(TrustedRoot.LoadEmbedded()), paths.UpdatesDirectory, AppServices.Version);
        using var previous = SemVersion.TryParse(broken.From, out var version) ? updates.OpenCached(version) : null;
        new UpdateMarker(paths.UpdatesDirectory).Clear();
        if (previous is null)
        {
            MessageBox(0, "O instalador da versão anterior não está guardado neste computador. A página de versões do T9Boost será aberta para você baixá-lo.", "T9Boost", 0x40);
            Shell.OpenTool("https://github.com/restrit0/t9boost/releases");
            return true;
        }

        ViewModels.UpdatesViewModel.Launch(previous).Dispose();
        return true;
    }

    [LibraryImport("user32.dll", EntryPoint = "MessageBoxW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int MessageBox(nint owner, string text, string caption, uint type);
}
