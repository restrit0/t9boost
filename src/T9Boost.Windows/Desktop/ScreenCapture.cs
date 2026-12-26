using System.Runtime.InteropServices;
using T9Boost.Core.Experience;

namespace T9Boost.Windows.Desktop;

/// <summary>Fotografa uma área da tela em tamanho reduzido, para o vidro. A imagem fica só na memória e é descartada com a janela.</summary>
public static unsafe partial class ScreenCapture
{
    /// <param name="reduction">1 mantém o tamanho; 2 usa metade.</param>
    /// <returns>Nulo quando o Windows não permite a captura, como na tela de bloqueio. O que estiver fora dos monitores sai preto.</returns>
    public static Pixels? Take(Bounds area, int reduction)
    {
        int width = area.Width / reduction, height = area.Height / reduction;
        if (width <= 0 || height <= 0) return null;
        nint screen = GetDC(0), memory = 0, bitmap = 0, previous = 0;
        if (screen == 0) return null;
        try
        {
            memory = CreateCompatibleDC(screen);
            var header = new BitmapHeader { Size = (uint)sizeof(BitmapHeader), Width = width, Height = -height, Planes = 1, Bits = 32 };
            void* bits;
            bitmap = CreateDIBSection(screen, &header, 0, &bits, 0, 0);
            if (memory == 0 || bitmap == 0) return null;
            previous = SelectObject(memory, bitmap);
            const int average = 4;
            const uint copy = 0x00CC0020, layered = 0x40000000;
            _ = SetStretchBltMode(memory, average);
            _ = SetBrushOrgEx(memory, 0, 0, 0);
            if (StretchBlt(memory, 0, 0, width, height, screen, area.Left, area.Top, area.Width, area.Height, copy | layered) == 0) return null;
            _ = GdiFlush();
            var data = new byte[width * height * 4];
            new ReadOnlySpan<byte>(bits, data.Length).CopyTo(data);
            return new(data, width, height);
        }
        finally
        {
            if (previous != 0) _ = SelectObject(memory, previous);
            if (bitmap != 0) _ = DeleteObject(bitmap);
            if (memory != 0) _ = DeleteDC(memory);
            _ = ReleaseDC(0, screen);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapHeader
    {
        public uint Size;
        public int Width, Height;
        public ushort Planes, Bits;
        public uint Compression, ImageSize;
        public int ResolutionX, ResolutionY;
        public uint Used, Important;
    }

    [LibraryImport("user32.dll")]
    private static partial nint GetDC(nint window);

    [LibraryImport("user32.dll")]
    private static partial int ReleaseDC(nint window, nint context);

    [LibraryImport("gdi32.dll")]
    private static partial nint CreateCompatibleDC(nint context);

    [LibraryImport("gdi32.dll")]
    private static partial nint CreateDIBSection(nint context, BitmapHeader* header, uint usage, void** bits, nint section, uint offset);

    [LibraryImport("gdi32.dll")]
    private static partial nint SelectObject(nint context, nint item);

    [LibraryImport("gdi32.dll")]
    private static partial int DeleteObject(nint item);

    [LibraryImport("gdi32.dll")]
    private static partial int DeleteDC(nint context);

    [LibraryImport("gdi32.dll")]
    private static partial int SetStretchBltMode(nint context, int mode);

    [LibraryImport("gdi32.dll")]
    private static partial int SetBrushOrgEx(nint context, int x, int y, nint previous);

    [LibraryImport("gdi32.dll")]
    private static partial int StretchBlt(nint target, int x, int y, int width, int height, nint source, int fromX, int fromY, int fromWidth, int fromHeight, uint operation);

    [LibraryImport("gdi32.dll")]
    private static partial int GdiFlush();
}
