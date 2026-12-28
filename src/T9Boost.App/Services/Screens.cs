using System.Runtime.InteropServices;
using T9Boost.Core.Performance;

namespace T9Boost.App.Services;

/// <summary>Monitores conectados, em pixels físicos e com a escala de cada um.</summary>
public static unsafe partial class Screens
{
    public static IReadOnlyList<ScreenArea> All() => [.. Read().Select(s => s.Area)];

    /// <summary>Onde os widgets e o painel podem ficar: a área livre ou, se o usuário quis, a tela toda.</summary>
    internal static IReadOnlyList<ScreenArea> For(PlacementSettings place) => !place.WholeScreen ? All()
        : [.. Read().Select(s => s.Area with { Left = s.Bounds.Left, Top = s.Bounds.Top, Right = s.Bounds.Right, Bottom = s.Bounds.Bottom })];

    /// <summary>O monitor inteiro, com a parte da barra de tarefas.</summary>
    internal static NativeRect BoundsOf(string id) => Read().Where(s => s.Area.Id == id).Select(s => s.Bounds).FirstOrDefault();

    /// <summary>Todos os monitores juntos.</summary>
    internal static NativeRect Virtual
    {
        get
        {
            var all = Read().Select(s => s.Bounds).ToList();
            return new() { Left = all.Min(b => b.Left), Top = all.Min(b => b.Top), Right = all.Max(b => b.Right), Bottom = all.Max(b => b.Bottom) };
        }
    }

    private static List<(ScreenArea Area, NativeRect Bounds)> Read()
    {
        var result = new List<(ScreenArea, NativeRect)>();
        var handle = GCHandle.Alloc(result);
        try
        {
            EnumDisplayMonitors(0, 0, &Visit, GCHandle.ToIntPtr(handle));
        }
        finally
        {
            handle.Free();
        }

        return result.Count > 0 ? result : [(new("", 0, 0, 1280, 720, true), new() { Right = 1280, Bottom = 720 })];
    }

    [UnmanagedCallersOnly]
    private static int Visit(nint monitor, nint context, nint area, nint state)
    {
        var info = new MonitorInfo { Size = (uint)sizeof(MonitorInfo) };
        if (GetMonitorInfo(monitor, ref info) == 0) return 1;
        var scale = GetDpiForMonitor(monitor, 0, out var dpi, out _) == 0 ? dpi / 96.0 : 1;
        ((List<(ScreenArea, NativeRect)>)GCHandle.FromIntPtr(state).Target!).Add((new(new string(info.Device), info.WorkLeft, info.WorkTop, info.WorkRight, info.WorkBottom, (info.Flags & 1) != 0, scale),
            new() { Left = info.Left, Top = info.Top, Right = info.Right, Bottom = info.Bottom }));
        return 1;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public uint Size;
        public int Left, Top, Right, Bottom, WorkLeft, WorkTop, WorkRight, WorkBottom;
        public uint Flags;
        public fixed char Device[32];
    }

    [LibraryImport("user32.dll")]
    private static partial int EnumDisplayMonitors(nint context, nint clip, delegate* unmanaged<nint, nint, nint, nint, int> visit, nint state);

    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    private static partial int GetMonitorInfo(nint monitor, ref MonitorInfo info);

    [LibraryImport("shcore.dll")]
    private static partial int GetDpiForMonitor(nint monitor, int kind, out uint x, out uint y);
}
