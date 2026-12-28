namespace T9Boost.Core.StartMenu;

/// <summary>Conserta o que o Windows entrega como imagem de um ícone. Pontos em azul, verde, vermelho e opacidade.</summary>
public static class IconPixels
{
    /// <summary>
    /// A tela espera a cor já multiplicada pela opacidade, e o Windows entrega muitos ícones com a cor inteira: sem a conta, sobra um contorno
    /// claro nas bordas. Um único ponto com mais cor do que opacidade mostra que é o caso; um ícone que já vem pronto não muda.
    /// </summary>
    public static void Premultiply(Span<byte> pixels)
    {
        var straight = false;
        for (var i = 0; i + 3 < pixels.Length && !straight; i += 4) straight = Math.Max(pixels[i], Math.Max(pixels[i + 1], pixels[i + 2])) > pixels[i + 3];
        if (!straight) return;
        for (var i = 0; i + 3 < pixels.Length; i += 4)
            for (var c = 0; c < 3; c++) pixels[i + c] = (byte)(((pixels[i + c] * pixels[i + 3]) + 127) / 255);
    }

    /// <summary>
    /// O lugar de um desenho pequeno, sozinho no meio da imagem, ou nulo quando ele já ocupa o espaço. Um ícone pequeno demais para o tamanho
    /// pedido chega assim, com ou sem uma moldura junto à borda, que muda de cor com o tema do Windows e por isso não entra na conta.
    /// </summary>
    public static (int X, int Y, int Size)? Small(ReadOnlySpan<byte> pixels, int width, int height)
    {
        if (width < 32 || height < 32) return null;
        int left = width, top = height, right = -1, bottom = -1, edge = Math.Max(2, Math.Min(width, height) * 8 / 100);
        for (var y = edge; y < height - edge; y++)
            for (var x = edge; x < width - edge; x++)
            {
                if (pixels[(((y * width) + x) * 4) + 3] < 24) continue;
                (left, right, top, bottom) = (Math.Min(left, x), Math.Max(right, x), Math.Min(top, y), Math.Max(bottom, y));
            }

        if (right < 0) return null;
        var size = Math.Max(right - left, bottom - top) + 1;
        if (size > Math.Min(width, height) * 55 / 100) return null;
        size = Math.Min(size + 2, Math.Min(width, height)); // Um ponto de folga: a borda suave não é cortada.
        return (Math.Clamp(((left + right + 1) / 2) - (size / 2), 0, width - size), Math.Clamp(((top + bottom + 1) / 2) - (size / 2), 0, height - size), size);
    }

    public static byte[] Cut(ReadOnlySpan<byte> pixels, int width, (int X, int Y, int Size) place)
    {
        var cut = new byte[place.Size * place.Size * 4];
        for (var y = 0; y < place.Size; y++) pixels.Slice((((place.Y + y) * width) + place.X) * 4, place.Size * 4).CopyTo(cut.AsSpan(y * place.Size * 4));
        return cut;
    }

    /// <summary>Lado da imagem da luz. O ícone ocuparia os 20 pontos do meio.</summary>
    public const int GlowSize = 64;

    private const int GlowIcon = 20, GlowReach = 7;

    /// <summary>
    /// A luz que o ícone espalharia em volta: o próprio desenho, pequeno e bem desfocado, só com o que ele tem de cor. O preto e o cinza do
    /// ícone não viram sombra. Pontos já multiplicados pela opacidade, na entrada e na saída.
    /// </summary>
    public static byte[] Glow(ReadOnlySpan<byte> pixels, int width, int height)
    {
        var glow = new byte[GlowSize * GlowSize * 4];
        if (width <= 0 || height <= 0 || pixels.Length < width * height * 4) return glow;
        var scale = Math.Max(width, height) / (double)GlowIcon;
        double left = (GlowSize - (width / scale)) / 2, top = (GlowSize - (height / scale)) / 2;
        for (var c = 0; c < 3; c++)
        {
            var light = new double[GlowSize * GlowSize];
            for (var y = 0; y < GlowSize; y++)
                for (var x = 0; x < GlowSize; x++)
                {
                    int x0 = (int)Math.Max(0, (x - left) * scale), x1 = (int)Math.Min(width, (x + 1 - left) * scale), y0 = (int)Math.Max(0, (y - top) * scale), y1 = (int)Math.Min(height, (y + 1 - top) * scale);
                    if (x + 1 <= left || y + 1 <= top || x0 >= width || y0 >= height) continue;
                    (x1, y1) = (Math.Max(x1, x0 + 1), Math.Max(y1, y0 + 1));
                    double sum = 0;
                    for (var v = y0; v < y1; v++)
                        for (var u = x0; u < x1; u++)
                        {
                            var at = ((v * width) + u) * 4;
                            sum += pixels[at + c] - (Math.Min(pixels[at], Math.Min(pixels[at + 1], pixels[at + 2])) * 0.6);
                        }

                    light[(y * GlowSize) + x] = sum / ((x1 - x0) * (y1 - y0));
                }

            // Três médias seguidas ficam muito perto de um desfoque gaussiano.
            for (var i = 0; i < 3; i++) light = Spread(Spread(light, 1), GlowSize);
            for (var i = 0; i < light.Length; i++) glow[(i * 4) + c] = (byte)Math.Clamp(Math.Round(light[i]), 0, 255);
        }

        for (var i = 0; i < glow.Length; i += 4) glow[i + 3] = Math.Max(glow[i], Math.Max(glow[i + 1], glow[i + 2]));
        return glow;
    }

    private static double[] Spread(double[] light, int step)
    {
        var spread = new double[light.Length];
        var other = step == 1 ? GlowSize : 1;
        for (var line = 0; line < GlowSize; line++)
            for (var i = 0; i < GlowSize; i++)
            {
                double sum = 0;
                for (var k = Math.Max(0, i - GlowReach); k <= Math.Min(GlowSize - 1, i + GlowReach); k++) sum += light[(line * other) + (k * step)];
                spread[(line * other) + (i * step)] = sum / ((GlowReach * 2) + 1);
            }

        return spread;
    }

    /// <summary>Duas imagens do mesmo tamanho com o mesmo desenho, a menos de arredondamentos.</summary>
    public static bool IsSame(ReadOnlySpan<byte> one, ReadOnlySpan<byte> other)
    {
        if (one.Length != other.Length || one.Length == 0) return false;
        long difference = 0;
        for (var i = 0; i < one.Length; i++) difference += Math.Abs(one[i] - other[i]);
        return difference < one.Length;
    }
}
