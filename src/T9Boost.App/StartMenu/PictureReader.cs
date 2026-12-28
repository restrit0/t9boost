using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SharpVectors.Converters;
using SharpVectors.Renderers.Wpf;
using SkiaSharp;
using T9Boost.Core.StartMenu;

namespace T9Boost.App.StartMenu;

/// <summary>
/// Abre a imagem que o usuário escolheu como ícone. O Windows abre PNG, JPG, BMP, GIF e ICO. SVG e WebP têm leitores próprios, usados só
/// na hora da escolha: o WebP do Windows é um componente à parte, que pode não estar instalado.
/// </summary>
internal static class PictureReader
{
    private const int LargestSide = 16_000, MostPixels = 64_000_000;

    /// <param name="side">Maior lado da imagem aberta.</param>
    /// <returns>Nulo quando o arquivo não é uma imagem conhecida.</returns>
    public static BitmapSource? Open(string file, int side)
    {
        try
        {
            using var stream = File.OpenRead(file);
            if (Path.GetExtension(file).Equals(".svg", StringComparison.OrdinalIgnoreCase)) return OpenSvg(stream, side);
            return IsWebp(stream) ? OpenWebp(stream) : OpenKnown(stream, side);
        }
        catch (Exception e) when (e is NotSupportedException or FileFormatException or IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException or ArgumentException or OverflowException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Um PNG que o próprio T9Boost gravou.</summary>
    public static BitmapSource? OpenOwn(string file) => Open(file, 0);

    /// <summary>
    /// Sem as sobras transparentes em volta, inteira e sem distorção no meio de um quadrado transparente: ocupa o mesmo espaço dos outros ícones.
    /// </summary>
    public static BitmapSource? Square(BitmapSource image, int largest)
    {
        var plain = new FormatConvertedBitmap(image, PixelFormats.Pbgra32, null, 0);
        var pixels = new byte[plain.PixelWidth * plain.PixelHeight * 4];
        plain.CopyPixels(pixels, plain.PixelWidth * 4, 0);
        if (IconPixels.Drawn(pixels, plain.PixelWidth, plain.PixelHeight) is not { } drawn) return null; // Toda transparente: o ícone sumiria.
        var cut = new CroppedBitmap(plain, new Int32Rect(drawn.X, drawn.Y, drawn.Width, drawn.Height));
        var side = Math.Min(largest, Math.Max(drawn.Width, drawn.Height));
        var scale = (double)side / Math.Max(drawn.Width, drawn.Height);
        var (width, height) = (drawn.Width * scale, drawn.Height * scale);
        var drawing = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(drawing, BitmapScalingMode.HighQuality);
        using (var dc = drawing.RenderOpen()) dc.DrawImage(cut, new Rect((side - width) / 2, (side - height) / 2, width, height));
        return Render(drawing, side, side);
    }

    /// <summary>A maior das imagens do arquivo: um .ico traz várias.</summary>
    private static BitmapSource OpenKnown(Stream stream, int side)
    {
        BitmapSource image = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames.OrderByDescending(f => f.PixelWidth).ThenByDescending(f => f.Format.BitsPerPixel).First();
        if (side > 0 && Math.Max(image.PixelWidth, image.PixelHeight) > side)
        {
            stream.Position = 0;
            var small = new BitmapImage(); // Reduzida ao abrir: uma foto grande não ocupa a memória inteira.
            small.BeginInit();
            (small.CacheOption, small.StreamSource) = (BitmapCacheOption.OnLoad, stream);
            if (image.PixelWidth >= image.PixelHeight) small.DecodePixelWidth = side;
            else small.DecodePixelHeight = side;
            small.EndInit();
            image = small;
        }

        image.Freeze();
        return image;
    }

    private static bool IsWebp(Stream stream)
    {
        Span<byte> head = stackalloc byte[12];
        var read = stream.ReadAtLeast(head, 12, throwOnEndOfStream: false);
        stream.Position = 0;
        return read == 12 && head[..4].SequenceEqual("RIFF"u8) && head[8..].SequenceEqual("WEBP"u8);
    }

    private static BitmapSource? OpenWebp(Stream stream)
    {
        using var codec = SKCodec.Create(stream);
        if (codec is not { Info: { Width: > 0 and <= LargestSide, Height: > 0 and <= LargestSide } about } || (long)about.Width * about.Height > MostPixels) return null;
        var pixels = new byte[about.Width * about.Height * 4];
        unsafe
        {
            fixed (byte* first = pixels)
                if (codec.GetPixels(new SKImageInfo(about.Width, about.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul), (nint)first) != SKCodecResult.Success) return null;
        }

        var picture = BitmapSource.Create(about.Width, about.Height, 96, 96, PixelFormats.Bgra32, null, pixels, about.Width * 4);
        picture.Freeze();
        return picture;
    }

    private static RenderTargetBitmap? OpenSvg(Stream stream, int side)
    {
        if (SvgCleaner.Clean(stream) is not { } clean) return null;
        using var reader = new FileSvgReader(new WpfDrawingSettings { IncludeRuntime = false, TextAsGeometry = true });
        using var source = new MemoryStream(clean);
        if (reader.Read(source) is not { } drawing || drawing.Bounds is not { IsEmpty: false, Width: > 0, Height: > 0 } place) return null;
        var scale = side / Math.Max(place.Width, place.Height);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new MatrixTransform(scale, 0, 0, scale, -place.X * scale, -place.Y * scale));
            dc.DrawDrawing(drawing);
        }

        return Render(visual, Math.Max(1, (int)Math.Ceiling(place.Width * scale)), Math.Max(1, (int)Math.Ceiling(place.Height * scale)));
    }

    private static RenderTargetBitmap Render(DrawingVisual drawing, int width, int height)
    {
        var target = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        target.Render(drawing);
        target.Freeze();
        return target;
    }
}
