using System.Runtime.InteropServices;
using T9Boost.Core.Common;

namespace T9Boost.Windows.Desktop;

/// <summary>Chamadas diretas às interfaces modernas do Windows, pela posição de cada método na definição oficial, sem os 25 MB da projeção do SDK.</summary>
internal static unsafe partial class WinRt
{
    private static readonly Guid AsyncInfo = new("00000036-0000-0000-c000-000000000046");

    /// <summary>Nulo quando este Windows não oferece a classe.</summary>
    public static void* Factory(string name, Guid statics)
    {
        nint text = 0;
        try
        {
            if (WindowsCreateString(name, name.Length, &text) < 0) return null;
            void* factory = null;
            var result = RoGetActivationFactory(text, &statics, &factory);
            if (result >= 0) return factory;
            LocalLog.Info($"{name} indisponível neste Windows: 0x{result:X8}.");
            return null;
        }
        finally
        {
            _ = WindowsDeleteString(text);
        }
    }

    /// <summary>Chama um método assíncrono sem parâmetros que devolve um objeto.</summary>
    public static void* Await(void* target, int slot)
    {
        void* operation = null, result = null;
        try
        {
            return Get(target, slot, &operation) >= 0 && Wait(operation) && Get(operation, 8, &result) >= 0 ? result : null;
        }
        finally
        {
            Release(operation);
        }
    }

    /// <summary>Espera uma operação por no máximo dois segundos e a cancela se não terminar.</summary>
    public static bool Wait(void* operation)
    {
        if (operation is null) return false;
        void* info = null;
        var id = AsyncInfo;
        if (((delegate* unmanaged<void*, Guid*, void**, int>)(*(void***)operation)[0])(operation, &id, &info) < 0) return false;
        const int started = 0, completed = 1;
        var status = started;
        for (var i = 0; i < 200 && Get(info, 7, &status) >= 0 && status == started; i++) Thread.Sleep(10);
        if (status == started) _ = ((delegate* unmanaged<void*, int>)(*(void***)info)[9])(info);
        Release(info);
        return status == completed;
    }

    public static int Get(void* target, int slot, void* result) => ((delegate* unmanaged<void*, void*, int>)(*(void***)target)[slot])(target, result);

    public static bool Flag(void* target, int slot)
    {
        byte value = 0;
        return target is not null && Get(target, slot, &value) >= 0 && value != 0;
    }

    public static string Text(void* target, int slot)
    {
        nint text = 0;
        if (Get(target, slot, &text) < 0) return "";
        uint length;
        var value = new string(WindowsGetStringRawBuffer(text, &length));
        _ = WindowsDeleteString(text);
        return value.Trim();
    }

    public static void Release(void* target)
    {
        if (target is not null) ((delegate* unmanaged<void*, uint>)(*(void***)target)[2])(target);
    }

    [LibraryImport("combase.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int WindowsCreateString(string source, int length, nint* result);

    [LibraryImport("combase.dll")]
    private static partial int WindowsDeleteString(nint text);

    [LibraryImport("combase.dll")]
    private static partial char* WindowsGetStringRawBuffer(nint text, uint* length);

    [LibraryImport("combase.dll")]
    private static partial int RoGetActivationFactory(nint name, Guid* id, void** factory);
}
