using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using T9Boost.Core.Files;

namespace T9Boost.Windows;

/// <summary>
/// Lê a lista "Recentes" que o próprio Windows mantém como atalhos. Usa somente caminho e data; nenhum documento é aberto
/// e nada é gravado. Serve como evidência de que um arquivo foi utilizado.
/// </summary>
public static class RecentFiles
{
    private const int Maximum = 3000;

    public static Task<IReadOnlyDictionary<string, DateTime>> ReadAsync()
    {
        var completion = new TaskCompletionSource<IReadOnlyDictionary<string, DateTime>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                completion.SetResult(Read(Environment.GetFolderPath(Environment.SpecialFolder.Recent)));
            }
            catch (Exception e)
            {
                Core.Common.LocalLog.Error("Lista de arquivos recentes indisponível.", e);
                completion.SetResult(new Dictionary<string, DateTime>());
            }
        }) { IsBackground = true, Name = "T9Boost recentes" };
        thread.SetApartmentState(ApartmentState.STA); // Exigido pelo objeto ShellLink.
        thread.Start();
        return completion.Task;
    }

    internal static Dictionary<string, DateTime> Read(string directory)
    {
        var result = new Dictionary<string, DateTime>(PathGuard.Comparer);
        if (directory.Length == 0 || !Directory.Exists(directory)) return result;
        foreach (var shortcut in new DirectoryInfo(directory).EnumerateFiles("*.lnk").OrderByDescending(f => f.LastWriteTimeUtc).Take(Maximum))
        {
            if (Target(shortcut.FullName) is not { Length: > 0 } target) continue;
            if (!result.TryGetValue(target, out var known) || known < shortcut.LastWriteTimeUtc) result[target] = shortcut.LastWriteTimeUtc;
        }

        return result;
    }

    internal static unsafe string? Target(string shortcut)
    {
        var link = (IShellLinkW)new ShellLink();
        try
        {
            ((IPersistFile)link).Load(shortcut, 0);
            var buffer = new char[4096];
            fixed (char* p = buffer)
            {
                link.GetPath(p, buffer.Length, 0, 4 /* SLGP_RAWPATH */);
                return Environment.ExpandEnvironmentVariables(new string(p));
            }
        }
        catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
        finally
        {
            Marshal.FinalReleaseComObject(link);
        }
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink;

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private unsafe interface IShellLinkW
    {
        void GetPath(char* path, int length, nint data, uint flags);
    }
}
