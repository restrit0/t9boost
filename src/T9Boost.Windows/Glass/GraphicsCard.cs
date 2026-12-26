using System.Runtime.InteropServices;
using T9Boost.Core.Common;

namespace T9Boost.Windows.Glass;

/// <summary>Diz se existe uma placa de vídeo de verdade, integrada ou não. Sem ela, o Windows desenha tudo no processador e desliga os desfoques.</summary>
public static unsafe partial class GraphicsCard
{
    private const uint SoftwareFlag = 2, Microsoft = 0x1414, BasicRender = 0x8C;
    private static readonly Lazy<bool> Found = new(Find);

    public static bool Exists => Found.Value;

    private static bool Find()
    {
        nint factory = 0;
        try
        {
            Marshal.ThrowExceptionForHR(CreateDXGIFactory1(new("770aae78-f26f-4dba-a829-253c83d1b387"), out factory));
            for (uint i = 0; ; i++)
            {
                nint adapter;
                if (((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)(*(void***)factory)[12])(factory, i, &adapter) < 0) return false; // Acabou a lista.
                AdapterDescription description;
                var result = ((delegate* unmanaged[Stdcall]<nint, AdapterDescription*, int>)(*(void***)adapter)[10])(adapter, &description);
                Marshal.Release(adapter);
                if (result >= 0 && (description.Flags & SoftwareFlag) == 0 && (description.Vendor, description.Device) != (Microsoft, BasicRender)) return true;
            }
        }
        catch (Exception e) when (e is COMException or DllNotFoundException or EntryPointNotFoundException)
        {
            LocalLog.Warn($"Placa de vídeo não identificada: {e.Message}");
            return true; // Sem saber, vale o caso comum.
        }
        finally
        {
            if (factory != 0) Marshal.Release(factory);
        }
    }

    /// <summary>DXGI_ADAPTER_DESC1.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct AdapterDescription
    {
        public fixed char Name[128];
        public uint Vendor, Device, Subsystem, Revision;
        public nuint VideoMemory, SystemMemory, SharedMemory;
        public long Id;
        public uint Flags;
    }

    [LibraryImport("dxgi.dll")]
    private static partial int CreateDXGIFactory1(in Guid id, out nint factory);
}
