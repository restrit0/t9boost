using System.Management;
using System.Runtime.InteropServices;
using T9Boost.Core.Common;

namespace T9Boost.Windows.Desktop;

/// <summary>
/// Brilho da tela: em notebooks, pela interface do Windows (WMI); em monitores externos, pelo padrão DDC/CI, quando o monitor o aceita e a
/// opção está ligada no menu dele. Use fora da linha da interface: cada comando ao monitor leva dezenas de milissegundos.
/// </summary>
public static unsafe partial class ScreenBrightness
{
    /// <returns>De 0 a 100; nulo quando nenhuma tela aceita controle de brilho.</returns>
    public static int? Read()
    {
        if (ReadPanel() is { } panel) return panel;
        int? found = null;
        Visit(monitor =>
        {
            uint low, now, high;
            if (found is null && GetMonitorBrightness(monitor, &low, &now, &high) != 0 && high > low) found = (int)Math.Round((now - low) * 100.0 / (high - low));
        });
        return found;
    }

    /// <summary>Em todas as telas que aceitam. Falso se nenhuma aceitou.</summary>
    public static bool Set(int percent)
    {
        percent = Math.Clamp(percent, 0, 100);
        var done = SetPanel(percent);
        Visit(monitor =>
        {
            uint low, now, high;
            if (GetMonitorBrightness(monitor, &low, &now, &high) != 0 && high > low) done |= SetMonitorBrightness(monitor, low + (uint)Math.Round((high - low) * percent / 100.0)) != 0;
        });
        return done;
    }

    private static int? ReadPanel()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(@"root\wmi", "SELECT CurrentBrightness FROM WmiMonitorBrightness WHERE Active = TRUE");
            foreach (var item in searcher.Get().OfType<ManagementObject>()) using (item) return Convert.ToInt32(item["CurrentBrightness"], System.Globalization.CultureInfo.InvariantCulture);
        }
        catch (Exception e) when (IsExpected(e))
        {
            // Computador de mesa: não há tela embutida.
        }

        return null;
    }

    private static bool SetPanel(int percent)
    {
        var done = false;
        try
        {
            using var searcher = new ManagementObjectSearcher(@"root\wmi", "SELECT * FROM WmiMonitorBrightnessMethods WHERE Active = TRUE");
            foreach (var item in searcher.Get().OfType<ManagementObject>())
                using (item)
                {
                    item.InvokeMethod("WmiSetBrightness", [1u, (byte)percent]);
                    done = true;
                }
        }
        catch (Exception e) when (IsExpected(e))
        {
            // Sem tela embutida.
        }

        return done;
    }

    private static bool IsExpected(Exception e) => e is ManagementException or COMException or UnauthorizedAccessException;

    private static void Visit(Action<nint> visit)
    {
        var screens = new List<nint>();
        var handle = GCHandle.Alloc(screens);
        try
        {
            EnumDisplayMonitors(0, 0, &Collect, GCHandle.ToIntPtr(handle));
        }
        finally
        {
            handle.Free();
        }

        foreach (var screen in screens)
        {
            uint count = 0;
            if (GetNumberOfPhysicalMonitorsFromHMONITOR(screen, &count) == 0 || count is 0 or > 16) continue;
            var monitors = new PhysicalMonitor[count];
            fixed (PhysicalMonitor* first = monitors)
            {
                if (GetPhysicalMonitorsFromHMONITOR(screen, count, first) == 0) continue;
                try
                {
                    foreach (var monitor in monitors) visit(monitor.Handle);
                }
                catch (SEHException e)
                {
                    LocalLog.Info($"Um monitor não respondeu ao controle de brilho: {e.Message}");
                }
                finally
                {
                    _ = DestroyPhysicalMonitors(count, first);
                }
            }
        }
    }

    [UnmanagedCallersOnly]
    private static int Collect(nint monitor, nint context, nint area, nint state)
    {
        ((List<nint>)GCHandle.FromIntPtr(state).Target!).Add(monitor);
        return 1;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct PhysicalMonitor
    {
        public nint Handle;
        public fixed char Description[128];
    }

    [LibraryImport("user32.dll")]
    private static partial int EnumDisplayMonitors(nint context, nint clip, delegate* unmanaged<nint, nint, nint, nint, int> visit, nint state);

    [LibraryImport("dxva2.dll")]
    private static partial int GetNumberOfPhysicalMonitorsFromHMONITOR(nint monitor, uint* count);

    [LibraryImport("dxva2.dll")]
    private static partial int GetPhysicalMonitorsFromHMONITOR(nint monitor, uint count, PhysicalMonitor* monitors);

    [LibraryImport("dxva2.dll")]
    private static partial int DestroyPhysicalMonitors(uint count, PhysicalMonitor* monitors);

    [LibraryImport("dxva2.dll")]
    private static partial int GetMonitorBrightness(nint monitor, uint* low, uint* now, uint* high);

    [LibraryImport("dxva2.dll")]
    private static partial int SetMonitorBrightness(nint monitor, uint value);
}
