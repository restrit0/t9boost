using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace T9Boost.App;

/// <summary>Um trecho da tela lido de uma vez, só para os autotestes.</summary>
internal static partial class ScreenPixels
{
    /// <summary>Quantos pontos do trecho atendem a cada pergunta, em vermelho, verde e azul.</summary>
    public static int[] Count(int left, int top, int right, int bottom, params Func<byte, byte, byte, bool>[] tests)
    {
        int width = right - left, height = bottom - top;
        var screen = GetDC(0);
        var memory = CreateCompatibleDC(screen);
        var bitmap = CreateCompatibleBitmap(screen, width, height);
        var previous = SelectObject(memory, bitmap);
        try
        {
            _ = BitBlt(memory, 0, 0, width, height, screen, left, top, 0x40CC0020);
            _ = SelectObject(memory, previous);
            var image = new FormatConvertedBitmap(Imaging.CreateBitmapSourceFromHBitmap(bitmap, 0, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions()), System.Windows.Media.PixelFormats.Bgr32, null, 0);
            var pixels = new byte[width * height * 4];
            image.CopyPixels(pixels, width * 4, 0);
            return [.. tests.Select(t => Enumerable.Range(0, width * height).Count(i => t(pixels[(i * 4) + 2], pixels[(i * 4) + 1], pixels[i * 4])))];
        }
        finally
        {
            _ = DeleteObject(bitmap);
            _ = DeleteDC(memory);
            _ = ReleaseDC(0, screen);
        }
    }

    [LibraryImport("user32.dll")]
    private static partial nint GetDC(nint window);

    [LibraryImport("user32.dll")]
    private static partial int ReleaseDC(nint window, nint context);

    [LibraryImport("gdi32.dll")]
    private static partial nint CreateCompatibleDC(nint context);

    [LibraryImport("gdi32.dll")]
    private static partial nint CreateCompatibleBitmap(nint context, int width, int height);

    [LibraryImport("gdi32.dll")]
    private static partial nint SelectObject(nint context, nint item);

    [LibraryImport("gdi32.dll")]
    private static partial int BitBlt(nint target, int x, int y, int width, int height, nint source, int left, int top, uint operation);

    [LibraryImport("gdi32.dll")]
    private static partial int DeleteObject(nint item);

    [LibraryImport("gdi32.dll")]
    private static partial int DeleteDC(nint context);
}
