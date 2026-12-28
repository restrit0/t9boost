namespace T9Boost.Core.StartMenu;

/// <summary>O formato da imagem do que está tocando: quadrada em um disco, na horizontal em um vídeo.</summary>
public static class CoverShape
{
    private const int Dark = 26;

    /// <summary>O maior tamanho que cabe no espaço sem cortar nem esticar.</summary>
    public static (double Width, double Height) Fit(double width, double height, double widest, double tallest)
    {
        if (!(width > 0) || !(height > 0)) return (Math.Round(tallest), Math.Round(tallest));
        var scale = Math.Min(widest / width, tallest / height);
        return (Math.Round(width * scale), Math.Round(height * scale));
    }

    /// <summary>
    /// As linhas que têm imagem. O YouTube também entrega a miniatura em 4:3, com uma faixa preta em cima e outra igual embaixo; uma imagem só
    /// escura, ou escura de um lado, fica inteira.
    /// </summary>
    /// <param name="pixels">Azul, verde, vermelho e opacidade, 4 bytes por ponto.</param>
    public static (int Top, int Height) Visible(ReadOnlySpan<byte> pixels, int width, int height)
    {
        if (width <= 0 || height <= 0 || pixels.Length < width * height * 4) return (0, Math.Max(0, height));
        var (top, bottom) = (0, 0);
        while (top < height / 4 && IsBar(pixels, top, width)) top++;
        while (bottom < height / 4 && IsBar(pixels, height - 1 - bottom, width)) bottom++;
        return top < height / 20 || top == height / 4 || Math.Abs(top - bottom) > Math.Max(2, height / 50) ? (0, height) : (top + 1, height - top - bottom - 2); // Na divisa, a linha mistura a faixa com a imagem.
    }

    private static bool IsBar(ReadOnlySpan<byte> pixels, int row, int width)
    {
        var line = pixels.Slice(row * width * 4, width * 4);
        for (var i = 0; i < line.Length; i += 4) if (line[i] > Dark || line[i + 1] > Dark || line[i + 2] > Dark) return false;
        return true;
    }
}
