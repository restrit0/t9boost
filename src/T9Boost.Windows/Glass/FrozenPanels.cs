using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using T9Boost.Core.Common;
using T9Boost.Core.Glass;

namespace T9Boost.Windows.Glass;

/// <summary>
/// O Windows congela painéis fechados, como o do relógio, e um deles pode parar no meio da leitura de uma configuração e segurar o arquivo
/// até ser aberto de novo. Só um painel congelado, da lista do Glass e do usuário atual, é encerrado: ele não tem janela à vista nem dados, e
/// o Windows o abre outra vez quando precisa. O Explorador nunca é tocado aqui.
/// </summary>
internal static unsafe partial class FrozenPanels
{
    private static readonly string[] Names = [.. GlassCatalog.Processes.Where(p => p != "explorer.exe").Select(Path.GetFileNameWithoutExtension).OfType<string>()];

    /// <returns>Verdadeiro quando um painel que segurava o arquivo foi encerrado.</returns>
    public static bool Release(string file)
    {
        var released = false;
        foreach (var id in Holders(file))
        {
            try
            {
                using var process = Process.GetProcessById(id);
                var frozen = IsFrozen(process);
                LocalLog.Info($"Windows Glass: {Path.GetFileName(file)} está em uso por {process.ProcessName}{(frozen ? ", congelado pelo Windows" : "")}.");
                if (!frozen || !IsPanel(process)) continue;
                process.Kill();
                released |= process.WaitForExit(2000);
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception)
            {
                LocalLog.Info($"Windows Glass: o processo {id} não pôde ser conferido: {e.Message}");
            }
        }

        return released;
    }

    private static bool IsPanel(Process process)
    {
        using var current = Process.GetCurrentProcess();
        return Names.Contains(process.ProcessName, StringComparer.OrdinalIgnoreCase) && process.SessionId == current.SessionId
            && process.MainModule?.FileName is { } path && Core.Files.PathGuard.IsInside(path, Environment.GetFolderPath(Environment.SpecialFolder.Windows));
    }

    private static bool IsFrozen(Process process)
    {
        var threads = process.Threads.Cast<ProcessThread>().ToList();
        return threads.Count > 0 && threads.All(t => t is { ThreadState: System.Diagnostics.ThreadState.Wait, WaitReason: ThreadWaitReason.Suspended });
    }

    /// <summary>Quem está com o arquivo aberto, pelo recurso do Windows que os instaladores usam para isso.</summary>
    internal static IReadOnlyList<int> Holders(string file)
    {
        const int keyLength = 33, moreData = 234;
        var key = stackalloc char[keyLength];
        uint session;
        if (RmStartSession(&session, 0, key) != 0) return [];
        try
        {
            fixed (char* name = file)
            {
                var names = name;
                if (RmRegisterResources(session, 1, &names, 0, null, 0, null) != 0) return [];
            }

            for (uint capacity = 8; capacity <= 128; capacity *= 2)
            {
                var found = new ProcessInfo[capacity];
                uint needed, count = capacity, reasons;
                int result;
                fixed (ProcessInfo* list = found) result = RmGetList(session, &needed, &count, list, &reasons);
                if (result == 0) return [.. found.Take((int)count).Select(p => p.Id)];
                if (result != moreData) return [];
            }

            return [];
        }
        finally
        {
            _ = RmEndSession(session);
        }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct ProcessInfo
    {
        public int Id;
        public long Started;
        public fixed char Name[256];
        public fixed char Service[64];
        public int Kind;
        public uint Status, Session;
        public int Restartable;
    }

    [LibraryImport("rstrtmgr.dll")]
    private static partial int RmStartSession(uint* session, uint flags, char* key);

    [LibraryImport("rstrtmgr.dll")]
    private static partial int RmRegisterResources(uint session, uint files, char** names, uint applications, void* processes, uint services, void* serviceNames);

    [LibraryImport("rstrtmgr.dll")]
    private static partial int RmGetList(uint session, uint* needed, uint* count, ProcessInfo* list, uint* reasons);

    [LibraryImport("rstrtmgr.dll")]
    private static partial int RmEndSession(uint session);
}
