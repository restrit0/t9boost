using System.Diagnostics;
using System.Runtime.InteropServices;

namespace T9Boost.JogoDeTeste;

/// <summary>Janela que apresenta quadros em um ritmo conhecido, com o renderizador por software do Direct3D.</summary>
public sealed unsafe partial class SyntheticGame
{
    private long _frames;
    private readonly Stopwatch _clock = new();

    private nint _window;

    public SyntheticGame(int frameMs, CancellationToken stop, bool fullScreen = false) : this(() => frameMs, stop, fullScreen)
    {
    }

    /// <param name="frame">Duração pedida para o próximo quadro, em milissegundos.</param>
    public SyntheticGame(Func<int> frame, CancellationToken stop, bool fullScreen = false) => new Thread(() => Run(frame, fullScreen, stop)) { IsBackground = true }.Start();

    public nint Window => Volatile.Read(ref _window);

    /// <summary>Quem aparece de verdade no centro da janela. Coberta por outra, ela apresenta quadros que o Windows não leva à tela.</summary>
    public string Visible()
    {
        if (GetWindowRect(Window, out var r) == 0) return "sem janela";
        var top = GetAncestor(WindowFromPoint(new() { X = (r.Left + r.Right) / 2, Y = (r.Top + r.Bottom) / 2 }), 2 /* GA_ROOT */);
        if (top == Window) return "a própria janela de teste";
        _ = GetWindowThreadProcessId(top, out var id);
        try
        {
            using var process = Process.GetProcessById((int)id);
            return $"uma janela de {process.ProcessName}";
        }
        catch (ArgumentException)
        {
            return $"uma janela do processo {id}, já encerrado";
        }
    }

    /// <summary>À frente de todas, sem tirar o foco de ninguém.</summary>
    public void BringToFront() => _ = SetWindowPos(Window, -1 /* HWND_TOPMOST */, 0, 0, 0, 0, 0x13 /* sem mover, redimensionar ou ativar */);

    public long Frames => Interlocked.Read(ref _frames);

    /// <summary>Quadros por segundo realmente apresentados, contados pelo próprio programa.</summary>
    public double Rate => Interlocked.Read(ref _frames) / _clock.Elapsed.TotalSeconds;

    private void Run(Func<int> frame, bool fullScreen, CancellationToken stop)
    {
        var window = fullScreen ? CreateWindowEx(0, "STATIC", "T9Boost - teste de FPS", 0x90000000, 0, 0, GetSystemMetrics(0), GetSystemMetrics(1), 0, 0, 0, 0)
            : CreateWindowEx(0, "STATIC", "T9Boost - teste de FPS", 0x10CF0000, 50, 50, 640, 360, 0, 0, 0, 0);
        var description = new SwapChainDescription { Format = 28, SampleCount = 1, Usage = 0x20, BufferCount = 2, Window = window, Windowed = 1, SwapEffect = 4 };
        nint chain, device, context;
        Marshal.ThrowExceptionForHR(D3D11CreateDeviceAndSwapChain(0, 5 /* WARP */, 0, 0, 0, 0, 7, &description, &chain, &device, 0, &context));
        var present = (delegate* unmanaged[Stdcall]<nint, uint, uint, int>)(*(nint**)chain)[8];
        _clock.Start();
        Volatile.Write(ref _window, window);
        for (long next = frame(); !stop.IsCancellationRequested; next += frame())
        {
            Marshal.ThrowExceptionForHR(present(chain, 0, 0));
            Interlocked.Increment(ref _frames);
            while (PeekMessage(out var message, 0, 0, 0, 1) != 0) _ = DispatchMessage(message);
            if (next - _clock.ElapsedMilliseconds is > 0 and var wait) Thread.Sleep((int)wait);
        }

        Marshal.Release(context);
        Marshal.Release(chain);
        Marshal.Release(device);
        _ = DestroyWindow(window);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SwapChainDescription
    {
        public uint Width, Height, RefreshNumerator, RefreshDenominator, Format, ScanlineOrdering, Scaling, SampleCount, SampleQuality, Usage, BufferCount;
        public nint Window;
        public int Windowed;
        public uint SwapEffect, Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Message
    {
        public nint Window;
        public uint Id;
        public nint W, L;
        public uint Time;
        public int X, Y;
        public uint Private;
    }

    [LibraryImport("d3d11.dll")]
    private static partial int D3D11CreateDeviceAndSwapChain(nint adapter, int driver, nint software, uint flags, nint levels, uint levelCount, uint sdk, SwapChainDescription* description, nint* chain, nint* device, nint level, nint* context);

    [LibraryImport("user32.dll", EntryPoint = "CreateWindowExW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateWindowEx(uint extended, string type, string title, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint parameter);

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X, Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rectangle
    {
        public int Left, Top, Right, Bottom;
    }

    [LibraryImport("user32.dll")]
    private static partial int GetSystemMetrics(int index);

    [LibraryImport("user32.dll")]
    private static partial int GetWindowRect(nint window, out Rectangle bounds);

    [LibraryImport("user32.dll")]
    private static partial nint WindowFromPoint(Point point);

    [LibraryImport("user32.dll")]
    private static partial nint GetAncestor(nint window, uint kind);

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(nint window, out uint process);

    [LibraryImport("user32.dll")]
    private static partial int SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

    [LibraryImport("user32.dll")]
    private static partial int DestroyWindow(nint window);

    [LibraryImport("user32.dll", EntryPoint = "PeekMessageW")]
    private static partial int PeekMessage(out Message message, nint window, uint first, uint last, uint remove);

    [LibraryImport("user32.dll", EntryPoint = "DispatchMessageW")]
    private static partial nint DispatchMessage(in Message message);
}
