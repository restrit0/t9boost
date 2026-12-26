using System.Runtime.InteropServices;

namespace T9Boost.Windows;

/// <summary>
/// Devolve ao Windows a memória que o próprio T9Boost não usa mais, depois que uma janela fecha. Só alcança este processo: nenhum outro
/// programa é tocado, e o que ainda está em uso não é descartado.
/// </summary>
public static unsafe partial class OwnMemory
{
    /// <summary>Use da linha da interface, com o programa parado.</summary>
    public static void Release()
    {
        GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers(); // Solta os componentes do Windows que só eram mantidos por objetos descartados.
        CoFreeUnusedLibrariesEx(0, 0);
        const int optimizeResources = 3;
        var options = new OptimizeResources { Version = 1 };
        _ = HeapSetInformation(0, optimizeResources, &options, (nuint)sizeof(OptimizeResources));
    }

    /// <summary>Quanto o coletor do .NET mantém reservado, em bytes.</summary>
    public static long Managed => GC.GetGCMemoryInfo(GCKind.Any).TotalCommittedBytes;

    private struct OptimizeResources
    {
        public uint Version, Flags;
    }

    [LibraryImport("ole32.dll")]
    private static partial void CoFreeUnusedLibrariesEx(uint delay, uint reserved);

    [LibraryImport("kernel32.dll")]
    private static partial int HeapSetInformation(nint heap, int kind, void* value, nuint length);
}
