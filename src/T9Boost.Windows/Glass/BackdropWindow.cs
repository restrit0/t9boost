using System.Runtime.InteropServices;
using T9Boost.Core.Common;

namespace T9Boost.Windows.Glass;

/// <summary>
/// Desfoque do que está atrás de uma janela do próprio T9Boost, feito pelo compositor do Windows (Windows.UI.Composition), na placa de vídeo.
/// É uma janela sem conteúdo, colada logo abaixo da outra: a de cima não muda, e os textos dela nunca passam pelo efeito. Nada é capturado
/// da tela e nenhum outro processo é tocado. Use sempre da mesma linha de interface.
/// </summary>
public sealed unsafe partial class BackdropWindow : IDisposable
{
    private const uint Popup = 0x80000000, Disabled = 0x08000000;
    private const uint TopMostStyle = 0x8, PassThrough = 0x20, Tool = 0x80, Layered = 0x00080000, NoBitmap = 0x00200000, NoActivate = 0x08000000;
    private const uint NoSize = 0x1, NoMove = 0x2, NoActivation = 0x10, Show = 0x40, Hide = 0x80, NoOwnerOrder = 0x200;

    // Identificadores e posições dos métodos conferidos nos metadados e cabeçalhos do SDK do Windows 10.0.22621.
    private static readonly Guid Compositor = new("b403ca50-7f8c-4e83-985f-cc45060036d8"), Compositor3 = new("c9dd8ef0-6eb1-4e3c-a658-675d9c64d4ab"), Compositor7 = new("d3483fad-9a12-53ba-bfc8-88b7ff7977c6"),
        DesktopInterop = new("29e691fa-4567-4dca-b319-d0f207eb6807"), Target = new("a1bea8ba-d726-4663-8129-6b5e7927ffa6"), VisualId = new("117e202d-a859-4c89-873b-c2aa566788e3"),
        SpriteId = new("08e05581-1ad1-4f97-9757-402d76e4233b"), Brush = new("ab0d7608-30c0-40e9-b568-b60a6bd1fb46"), Clip = new("1ccd2a52-cfc7-4ace-9983-146bb8eb6a3c"), Closable = new("30d5a829-7fa4-4026-83bb-d75bae4ea99e");

    /// <summary>Exigida pelo compositor nesta linha. Fica até o fim do aplicativo.</summary>
    [ThreadStatic] private static nint _queue;

    private nint _window, _compositor, _target, _visual;
    private (int Width, int Height, float Radius) _shape;

    private BackdropWindow()
    {
    }

    public nint Handle => _window;

    /// <summary>Nulo quando este Windows não oferece o efeito; o motivo vai para o registro local.</summary>
    /// <param name="passThrough">O clique em qualquer ponto vai para o que estiver embaixo.</param>
    public static BackdropWindow? TryCreate(bool passThrough = true)
    {
        var backdrop = new BackdropWindow();
        try
        {
            backdrop.Create(passThrough);
            return backdrop;
        }
        catch (Exception e) when (e is COMException or InvalidCastException or DllNotFoundException or EntryPointNotFoundException or NotImplementedException or UnauthorizedAccessException or OutOfMemoryException or ArgumentException)
        {
            LocalLog.Warn($"Desfoque do painel indisponível neste Windows: {e.Message}");
            backdrop.Dispose();
            return null;
        }
    }

    /// <summary>De 0 a 1: abaixo de 1, o desfoque se mistura ao que está atrás, nítido.</summary>
    public double Strength
    {
        set
        {
            if (_visual != 0) Check(((delegate* unmanaged[Stdcall]<nint, float, int>)Method(_visual, 23))(_visual, (float)Math.Clamp(value, 0, 1)));
        }
    }

    /// <summary>Acompanha a posição, o tamanho, a ordem e a visibilidade da janela de cima.</summary>
    /// <param name="radius">Raio dos cantos, em pixels da tela.</param>
    public void Follow(nint above, double radius)
    {
        if (_window == 0 || GetWindowRect(above, out var r) == 0) return;
        int width = r.Right - r.Left, height = r.Bottom - r.Top;
        if (width <= 0 || height <= 0) return;
        Shape(width, height, (float)radius);
        const int extended = -20;
        var top = GetWindowLongPtr(above, extended) & TopMostStyle;
        if (top != (GetWindowLongPtr(_window, extended) & TopMostStyle)) SetWindowPos(_window, top != 0 ? -1 : -2, 0, 0, 0, 0, NoSize | NoMove | NoActivation | NoOwnerOrder);
        SetWindowPos(_window, above, r.Left, r.Top, width, height, NoActivation | NoOwnerOrder | (IsWindowVisible(above) != 0 ? Show : Hide));
    }

    public void Dispose()
    {
        foreach (var item in new[] { _target, _visual, _compositor })
        {
            if (item == 0) continue;
            if (Marshal.QueryInterface(item, in Closable, out var closable) >= 0)
            {
                _ = ((delegate* unmanaged[Stdcall]<nint, int>)Method(closable, 6))(closable);
                Marshal.Release(closable);
            }

            Marshal.Release(item);
        }

        _target = _visual = _compositor = 0;
        if (_window != 0) _ = DestroyWindow(_window);
        _window = 0;
    }

    private void Create(bool passThrough)
    {
        if (_queue == 0)
        {
            var options = new QueueOptions { Size = sizeof(QueueOptions), Thread = 2 /* A linha atual. */ };
            Check(CreateDispatcherQueueController(options, out _queue));
        }

        _window = CreateWindowEx(NoBitmap | NoActivate | Tool | (passThrough ? PassThrough | Layered : 0), "STATIC", null, Popup | Disabled, 0, 0, 1, 1, 0, 0, 0, 0);
        if (_window == 0) Marshal.ThrowExceptionForHR(Marshal.GetHRForLastWin32Error());
        if (passThrough) _ = SetLayeredWindowAttributes(_window, 0, 255, 2);
        const int useHostBackdrop = 17;
        var allow = 1;
        Check(DwmSetWindowAttribute(_window, useHostBackdrop, &allow, sizeof(int)));

        const string name = "Windows.UI.Composition.Compositor";
        Check(WindowsCreateString(name, name.Length, out var text));
        nint instance;
        try
        {
            Check(RoActivateInstance(text, out instance));
        }
        finally
        {
            _ = WindowsDeleteString(text);
        }

        try
        {
            _compositor = Query(instance, Compositor);
        }
        finally
        {
            Marshal.Release(instance);
        }

        Use(_compositor, DesktopInterop, interop =>
        {
            nint created;
            Check(((delegate* unmanaged[Stdcall]<nint, nint, int, nint*, int>)Method(interop, 3))(interop, _window, 0, &created));
            _target = created;
        });
        nint sprite;
        Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Method(_compositor, 22))(_compositor, &sprite));
        try
        {
            _visual = Query(sprite, VisualId);
            Use(_compositor, Compositor3, compositor =>
            {
                nint backdrop;
                Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Method(compositor, 6))(compositor, &backdrop));
                try
                {
                    Use(backdrop, Brush, brush => Use(_visual, SpriteId, s => Check(((delegate* unmanaged[Stdcall]<nint, nint, int>)Method(s, 7))(s, brush))));
                }
                finally
                {
                    Marshal.Release(backdrop);
                }
            });
        }
        finally
        {
            Marshal.Release(sprite);
        }

        Check(((delegate* unmanaged[Stdcall]<nint, int, int>)Method(_visual, 11))(_visual, 1)); // Bordas suaves nos cantos.
        Use(_target, Target, target => Check(((delegate* unmanaged[Stdcall]<nint, nint, int>)Method(target, 7))(target, _visual)));
    }

    private void Shape(int width, int height, float radius)
    {
        if (_shape == (width, height, radius)) return;
        Check(((delegate* unmanaged[Stdcall]<nint, long, int>)Method(_visual, 36))(_visual, Pair(width, height)));
        Use(_compositor, Compositor7, compositor =>
        {
            nint rounded;
            var corner = Pair(radius, radius);
            // Meio pixel para dentro: a borda da janela de cima cobre o fim do desfoque.
            Check(((delegate* unmanaged[Stdcall]<nint, float, float, float, float, long, long, long, long, nint*, int>)Method(compositor, 10))(compositor, 0.5f, 0.5f, width - 0.5f, height - 0.5f, corner, corner, corner, corner, &rounded));
            try
            {
                Use(rounded, Clip, clip => Check(((delegate* unmanaged[Stdcall]<nint, nint, int>)Method(_visual, 15))(_visual, clip)));
            }
            finally
            {
                Marshal.Release(rounded);
            }
        });
        _shape = (width, height, radius);
    }

    /// <summary>Dois números de ponto flutuante em oito bytes, como o Windows recebe um Vector2.</summary>
    private static long Pair(float x, float y) => ((long)BitConverter.SingleToInt32Bits(y) << 32) | (uint)BitConverter.SingleToInt32Bits(x);

    private static void* Method(nint item, int index) => (*(void***)item)[index];
    private static void Check(int result) => Marshal.ThrowExceptionForHR(result);

    private static nint Query(nint item, Guid id)
    {
        Check(Marshal.QueryInterface(item, in id, out var found));
        return found;
    }

    private static void Use(nint item, Guid id, Action<nint> action)
    {
        var found = Query(item, id);
        try
        {
            action(found);
        }
        finally
        {
            Marshal.Release(found);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct QueueOptions
    {
        public int Size, Thread, Apartment;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Area
    {
        public int Left, Top, Right, Bottom;
    }

    [LibraryImport("CoreMessaging.dll")]
    private static partial int CreateDispatcherQueueController(QueueOptions options, out nint controller);

    [LibraryImport("combase.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int WindowsCreateString(string text, int length, out nint result);

    [LibraryImport("combase.dll")]
    private static partial int WindowsDeleteString(nint text);

    [LibraryImport("combase.dll")]
    private static partial int RoActivateInstance(nint type, out nint instance);

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(nint window, int attribute, int* value, int size);

    [LibraryImport("user32.dll", EntryPoint = "CreateWindowExW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial nint CreateWindowEx(uint extended, string type, string? title, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint parameter);

    [LibraryImport("user32.dll")]
    private static partial int SetLayeredWindowAttributes(nint window, uint key, byte alpha, uint flags);

    [LibraryImport("user32.dll")]
    private static partial int DestroyWindow(nint window);

    [LibraryImport("user32.dll")]
    private static partial int SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

    [LibraryImport("user32.dll")]
    private static partial int GetWindowRect(nint window, out Area area);

    [LibraryImport("user32.dll")]
    private static partial int IsWindowVisible(nint window);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static partial nint GetWindowLongPtr(nint window, int index);
}
