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

    /// <param name="folderPreviews">Esquece também as miniaturas, em que o Windows guarda a prévia das pastas com o desenho antigo.</param>
    /// <param name="reopen">Abre de novo as pastas que estavam abertas. Falso no desinstalador, que é administrativo.</param>
    /// <returns>Verdadeiro quando a barra de tarefas voltou.</returns>
    public static async Task<bool> RunAsync(bool folderPreviews, bool reopen = true)
    {
        if (IsCopying) throw new InvalidOperationException("O Explorador está copiando arquivos. Espere terminar e tente de novo.");
        if (WindowsInterface.ExplorerProcess is not { } shell) return false;
        var folders = reopen ? OpenFolders() : [];
        var clock = Stopwatch.StartNew();
        try
        {
            // As pastas podem estar em outro processo, com a mesma memória de ícones. O da barra sai por último.
            foreach (var process in Process.GetProcessesByName("explorer").OrderBy(p => p.Id == shell))
                using (process)
                    if (process.SessionId == Session) await EndAsync(process).ConfigureAwait(false);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception or OperationCanceledException)
        {
            LocalLog.Error("O Explorador não fechou.", e);
        }

        await ForgetAsync(folderPreviews).ConfigureAwait(false);
        var back = await BackAsync(shell, TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        var alone = back;
        if (!back)
        {
            using (Process.Start(new ProcessStartInfo("explorer.exe") { UseShellExecute = true })) { }
            back = await BackAsync(shell, TimeSpan.FromSeconds(15)).ConfigureAwait(false);
        }

        LocalLog.Info($"Explorador recarregado em {clock.Elapsed.TotalSeconds:0.0} s, reaberto {(alone ? "pelo Windows" : "pelo T9Boost")}; barra {(back ? "de volta" : "ausente")}.");
        if (folders.Count > 0) await Task.Delay(1500).ConfigureAwait(false);
        foreach (var folder in folders.Except(folders.Count > 0 ? OpenFolders() : [], StringComparer.OrdinalIgnoreCase))
            using (Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true })) { }
        return back;

        static async Task<bool> BackAsync(int old, TimeSpan limit)
        {
            var clock = Stopwatch.StartNew();
            while (clock.Elapsed < limit)
            {
                if (WindowsInterface.ExplorerProcess is { } id && id != old && FindWindow("Shell_TrayWnd", null) != 0) return true;
                await Task.Delay(100).ConfigureAwait(false);
            }

            return false;
        }

        static async Task EndAsync(Process process)
        {
            // 0 e 1 significam "saída pedida", e o Windows não abre outro. Um código de falha seria lido como travamento, e o Windows Glass se
            // desligaria. Com 2, o próprio Windows reabre a barra, com as permissões do usuário, mesmo que o T9Boost feche neste instante.
            if (TerminateProcess(process.SafeHandle, 2) == 0) throw new Win32Exception();
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
        }
    }

    private static readonly int Session = CurrentSession();

    private static int CurrentSession()
    {
        using var current = Process.GetCurrentProcess();
        return current.SessionId;
    }

    /// <summary>A memória de ícones e de miniaturas, que o Windows refaz sozinho conforme mostra os arquivos.</summary>
    private static async Task ForgetAsync(bool folderPreviews)
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Windows", "Explorer");
        var left = new List<string>();
        for (var i = 0; i < 15; i++)
        {
            left.Clear();
            foreach (var file in Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "iconcache_*.db").Concat(folderPreviews ? Directory.EnumerateFiles(folder, "thumbcache_*.db") : []).ToList() : [])
            {
                try
                {
                    File.Delete(file);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    left.Add(Path.GetFileName(file));
                }
            }

            if (left.Count == 0) return;
            await Task.Delay(60).ConfigureAwait(false);
        }

        LocalLog.Error("Memória de ícones do Windows em uso: " + string.Join(", ", left));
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
