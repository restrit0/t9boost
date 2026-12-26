namespace T9Boost.Core.Experience;

/// <summary>Imagem BGRA de 32 bits, sem espaço entre as linhas.</summary>
public sealed record Pixels(byte[] Data, int Width, int Height)
{
    public int Stride => Width * 4;

    /// <summary>Um pedaço da imagem. O que passar da borda repete a última linha ou coluna.</summary>
    public Pixels Crop(int left, int top, int width, int height)
    {
        var data = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
                Data.AsSpan(((Math.Clamp(top + y, 0, Height - 1) * Width) + Math.Clamp(left + x, 0, Width - 1)) * 4, 4).CopyTo(data.AsSpan(((y * width) + x) * 4));
        return new(data, width, height);
    }
}

/// <summary>
/// O vidro líquido: o que está atrás aparece desfocado, com a cor avivada e dobrado perto das bordas, como em uma lente. É calculado uma
/// única vez por abertura, em uma imagem pequena, sem usar a placa de vídeo.
/// </summary>
public static class LiquidGlass
{
    private const double Vividness = 1.3;

    /// <param name="margin">Faixa em volta da superfície, capturada junto para a borda ter o que dobrar.</param>
    /// <param name="radius">Desfoque, arredondamento e margem em pixels desta imagem.</param>
    /// <param name="bend">Força da lente, de 0 a 1.</param>
    /// <returns>A imagem sem a margem.</returns>
    public static Pixels Render(Pixels source, int margin, int radius, int corner, double bend)
    {
        int width = source.Width - (2 * margin), height = source.Height - (2 * margin);
        if (width <= 0 || height <= 0 || source.Data.Length < source.Stride * source.Height) throw new ArgumentException("Imagem menor do que a margem.", nameof(source));
        var soft = Blur(source, radius);
        var result = new byte[width * height * 4];
        // A lente ocupa uma faixa fina; por dentro dela o vidro é plano.
        var band = Math.Max(1.0, Math.Min(Math.Min(width, height) / 2.0, margin * 1.6));
        corner = Math.Min(corner, Math.Min(width, height) / 2);
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                double fromX = x + margin, fromY = y + margin;
                var (inside, normalX, normalY) = Edge(x + 0.5, y + 0.5, width, height, corner);
                if (bend > 0 && inside < band)
                {
                    var t = 1 - (Math.Max(0, inside) / band);
                    var shift = bend * margin * (1 - Math.Sqrt(1 - (t * t)));
                    fromX += normalX * shift;
                    fromY += normalY * shift;
                }

                Sample(soft, fromX, fromY, result, ((y * width) + x) * 4);
            }

        return new(result, width, height);
    }

    /// <summary>Luz média de 0 a 1, na escala linear em que o contraste é calculado.</summary>
    public static double Luminance(Pixels image)
    {
        double total = 0;
        var count = image.Width * image.Height;
        for (var i = 0; i < count * 4; i += 4) total += Luminance(image.Data[i + 2], image.Data[i + 1], image.Data[i]);
        return count == 0 ? 0 : total / count;
    }

    public static double Luminance(byte red, byte green, byte blue) => (0.2126 * Linear[red]) + (0.7152 * Linear[green]) + (0.0722 * Linear[blue]);

    /// <summary>Texto claro ou escuro sobre este fundo: o que tiver mais contraste, sempre acima de 4,5 para 1 em relação à média do fundo.</summary>
    public static bool NeedsLightText(double luminance) => luminance < 0.179;

    /// <summary>Luz do fundo depois da cor da superfície, na opacidade escolhida.</summary>
    public static double Tinted(double backdrop, double tint, double opacity) => (backdrop * (1 - opacity)) + (tint * opacity);

    private static readonly double[] Linear = [.. Enumerable.Range(0, 256).Select(v => v / 255.0).Select(v => v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4))];

    /// <summary>Distância até a borda do retângulo arredondado, para dentro, e a direção que aponta para fora.</summary>
    private static (double Inside, double X, double Y) Edge(double x, double y, int width, int height, int corner)
    {
        double left = x - corner, right = x - (width - corner), top = y - corner, bottom = y - (height - corner);
        var dx = left < 0 ? left : right > 0 ? right : 0;
        var dy = top < 0 ? top : bottom > 0 ? bottom : 0;
        if (dx != 0 && dy != 0)
        {
            var distance = Math.Sqrt((dx * dx) + (dy * dy));
            return (corner - distance, dx / distance, dy / distance);
        }

        double toLeft = x, toRight = width - x, toTop = y, toBottom = height - y;
        var nearest = Math.Min(Math.Min(toLeft, toRight), Math.Min(toTop, toBottom));
        return nearest == toLeft ? (nearest, -1, 0) : nearest == toRight ? (nearest, 1, 0) : nearest == toTop ? (nearest, 0, -1) : (nearest, 0, 1);
    }

    private static void Sample(Pixels image, double x, double y, byte[] target, int at)
    {
        x = Math.Clamp(x, 0, image.Width - 1);
        y = Math.Clamp(y, 0, image.Height - 1);
        int left = (int)x, top = (int)y, right = Math.Min(left + 1, image.Width - 1), bottom = Math.Min(top + 1, image.Height - 1);
        double alongX = x - left, alongY = y - top;
        Span<double> color = stackalloc double[3];
        for (var c = 0; c < 3; c++)
        {
            double At(int px, int py) => image.Data[(((py * image.Width) + px) * 4) + c];
            var upper = At(left, top) + ((At(right, top) - At(left, top)) * alongX);
            var lower = At(left, bottom) + ((At(right, bottom) - At(left, bottom)) * alongX);
            color[c] = upper + ((lower - upper) * alongY);
        }

        var gray = (color[0] * 0.0722) + (color[1] * 0.7152) + (color[2] * 0.2126);
        for (var c = 0; c < 3; c++) target[at + c] = (byte)Math.Clamp(Math.Round(gray + ((color[c] - gray) * Vividness)), 0, 255);
        target[at + 3] = 255;
    }

    /// <summary>Três médias seguidas equivalem, na prática, ao desfoque gaussiano, com custo que não depende do raio.</summary>
    internal static Pixels Blur(Pixels source, int radius)
    {
        var data = (byte[])source.Data.Clone();
        var box = Math.Clamp((int)Math.Round(radius * 0.6), 0, (Math.Min(source.Width, source.Height) - 1) / 2);
        if (box == 0) return source with { Data = data };
        var other = new byte[data.Length];
        for (var pass = 0; pass < 3; pass++)
        {
            for (var y = 0; y < source.Height; y++) Line(data, other, y * source.Stride, 4, source.Width, box);
            for (var x = 0; x < source.Width; x++) Line(other, data, x * 4, source.Stride, source.Height, box);
        }

        return source with { Data = data };
    }

    private static void Line(byte[] from, byte[] to, int start, int step, int length, int box)
    {
        var window = (2 * box) + 1;
        for (var c = 0; c < 4; c++)
        {
            var sum = 0;
            for (var i = -box; i <= box; i++) sum += from[start + (Math.Clamp(i, 0, length - 1) * step) + c];
            for (var i = 0; i < length; i++)
            {
                to[start + (i * step) + c] = (byte)((sum + (window / 2)) / window);
                sum += from[start + (Math.Min(i + box + 1, length - 1) * step) + c] - from[start + (Math.Max(i - box, 0) * step) + c];
            }
        }
    }
}
