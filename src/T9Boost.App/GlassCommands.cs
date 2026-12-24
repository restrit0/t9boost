using T9Boost.App.Services;
using T9Boost.Core.Common;
using T9Boost.Core.Glass;
using T9Boost.Core.Persistence;
using T9Boost.Windows;
using T9Boost.Windows.Glass;

namespace T9Boost.App;

/// <summary>
/// Tarefas curtas e sem janela do Windows Glass: religar o efeito ao entrar no Windows e desfazê-lo na desinstalação.
/// O processo termina assim que o Windows confirma; nada fica aberto.
/// </summary>
internal static class GlassCommands
{
    /// <summary>O instalador espera este nome sumir antes de trocar os arquivos.</summary>
    public const string MutexName = "T9BoostGlass";
    public const string QuitEventName = "T9BoostGlass.Encerrar";

    public static int Run(bool remove)
    {
        using var mutex = new Mutex(initiallyOwned: true, MutexName, out var first);
        if (!first && !remove) return 0;
        using var quit = new EventWaitHandle(false, EventResetMode.AutoReset, QuitEventName);
        using var stop = new CancellationTokenSource();
        var registration = ThreadPool.RegisterWaitForSingleObject(quit, (_, _) => stop.Cancel(), null, Timeout.Infinite, executeOnlyOnce: true);
        var paths = AppPaths.Default;
        LocalLog.Initialize(paths.LogDirectory);
        try
        {
            RunAsync(paths, remove, stop.Token).GetAwaiter().GetResult();
            return 0;
        }
        catch (Exception e)
        {
            if (e is not OperationCanceledException) LocalLog.Error("Windows Glass sem janela.", e);
            return 1;
        }
        finally
        {
            registration.Unregister(null);
            if (first) mutex.ReleaseMutex();
        }
    }

    private static async Task RunAsync(AppPaths paths, bool remove, CancellationToken cancellation)
    {
        var manager = GlassService.CreateManager(paths, new ElevatedRunner(AppContext.BaseDirectory));
        if (remove)
        {
            if (manager.HasOwnComponents || manager.State is not { Host: GlassHostKind.None }) await manager.RemoveAsync(cancellation).ConfigureAwait(false);
            return;
        }

        var settings = new SettingsStore(new Database(paths.DatabaseFile)).Current.Glass;
        // O Explorador pode ainda estar abrindo.
        for (var i = 0; i < 60 && WindowsInterface.ExplorerProcess is null; i++) await Task.Delay(1000, cancellation).ConfigureAwait(false);
        var reading = await manager.ResumeAsync(settings, cancellation).ConfigureAwait(false);
        LocalLog.Info($"Windows Glass ao entrar no Windows: {reading.Condition}.");
    }
}
