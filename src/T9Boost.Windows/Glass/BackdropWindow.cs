using System.Numerics;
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
    private static readonly Guid Compositor = new("b403ca50-7f8c-4e83-985f-cc45060036d8"), Compositor2 = new("735081dc-5e24-45da-a38f-e32cc349a9a0"), Compositor7 = new("d3483fad-9a12-53ba-bfc8-88b7ff7977c6"),
        DesktopInterop = new("29e691fa-4567-4dca-b319-d0f207eb6807"), Target = new("a1bea8ba-d726-4663-8129-6b5e7927ffa6"), VisualId = new("117e202d-a859-4c89-873b-c2aa566788e3"),
        ContainerId = new("02f6bc74-ed20-4773-afe6-d49b4a93db32"), SpriteId = new("08e05581-1ad1-4f97-9757-402d76e4233b"), Brush = new("ab0d7608-30c0-40e9-b568-b60a6bd1fb46"), Clip = new("1ccd2a52-cfc7-4ace-9983-146bb8eb6a3c"), Closable = new("30d5a829-7fa4-4026-83bb-d75bae4ea99e"),
        EffectBrush = new("bf7f795e-83cc-44bf-a447-3e3c071789ec"), SourceParameters = new("b3d9f276-aba3-4724-acf3-d0397464db1c"), EffectSource = new("2d8f9ddc-4339-4eb9-9216-f9deb75658a2");

    /// <summary>Exigida pelo compositor nesta linha. Fica até o fim do aplicativo.</summary>
    [ThreadStatic] private static nint _queue;

    private nint _window, _compositor, _target, _root, _moving, _visual;
    private (int Width, int Height, float Radius, float Scale) _shape;
    private (float Scale, float X, float Y, float Opacity, float Drop) _pose = (1, 0, 0, 1, 0);
    private float _amount = -1;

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

    /// <summary>Intensidade do desfoque, na mesma medida e com a mesma conta do módulo que desenha a barra de tarefas.</summary>
    public int Amount
    {
        set
        {
            if (_visual == 0 || _amount == value) return;
            Paint(value);
            _amount = value;
        }
    }

    /// <summary>Acompanha a posição, o tamanho, a ordem e a visibilidade da janela de cima.</summary>
    /// <param name="radius">Raio dos cantos, em pixels da tela.</param>
    public void Follow(nint above, double radius, int below = 0)
    {
        if (_window == 0 || GetWindowRect(above, out var r) == 0) return;
        int width = r.Right - r.Left, height = r.Bottom - r.Top;
        if (width <= 0 || height <= below) return;
        Shape(width, height - below, (float)radius, GetDpiForWindow(above) / 96f);
        const int extended = -20;
        var top = GetWindowLongPtr(above, extended) & TopMostStyle;
        if (top != (GetWindowLongPtr(_window, extended) & TopMostStyle)) SetWindowPos(_window, top != 0 ? -1 : -2, 0, 0, 0, 0, NoSize | NoMove | NoActivation | NoOwnerOrder);
        SetWindowPos(_window, above, r.Left, r.Top, width, height, NoActivation | NoOwnerOrder | (IsWindowVisible(above) != 0 ? Show : Hide));
    }

    /// <summary>Tamanho e opacidade do desfoque durante uma animação da janela de cima. A janela não muda: só o desenho, na placa de vídeo.</summary>
    /// <param name="x">Ponto da janela, em pixels, que fica parado enquanto o resto cresce.</param>
    /// <param name="drop">Quanto o desenho está abaixo do lugar final, em pixels. O que passa do fim da janela não aparece.</param>
    public void Pose(double scale, double x, double y, double opacity, double drop = 0)
    {
        var pose = ((float)scale, (float)x, (float)y, (float)opacity, (float)drop);
        if (_visual == 0 || (_pose == pose && !_playing)) return;
        Rest();
        _pose = pose;
        var (size, left, top, shade, below) = _pose;
        Check(((delegate* unmanaged[Stdcall]<nint, Vector3, int>)Method(_moving, 34))(_moving, new(size, size, 1)));
        Check(((delegate* unmanaged[Stdcall]<nint, Vector3, int>)Method(_moving, 21))(_moving, new(left * (1 - size), (top * (1 - size)) + below, 0)));
        // Em cada parte, e não no conjunto: dentro de um conjunto translúcido o desfoque não enxerga o que está atrás da janela.
        SetOpacity(_visual, shade);
        if (_film.Shown) SetOpacity(_film.Sprite, shade);
        if (_ground.Shown) SetOpacity(_ground.Sprite, shade);
    }

    public void Dispose()
    {
        DropFilm();
        foreach (var item in new[] { _target, _visual, _moving, _root, _compositor })
        {
            if (item == 0) continue;
            if (Marshal.QueryInterface(item, in Closable, out var closable) >= 0)
            {
                _ = ((delegate* unmanaged[Stdcall]<nint, int>)Method(closable, 6))(closable);
                Marshal.Release(closable);
            }

            Marshal.Release(item);
        }

        _target = _visual = _moving = _root = _compositor = 0;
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

        var instance = BlurEffect.WithText("Windows.UI.Composition.Compositor", text =>
        {
            Check(RoActivateInstance(text, out var created));
            return created;
        });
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
        _root = AddContainer(0);
        _moving = AddContainer(_root);
        _visual = AddSprite(_moving, below: false);
        Check(((delegate* unmanaged[Stdcall]<nint, int, int>)Method(_visual, 11))(_visual, 1)); // Bordas suaves nos cantos.
        Use(_target, Target, target => Check(((delegate* unmanaged[Stdcall]<nint, nint, int>)Method(target, 7))(target, _root)));
    }

    /// <summary>Pinta com o que está atrás da janela, passado pelo desfoque pedido.</summary>
    private void Paint(float amount)
    {
        const string behind = "atras";
        nint parameters = 0, parameter = 0, effect = 0, factory = 0, brush = 0, backdrop = 0;
        try
        {
            parameters = BlurEffect.Factory("Windows.UI.Composition.CompositionEffectSourceParameter", SourceParameters);
            parameter = BlurEffect.WithText(behind, text =>
            {
                nint created;
                Check(((delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)Method(parameters, 6))(parameters, text, &created));
                return created;
            });
            Use(parameter, EffectSource, source => effect = BlurEffect.Create(source, amount));
            nint made;
            Check(((delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)Method(_compositor, 11))(_compositor, effect, &made));
            factory = made;
            Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Method(factory, 6))(factory, &made));
            brush = made;
            Use(_compositor, Compositor2, compositor =>
            {
                nint created;
                Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Method(compositor, 8))(compositor, &created));
                backdrop = created;
            });
            Use(brush, EffectBrush, target => Use(backdrop, Brush, source => _ = BlurEffect.WithText(behind, text =>
            {
                Check(((delegate* unmanaged[Stdcall]<nint, nint, nint, int>)Method(target, 7))(target, text, source));
                return 0;
            })));
            Use(brush, Brush, b => Use(_visual, SpriteId, s => Check(((delegate* unmanaged[Stdcall]<nint, nint, int>)Method(s, 7))(s, b))));
        }
        finally
        {
            foreach (var item in new[] { parameters, parameter, effect, factory, brush, backdrop })
                if (item != 0) Marshal.Release(item);
        }
    }

    /// <summary>Medidas lógicas ampliadas pela escala da tela, como o Windows desenha a barra: o desfoque cresce junto nas duas.</summary>
    private void Shape(int pixelWidth, int pixelHeight, float pixelRadius, float scale)
    {
        if (_shape == (pixelWidth, pixelHeight, pixelRadius, scale)) return;
        float width = pixelWidth / scale, height = pixelHeight / scale, radius = pixelRadius / scale, inside = 0.5f / scale;
        Check(((delegate* unmanaged[Stdcall]<nint, long, int>)Method(_visual, 36))(_visual, Pair(width, height)));
        Use(_compositor, Compositor7, compositor =>
        {
            nint rounded;
            var corner = Pair(radius, radius);
            // Meio pixel para dentro: a borda da janela de cima cobre o fim do desfoque.
            Check(((delegate* unmanaged[Stdcall]<nint, float, float, float, float, long, long, long, long, nint*, int>)Method(compositor, 10))(compositor, inside, inside, width - inside, height - inside, corner, corner, corner, corner, &rounded));
            try
            {
                Use(rounded, Clip, clip => Check(((delegate* unmanaged[Stdcall]<nint, nint, int>)Method(_visual, 15))(_visual, clip)));
            }
            finally
            {
                Marshal.Release(rounded);
            }
        });
        Check(((delegate* unmanaged[Stdcall]<nint, Vector3, int>)Method(_visual, 34))(_visual, new(scale, scale, 1)));
        _shape = (pixelWidth, pixelHeight, pixelRadius, scale);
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

    [LibraryImport("user32.dll")]
    private static partial uint GetDpiForWindow(nint window);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static partial nint GetWindowLongPtr(nint window, int index);
}
