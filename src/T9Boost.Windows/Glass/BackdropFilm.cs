using System.Numerics;
using System.Runtime.InteropServices;
using T9Boost.Core.Common;

namespace T9Boost.Windows.Glass;

/// <summary>
/// O movimento de uma janela do T9Boost, feito pelo compositor do Windows na taxa do monitor. A janela entrega uma imagem dela uma vez; o
/// compositor move, amplia e clareia essa imagem junto com o desfoque, sem voltar ao aplicativo a cada quadro. Nada da tela é lido: a imagem é
/// só a da própria janela.
/// </summary>
public sealed unsafe partial class BackdropWindow
{
    private static readonly Guid CompositorInterop = new("25297d5c-3ad4-4c9c-b5cf-e36a38512330"), SurfaceInterop = new("fd04e6e3-fe0c-4c3c-ab19-a07601a576ee"), Surface = new("1527540d-42c7-47a6-a408-668f79a90dfb"),
        SurfaceBrush = new("ad016d79-1e4c-4c0d-9c29-83338c87c162"), Animated = new("bcb4ad45-7609-4550-934f-16002a68fded"), Animation = new("464c4c2c-1caa-4061-9b40-e13fde1503ca"), KeyFrames = new("126e7f22-3ae9-4540-9a8a-deae8a4a4a84"),
        Easing = new("5145e356-bf79-4ea8-8cc2-6b5b472e6c9a"), Texture = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");

    /// <summary>Uma imagem na placa de vídeo e o visual que a mostra.</summary>
    private sealed class Layer
    {
        public nint Sprite, Drawing;
        public int Width, Height;
        public bool Shown, Leaving;
    }

    private readonly Layer _film = new(), _ground = new();
    private nint _video, _videoContext, _graphics;
    private bool _playing;

    /// <summary>Prepara a placa de vídeo antes do primeiro uso, que é a parte demorada.</summary>
    /// <returns>Falso quando não há como: a janela se move sozinha.</returns>
    public bool PrepareFilm()
    {
        // O driver de vídeo pode ter sido reiniciado ou atualizado: o que estava na placa se perdeu.
        if (_graphics != 0 && ((delegate* unmanaged[Stdcall]<nint, int>)Method(_video, 39))(_video) < 0) DropFilm();
        if (_graphics != 0) return true;
        if (_compositor == 0) return false;
        try
        {
            const uint withColor = 0x20;
            const int hardware = 1, software = 5, version = 7;
            if (D3D11CreateDevice(0, hardware, 0, withColor, 0, 0, version, out _video, 0, out _videoContext) < 0)
                Check(D3D11CreateDevice(0, software, 0, withColor, 0, 0, version, out _video, 0, out _videoContext));
            Use(_compositor, CompositorInterop, interop =>
            {
                nint created;
                Check(((delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)Method(interop, 5))(interop, _video, &created));
                _graphics = created;
            });
            return true;
        }
        catch (Exception e) when (e is COMException or InvalidCastException or DllNotFoundException or EntryPointNotFoundException or NotImplementedException or OutOfMemoryException or ArgumentException)
        {
            LocalLog.Info($"Movimento pela placa de vídeo indisponível: {e.Message}");
            DropFilm();
            return false;
        }
    }

    /// <summary>Há um fundo na placa de vídeo.</summary>
    public bool HasGround => _ground.Shown;

    /// <summary>Recebe a imagem que vai se mover, com a cor já multiplicada pela opacidade (Pbgra32), do tamanho da janela em pixels.</summary>
    public void Load(byte[] pixels, int width, int height) => Fill(_film, pixels, width, height, 1, still: false);

    /// <summary>O fundo, logo acima do desfoque. Continua ali depois do movimento. Peça antes da imagem da frente.</summary>
    /// <param name="grow">Quantas vezes a imagem aparece maior do que é: um fundo desfocado não precisa de todos os pontos.</param>
    /// <param name="still">Aparece e some sem sair do lugar.</param>
    public void LoadGround(byte[] pixels, int width, int height, int grow, bool still) => Fill(_ground, pixels, width, height, grow, still);

    private void Fill(Layer layer, byte[] pixels, int width, int height, int grow, bool still)
    {
        if (layer.Sprite == 0) layer.Sprite = AddSprite(still ? _root : _moving, below: still);
        if (layer.Drawing == 0 || (layer.Width, layer.Height) != (width, height)) Resize(layer, width, height, grow);
        var context = _videoContext;
        Use(layer.Drawing, SurfaceInterop, drawing =>
        {
            nint texture;
            Place place;
            fixed (Guid* id = &Texture) Check(((delegate* unmanaged[Stdcall]<nint, void*, Guid*, nint*, Place*, int>)Method(drawing, 3))(drawing, null, id, &texture, &place));
            try
            {
                var box = new Box { Left = (uint)place.X, Top = (uint)place.Y, Right = (uint)(place.X + width), Bottom = (uint)(place.Y + height), Back = 1 };
                fixed (byte* bytes = pixels) ((delegate* unmanaged[Stdcall]<nint, nint, uint, Box*, void*, uint, uint, void>)Method(context, 48))(context, texture, 0, &box, bytes, (uint)width * 4, 0);
            }
            finally
            {
                Marshal.Release(texture);
                Check(((delegate* unmanaged[Stdcall]<nint, int>)Method(drawing, 4))(drawing));
            }
        });
        if (layer.Leaving) Halt(layer.Sprite, "Opacity"); // Aberto de novo antes de a imagem anterior sair.
        (layer.Shown, layer.Leaving) = (true, false);
        SetOpacity(layer.Sprite, _pose.Opacity);
    }

    /// <summary>Tira a imagem da frente da tela aos poucos. O desfoque e o fundo continuam.</summary>
    public void Unload(double milliseconds)
    {
        if (!_film.Shown) return;
        (_film.Shown, _film.Leaving) = (false, true);
        var even = Ease(new(0, 0, 1, 1));
        try
        {
            Fade(_film.Sprite, 0, milliseconds, even);
        }
        finally
        {
            Marshal.Release(even);
        }
    }

    /// <summary>Leva tudo do jeito em que está ao pedido. Um movimento novo no meio de outro parte de onde ele chegou.</summary>
    /// <param name="appear">Parte do tempo em que a opacidade chega ao fim.</param>
    public void Play(double scale, double x, double y, double opacity, double drop, double milliseconds, Curve curve, Curve shade, double appear)
    {
        var easing = Ease(curve);
        var fading = Ease(shade);
        try
        {
            Animate(_moving, "Scale", new Vector3((float)scale, (float)scale, 1), milliseconds, easing);
            Animate(_moving, "Offset", new Vector3((float)(x * (1 - scale)), (float)((y * (1 - scale)) + drop), 0), milliseconds, easing);
            foreach (var sprite in new[] { _visual, _film.Shown ? _film.Sprite : 0, _ground.Shown ? _ground.Sprite : 0 })
                if (sprite != 0) Fade(sprite, (float)opacity, milliseconds * appear, fading);
        }
        finally
        {
            Marshal.Release(easing);
            Marshal.Release(fading);
        }

        _playing = true;
        _pose = ((float)scale, (float)x, (float)y, (float)opacity, (float)drop);
    }

    /// <summary>Uma propriedade em movimento não aceita valor novo antes de parar.</summary>
    private void Rest()
    {
        if (!_playing) return;
        _playing = false;
        Halt(_moving, "Scale");
        Halt(_moving, "Offset");
        foreach (var sprite in new[] { _visual, _film.Sprite, _ground.Sprite })
            if (sprite != 0) Halt(sprite, "Opacity");
    }

    /// <summary>Solta a placa de vídeo e as imagens. O desfoque continua.</summary>
    public void DropFilm()
    {
        foreach (var layer in new[] { _film, _ground })
        {
            if (layer.Sprite != 0) Vanish(layer.Sprite);
            foreach (var item in new[] { layer.Drawing, layer.Sprite })
                if (item != 0) Marshal.Release(item);
            (layer.Drawing, layer.Sprite, layer.Shown, layer.Leaving) = (0, 0, false, false);
        }

        foreach (var item in new[] { _graphics, _videoContext, _video })
            if (item != 0) Marshal.Release(item);
        _graphics = _videoContext = _video = 0;
    }

    private nint AddContainer(nint parent)
    {
        nint made;
        Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Method(_compositor, 9))(_compositor, &made));
        return Adopt(made, parent, below: false);
    }

    private nint AddSprite(nint parent, bool below)
    {
        nint made;
        Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Method(_compositor, 22))(_compositor, &made));
        return Adopt(made, parent, below);
    }

    /// <summary>Coloca o visual novo dentro do outro e devolve a interface que o posiciona.</summary>
    private static nint Adopt(nint made, nint parent, bool below)
    {
        try
        {
            var visual = Query(made, VisualId);
            if (parent != 0) Use(parent, ContainerId, container =>
            {
                nint children;
                Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Method(container, 6))(container, &children));
                try
                {
                    Check(((delegate* unmanaged[Stdcall]<nint, nint, int>)Method(children, below ? 8 : 9))(children, visual));
                }
                finally
                {
                    Marshal.Release(children);
                }
            });
            return visual;
        }
        finally
        {
            Marshal.Release(made);
        }
    }

    private void Resize(Layer layer, int width, int height, int grow)
    {
        if (layer.Drawing != 0) Marshal.Release(layer.Drawing);
        layer.Drawing = 0;
        const int blueGreenRed = 87, premultiplied = 1, fill = 1;
        nint made, brush = 0;
        Check(((delegate* unmanaged[Stdcall]<nint, long, int, int, nint*, int>)Method(_graphics, 6))(_graphics, Pair(width, height), blueGreenRed, premultiplied, &made));
        (layer.Drawing, layer.Width, layer.Height) = (made, width, height);
        Use(made, Surface, surface =>
        {
            nint created;
            Check(((delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)Method(_compositor, 24))(_compositor, surface, &created));
            brush = created;
        });
        try
        {
            Use(brush, SurfaceBrush, b => Check(((delegate* unmanaged[Stdcall]<nint, int, int>)Method(b, 11))(b, fill)));
            Use(brush, Brush, b => Use(layer.Sprite, SpriteId, s => Check(((delegate* unmanaged[Stdcall]<nint, nint, int>)Method(s, 7))(s, b))));
        }
        finally
        {
            Marshal.Release(brush);
        }

        Check(((delegate* unmanaged[Stdcall]<nint, long, int>)Method(layer.Sprite, 36))(layer.Sprite, Pair(width * grow, height * grow)));
    }

    private nint Ease(Curve curve)
    {
        nint made;
        Check(((delegate* unmanaged[Stdcall]<nint, long, long, nint*, int>)Method(_compositor, 10))(_compositor, Pair(curve.X1, curve.Y1), Pair(curve.X2, curve.Y2), &made));
        try
        {
            return Query(made, Easing);
        }
        finally
        {
            Marshal.Release(made);
        }
    }

    private void Animate(nint visual, string property, Vector3 to, double milliseconds, nint easing)
    {
        nint made;
        Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Method(_compositor, 27))(_compositor, &made));
        var frames = made;
        Run(visual, property, frames, milliseconds, () => ((delegate* unmanaged[Stdcall]<nint, float, Vector3, nint, int>)Method(frames, 7))(frames, 1, to, easing));
    }

    private void Fade(nint visual, float to, double milliseconds, nint easing)
    {
        nint made;
        Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Method(_compositor, 20))(_compositor, &made));
        var frames = made;
        Run(visual, "Opacity", frames, milliseconds, () => ((delegate* unmanaged[Stdcall]<nint, float, float, nint, int>)Method(frames, 7))(frames, 1, to, easing));
    }

    /// <summary>Sem um ponto de partida escrito, o compositor começa do valor que está na tela.</summary>
    private static void Run(nint visual, string property, nint animation, double milliseconds, Func<int> addEnd)
    {
        try
        {
            Check(addEnd());
            Use(animation, KeyFrames, k => Check(((delegate* unmanaged[Stdcall]<nint, long, int>)Method(k, 9))(k, (long)(milliseconds * TimeSpan.TicksPerMillisecond))));
            Use(animation, Animation, a => Use(visual, Animated, v => _ = BlurEffect.WithText(property, text =>
            {
                Check(((delegate* unmanaged[Stdcall]<nint, nint, nint, int>)Method(v, 9))(v, text, a));
                return 0;
            })));
        }
        finally
        {
            Marshal.Release(animation);
        }
    }

    private static void Halt(nint visual, string property) => Use(visual, Animated, v => _ = BlurEffect.WithText(property, text =>
    {
        Check(((delegate* unmanaged[Stdcall]<nint, nint, int>)Method(v, 10))(v, text));
        return 0;
    }));

    /// <summary>Continua na árvore até o fim da janela, sem aparecer. Não falha: também serve depois de um erro.</summary>
    private static void Vanish(nint visual) => _ = ((delegate* unmanaged[Stdcall]<nint, byte, int>)Method(visual, 19))(visual, 0);

    private static void SetOpacity(nint visual, float value) => Check(((delegate* unmanaged[Stdcall]<nint, float, int>)Method(visual, 23))(visual, value));

    [StructLayout(LayoutKind.Sequential)]
    private struct Place
    {
        public int X, Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Box
    {
        public uint Left, Top, Front, Right, Bottom, Back;
    }

    [LibraryImport("d3d11.dll")]
    private static partial int D3D11CreateDevice(nint adapter, int type, nint software, uint flags, nint levels, uint levelCount, uint version, out nint device, nint level, out nint context);
}
