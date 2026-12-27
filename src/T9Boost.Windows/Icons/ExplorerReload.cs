using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using T9Boost.Core.Common;
using T9Boost.Windows.Glass;

namespace T9Boost.Windows.Icons;

/// <summary>
/// Recarrega a barra e as pastas, como o "Reiniciar" do Gerenciador de Tarefas. O Explorador guarda os desenhos em memória e em disco, e não há
/// aviso do Windows que o faça pedir de novo os das pastas. Só acontece logo depois de um clique do usuário, e nunca durante um jogo ou uma cópia.
/// </summary>
public static partial class ExplorerReload
{
    /// <summary>Há arquivos sendo copiados, movidos ou apagados pelo Explorador agora?</summary>
    public static bool IsCopying => FindWindow("OperationStatusWindow", null) is not 0 and var window && IsWindowVisible(window) != 0;

    /// <param name="reopen">Abre de novo as pastas que estavam abertas. Falso no desinstalador, que é administrativo.</param>
    /// <returns>Falso quando o Explorador não voltou sozinho e precisou ser aberto.</returns>
    public static async Task<bool> RunAsync(bool reopen = true)
    {
        if (IsCopying) throw new InvalidOperationException("O Explorador está copiando arquivos. Espere terminar e tente de novo.");
        if (WindowsInterface.ExplorerProcess is not { } id) return false;
        var folders = reopen ? OpenFolders() : [];
        try
        {
            using var explorer = Process.GetProcessById(id);
            // Código 1, como o Gerenciador de Tarefas: um código de falha seria lido como travamento, e o Windows Glass se desligaria.
            // O próprio Windows abre outro em seguida, com as permissões do usuário.
            if (TerminateProcess(explorer.SafeHandle, 1) == 0) throw new Win32Exception();
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await explorer.WaitForExitAsync(limit.Token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception or OperationCanceledException)
        {
            LocalLog.Error("O Explorador não fechou.", e);
            return false;
        }

        await ForgetIconsAsync().ConfigureAwait(false);
        var alone = await BackAsync(TimeSpan.FromSeconds(12)).ConfigureAwait(false);
        if (!alone && reopen)
        {
            using (Process.Start(new ProcessStartInfo("explorer.exe") { UseShellExecute = true })) { }
            await BackAsync(TimeSpan.FromSeconds(12)).ConfigureAwait(false);
        }

        if (folders.Count > 0) await Task.Delay(1500).ConfigureAwait(false);
        foreach (var folder in folders)
            using (Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true })) { }
        return alone;

        static async Task<bool> BackAsync(TimeSpan limit)
        {
            var clock = Stopwatch.StartNew();
            while (clock.Elapsed < limit)
            {
                if (WindowsInterface.ExplorerProcess is not null && FindWindow("Shell_TrayWnd", null) != 0) return true;
                await Task.Delay(200).ConfigureAwait(false);
            }

            return false;
        }
    }

    /// <summary>Só a memória de ícones, que o Windows refaz sozinho. As miniaturas de fotos e vídeos ficam.</summary>
    private static async Task ForgetIconsAsync()
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Windows", "Explorer");
        for (var i = 0; i < 15; i++)
        {
            var left = 0;
            foreach (var file in Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "iconcache_*.db") : [])
            {
                try
                {
                    File.Delete(file);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    left++;
                }
            }

            if (left == 0) return;
            await Task.Delay(60).ConfigureAwait(false);
        }

        LocalLog.Error("Parte da memória de ícones do Windows ficou em uso.");
    }

    private static List<string> OpenFolders()
    {
        var found = new List<string>();
        try
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
            foreach (var window in shell.Windows())
                if (window is not null && Uri.TryCreate((string?)window.LocationURL, UriKind.Absolute, out Uri? address) && address.IsFile && Directory.Exists(address.LocalPath)) found.Add(address.LocalPath.TrimEnd('\\') + (address.LocalPath.Length <= 3 ? "\\" : ""));
        }
        catch (Exception e) when (e is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException or InvalidCastException)
        {
            LocalLog.Error("Pastas abertas.", e);
        }

        return [.. found.Where(f => !f.Contains('"', StringComparison.Ordinal)).Distinct(StringComparer.OrdinalIgnoreCase).Take(10)];
    }

    [LibraryImport("user32.dll", EntryPoint = "FindWindowW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint FindWindow(string type, string? title);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial int TerminateProcess(Microsoft.Win32.SafeHandles.SafeProcessHandle process, uint code);

    [LibraryImport("user32.dll")]
    private static partial int IsWindowVisible(nint window);
}
