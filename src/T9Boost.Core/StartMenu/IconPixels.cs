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

    /// <summary>Lado da imagem da luz. O ícone ocuparia os 38 pontos do meio.</summary>
    public const int GlowSize = 122;

    private const int GlowIcon = 38, GlowReach = 13;
    private const double GlowForce = 0.25;

    /// <summary>
    /// A luz que o ícone espalharia em volta: o próprio desenho, pequeno e bem desfocado, só com o que ele tem de cor. O preto e o cinza do
    /// ícone não viram sombra. Já sai na força da tela: enfraquecer depois deixaria poucos tons, com degraus visíveis entre eles. Pontos já multiplicados pela opacidade, na entrada e na saída.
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
            for (var i = 0; i < light.Length; i++) glow[(i * 4) + c] = (byte)Math.Clamp((int)((light[i] * GlowForce) + Grain(i % GlowSize, i / GlowSize, c)), 0, 255);
        }

        for (var i = 0; i < glow.Length; i += 4) glow[i + 3] = Math.Max(glow[i], Math.Max(glow[i + 1], glow[i + 2]));
        return glow;
    }

    /// <summary>
    /// Soma a luz ao fundo escuro, sem mudar a opacidade dele. Solta em uma imagem quase transparente, cada tom da luz seria um degrau: com HDR
    /// ou gerenciamento de cor, o Windows mistura em luz linear e um tom a mais aparece como seis.
    /// </summary>
    /// <param name="center">Meio do ícone, em pontos do fundo.</param>
    /// <param name="side">Lado da luz, em pontos do fundo.</param>
    /// <param name="inside">Parte do fundo que pode receber a luz.</param>
    public static void Shine(Span<byte> ground, int width, int height, ReadOnlySpan<byte> glow, (double X, double Y) center, double side, (double Left, double Top, double Right, double Bottom) inside)
    {
        if (side < 1 || glow.Length < GlowSize * GlowSize * 4 || ground.Length < width * height * 4) return;
        int left = (int)Math.Round(center.X - (side / 2)), top = (int)Math.Round(center.Y - (side / 2)), size = (int)Math.Round(side);
        for (var y = Math.Max(0, Math.Max(top, (int)inside.Top)); y < Math.Min(Math.Min(height, top + size), inside.Bottom); y++)
            for (var x = Math.Max(0, Math.Max(left, (int)inside.Left)); x < Math.Min(Math.Min(width, left + size), inside.Right); x++)
            {
                int to = ((y * width) + x) * 4, from = (((y - top) * GlowSize / size * GlowSize) + ((x - left) * GlowSize / size)) * 4;
                for (var c = 0; c < 3; c++) ground[to + c] = (byte)Math.Min(ground[to + 3], ground[to + c] + glow[from + c]);
            }
    }

    /// <summary>
    /// De 0 a 1, diferente em cada ponto e espalhado por igual. Entre dois tons vizinhos, uma parte dos pontos recebe um e o resto recebe o
    /// outro, na proporção certa: a passagem fica contínua, sem anéis.
    /// </summary>
    private static double Grain(int x, int y, int color)
    {
        var across = (0.06711056 * (x + (color * 47))) + (0.00583715 * (y + (color * 17)));
        var spread = 52.9829189 * (across - Math.Floor(across));
        return spread - Math.Floor(spread);
    }

    /// <summary>A parte da imagem que tem desenho, sem as sobras transparentes em volta. Nulo quando não há nada.</summary>
    public static (int X, int Y, int Width, int Height)? Drawn(ReadOnlySpan<byte> pixels, int width, int height)
    {
        int left = width, top = height, right = -1, bottom = -1;
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                if (pixels[(((y * width) + x) * 4) + 3] < 8) continue;
                (left, right, top, bottom) = (Math.Min(left, x), Math.Max(right, x), Math.Min(top, y), Math.Max(bottom, y));
            }

        return right < 0 ? null : (left, top, right - left + 1, bottom - top + 1);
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
