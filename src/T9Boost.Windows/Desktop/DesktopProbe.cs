using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using T9Boost.Core.Common;
using T9Boost.Core.Performance;
using T9Boost.Core.Widgets;

namespace T9Boost.Windows.Desktop;

/// <summary>Velocidade somada das redes em uso, pelos contadores do Windows.</summary>
public sealed class NetworkSpeed : IDisposable
{
    private readonly RateMeter _meter = new();
    private NetworkInterface[]? _active;
    private string _key = "";

    public NetworkSpeed() => NetworkChange.NetworkAddressChanged += OnChanged;

    /// <summary>Nulo sem rede ou na primeira leitura.</summary>
    public (double Down, double Up)? Read()
    {
        try
        {
            if (_active is null)
            {
                // Só as que têm saída para a internet: adaptadores virtuais repetiriam o mesmo tráfego.
                _active = [.. NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) && n.GetIPProperties().GatewayAddresses.Count > 0)];
                var key = string.Join('|', _active.Select(n => n.Id));
                if (key != _key) _meter.Reset();
                _key = key;
            }

            if (_active.Length == 0) return null;
            var totals = _active.Select(n => n.GetIPStatistics()).ToList();
            return _meter.Update(totals.Sum(t => t.BytesReceived), totals.Sum(t => t.BytesSent), DateTime.UtcNow);
        }
        catch (NetworkInformationException)
        {
            _active = null; // O adaptador saiu durante a leitura.
            return null;
        }
    }

    public bool IsConnected => _active is { Length: > 0 };
    public void Dispose() => NetworkChange.NetworkAddressChanged -= OnChanged;
    private void OnChanged(object? sender, EventArgs e) => _active = null;
}

public enum WallpaperFit
{
    Center,
    Tile,
    Stretch,
    Fit,
    Fill,
    Span,
}

/// <summary>Papel de parede de um monitor. Sem arquivo, a área de trabalho é só a cor.</summary>
public sealed record WallpaperReading(string? File, WallpaperFit Fit, byte Red, byte Green, byte Blue, DateTime ChangedUtc);

/// <summary>O que os widgets precisam saber da área de trabalho. Só leitura: nada do Explorador é alterado.</summary>
public static unsafe partial class DesktopProbe
{
    private static readonly Guid WallpaperClass = new("C2CF3110-460E-4fc1-B9D0-8A1C0C9CC4BD"), WallpaperInterface = new("B92B56A9-8B55-4E14-9A89-0199BBB6F93B");

    public static WallpaperReading Wallpaper(ScreenArea screen)
    {
        void* desktop = null;
        try
        {
            Guid type = WallpaperClass, id = WallpaperInterface;
            const uint localServer = 4;
            if (CoCreateInstance(&type, null, localServer, &id, &desktop) < 0) return Fallback();
            var table = *(void***)desktop;
            string? file = null;
            uint count = 0;
            _ = ((delegate* unmanaged<void*, uint*, int>)table[6])(desktop, &count);
            for (uint i = 0; i < count && file is null; i++)
            {
                char* monitor = null, path = null;
                Rectangle area;
                // O retângulo é o do monitor inteiro; a área útil do widget está sempre dentro dele.
                if (((delegate* unmanaged<void*, uint, char**, int>)table[5])(desktop, i, &monitor) >= 0
                    && ((delegate* unmanaged<void*, char*, Rectangle*, int>)table[7])(desktop, monitor, &area) >= 0
                    && screen.Left >= area.Left && screen.Right <= area.Right && screen.Top >= area.Top && screen.Bottom <= area.Bottom
                    && ((delegate* unmanaged<void*, char*, char**, int>)table[4])(desktop, monitor, &path) >= 0) file = new(path);
                Marshal.FreeCoTaskMem((nint)monitor);
                Marshal.FreeCoTaskMem((nint)path);
            }

            uint color = 0;
            var fit = 4;
            _ = ((delegate* unmanaged<void*, uint*, int>)table[9])(desktop, &color);
            _ = ((delegate* unmanaged<void*, int*, int>)table[11])(desktop, &fit);
            if (string.IsNullOrEmpty(file) || !File.Exists(file)) file = Glass.WindowsInterface.Wallpaper;
            return new(file, Enum.IsDefined((WallpaperFit)fit) ? (WallpaperFit)fit : WallpaperFit.Fill, (byte)color, (byte)(color >> 8), (byte)(color >> 16), Changed(file));
        }
        finally
        {
            if (desktop is not null) ((delegate* unmanaged<void*, uint>)(*(void***)desktop)[2])(desktop);
        }

        static WallpaperReading Fallback() => new(Glass.WindowsInterface.Wallpaper, WallpaperFit.Fill, 0, 0, 0, Changed(Glass.WindowsInterface.Wallpaper));

        static DateTime Changed(string? file)
        {
            try
            {
                return file is null ? default : File.GetLastWriteTimeUtc(file);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return default;
            }
        }
    }

    /// <summary>
    /// Quais destas áreas estão totalmente cobertas por uma única janela de outro programa, como uma maximizada ou um jogo. As janelas são
    /// percorridas da frente para trás, até chegar às do T9Boost no fundo.
    /// </summary>
    public static IReadOnlySet<nint> Covered(IReadOnlyCollection<(nint Window, int Left, int Top, int Right, int Bottom)> targets)
    {
        var search = new Search(targets);
        var handle = GCHandle.Alloc(search);
        try
        {
            EnumWindows(&Visit, GCHandle.ToIntPtr(handle));
        }
        finally
        {
            handle.Free();
        }

        return search.Covered;
    }

    /// <summary>A área de trabalho está à frente desta janela, como depois de Win+D?</summary>
    public static bool IsDesktopAbove(nint window)
    {
        var order = new Order(window);
        var handle = GCHandle.Alloc(order);
        try
        {
            EnumWindows(&VisitOrder, GCHandle.ToIntPtr(handle));
        }
        finally
        {
            handle.Free();
        }

        return order.DesktopFirst;
    }

    /// <summary>
    /// A área de trabalho está à frente de todos os programas, seja qual for a janela com o foco: depois de Win+D ele pode ir para a barra de
    /// tarefas. Janelas sempre visíveis, de ferramenta, vazias e as informadas não contam.
    /// </summary>
    public static bool IsDesktopShown(IReadOnlyCollection<nint> except)
    {
        var front = new Front(except);
        var handle = GCHandle.Alloc(front);
        try
        {
            EnumWindows(&VisitFront, GCHandle.ToIntPtr(handle));
        }
        finally
        {
            handle.Free();
        }

        return front.IsDesktop;
    }

    private sealed class Search(IReadOnlyCollection<(nint Window, int Left, int Top, int Right, int Bottom)> targets)
    {
        public readonly List<(nint Window, int Left, int Top, int Right, int Bottom)> Left = [.. targets];
        public readonly HashSet<nint> Covered = [];
    }

    private sealed class Order(nint window)
    {
        public readonly nint Window = window;
        public bool DesktopFirst;
    }

    private sealed class Front(IReadOnlyCollection<nint> except)
    {
        public readonly IReadOnlyCollection<nint> Except = except;
        public bool IsDesktop;
    }

    [UnmanagedCallersOnly]
    private static int VisitFront(nint window, nint state)
    {
        var front = (Front)GCHandle.FromIntPtr(state).Target!;
        const int extendedStyle = -20;
        const long topmost = 0x8, tool = 0x80;
        if (IsWindowVisible(window) == 0) return 1;
        if (IsShell(window))
        {
            front.IsDesktop = true;
            return 0;
        }

        Rectangle area;
        if (IsIconic(window) != 0 || (GetWindowLongPtr(window, extendedStyle) & (nint)(topmost | tool)) != 0 || front.Except.Contains(window)) return 1;
        if (GetWindowRect(window, &area) == 0 || area.Right <= area.Left || area.Bottom <= area.Top || IsCloaked(window)) return 1;
        return 0; // Um programa está à frente da área de trabalho.
    }

    /// <summary>Aplicativos suspensos e de outras áreas de trabalho continuam "visíveis", mas não aparecem.</summary>
    private static bool IsCloaked(nint window)
    {
        const int cloaked = 14;
        var hidden = 0;
        return DwmGetWindowAttribute(window, cloaked, &hidden, sizeof(int)) == 0 && hidden != 0;
    }

    [UnmanagedCallersOnly]
    private static int Visit(nint window, nint state)
    {
        var search = (Search)GCHandle.FromIntPtr(state).Target!;
        search.Left.RemoveAll(t => t.Window == window); // Daqui em diante, só o que está atrás dela.
        if (search.Left.Count == 0) return 0;
        const int extendedStyle = -20;
        const long passesThrough = 0x20, layered = 0x80000;
        if (IsWindowVisible(window) == 0 || IsIconic(window) != 0 || (GetWindowLongPtr(window, extendedStyle) & (nint)(passesThrough | layered)) != 0) return 1;
        Rectangle area;
        if (GetWindowRect(window, &area) == 0) return 1;
        var r = area;
        if (!search.Left.Any(t => Contains(r, t))) return 1;
        if (IsCloaked(window) || IsShell(window)) return 1;
        foreach (var target in search.Left.Where(t => Contains(r, t))) search.Covered.Add(target.Window);
        search.Left.RemoveAll(t => search.Covered.Contains(t.Window));
        return search.Left.Count > 0 ? 1 : 0;

        static bool Contains(Rectangle r, (nint Window, int Left, int Top, int Right, int Bottom) t) => r.Left <= t.Left && r.Top <= t.Top && r.Right >= t.Right && r.Bottom >= t.Bottom;
    }

    [UnmanagedCallersOnly]
    private static int VisitOrder(nint window, nint state)
    {
        var order = (Order)GCHandle.FromIntPtr(state).Target!;
        if (window == order.Window) return 0;
        if (IsWindowVisible(window) == 0 || !IsShell(window)) return 1;
        order.DesktopFirst = true;
        return 0;
    }

    private static bool IsShell(nint window)
    {
        var name = stackalloc char[16];
        var text = new ReadOnlySpan<char>(name, GetClassName(window, name, 16));
        return text is "Progman" or "WorkerW";
    }

    private struct Rectangle
    {
        public int Left, Top, Right, Bottom;
    }

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(Guid* type, void* outer, uint context, Guid* id, void** result);

    [LibraryImport("user32.dll")]
    private static partial int EnumWindows(delegate* unmanaged<nint, nint, int> visit, nint state);

    [LibraryImport("user32.dll")]
    private static partial int IsWindowVisible(nint window);

    [LibraryImport("user32.dll")]
    private static partial int IsIconic(nint window);

    [LibraryImport("user32.dll")]
    private static partial int GetWindowRect(nint window, Rectangle* area);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static partial nint GetWindowLongPtr(nint window, int index);

    [LibraryImport("user32.dll", EntryPoint = "GetClassNameW")]
    private static partial int GetClassName(nint window, char* name, int length);

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmGetWindowAttribute(nint window, int attribute, void* value, int size);
}

/// <summary>
/// Avisa quando outra janela passa para a frente. Os eventos chegam pela fila da linha que o criou, sem carregar nada em outros programas.
/// Todos os interessados dividem um único aviso do Windows; use sempre da linha da interface.
/// </summary>
public sealed unsafe partial class ForegroundWatch : IDisposable
{
    private static readonly List<Action> Handlers = [];
    private static nint _hook;
    private Action? _changed;

    public ForegroundWatch(Action changed)
    {
        Handlers.Add(_changed = changed);
        const uint foreground = 3, outOfContext = 0;
        if (_hook == 0) _hook = SetWinEventHook(foreground, foreground, 0, &OnEvent, 0, 0, outOfContext);
    }

    public void Dispose()
    {
        if (_changed is null) return;
        Handlers.Remove(_changed);
        _changed = null;
        if (Handlers.Count > 0 || _hook == 0) return;
        _ = UnhookWinEvent(_hook);
        _hook = 0;
    }

    [UnmanagedCallersOnly]
    private static void OnEvent(nint hook, uint kind, nint window, int item, int child, uint thread, uint time)
    {
        foreach (var handler in Handlers.ToArray()) handler();
    }

    [LibraryImport("user32.dll")]
    private static partial nint SetWinEventHook(uint first, uint last, nint module, delegate* unmanaged<nint, uint, nint, int, int, uint, uint, void> handler, uint process, uint thread, uint flags);

    [LibraryImport("user32.dll")]
    private static partial int UnhookWinEvent(nint hook);
}
