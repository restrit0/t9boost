namespace T9Boost.Core.Cursors;

public enum CursorStyle
{
    Windows,
    MacOS,
    Dark,
    Light,
    Minimal,
    T9,
}

/// <summary>
/// Cursores desenhados pelo próprio T9Boost, por cálculo de distância até formas simples: não há arquivos de terceiros nem imagens prontas,
/// e cada tamanho sai nítido. O estilo do Windows não passa por aqui, porque usa os arquivos do próprio sistema.
/// </summary>
public static class CursorArt
{
    /// <summary>Muda sempre que o desenho muda, para os arquivos gerados antes serem refeitos.</summary>
    public const int Revision = 1;

    private const int Frames = 18, Rate = 3;
    private const double Grid = 32;
    private static readonly int[] Sizes = [32, 48, 64, 96, 128], AnimatedSizes = [32, 48, 64, 96];

    private readonly record struct Ink(double R, double G, double B, double A = 1)
    {
        public static Ink Of(uint rgb, double alpha = 1) => new(((rgb >> 16) & 255) / 255.0, ((rgb >> 8) & 255) / 255.0, (rgb & 255) / 255.0, alpha);
    }

    /// <param name="Tail">Seta com cabo.</param>
    private sealed record Look(Ink Fill, Ink Outline, double Width, Ink Accent, Ink Stop, double Shadow, bool Tail, bool Slim);

    private static Look LookOf(CursorStyle style) => style switch
    {
        CursorStyle.MacOS => new(Ink.Of(0x000000), Ink.Of(0xFFFFFF), 1.5, Ink.Of(0x0A84FF), Ink.Of(0xE5383B), 0.35, Tail: true, Slim: false),
        CursorStyle.Dark => new(Ink.Of(0x17181C), Ink.Of(0xC9CDD6), 1.1, Ink.Of(0x2F3644), Ink.Of(0xE5484D), 0.25, Tail: false, Slim: false),
        CursorStyle.Light => new(Ink.Of(0xFFFFFF), Ink.Of(0x3A3F4B), 1.1, Ink.Of(0xB4C9FF), Ink.Of(0xD92D32), 0.25, Tail: false, Slim: false),
        CursorStyle.Minimal => new(Ink.Of(0xFFFFFF), Ink.Of(0x111318), 0.9, Ink.Of(0xFFFFFF), Ink.Of(0xFFFFFF), 0, Tail: false, Slim: true),
        CursorStyle.T9 => new(Ink.Of(0x2B8CFF), Ink.Of(0xFFFFFF), 1.3, Ink.Of(0x2B8CFF), Ink.Of(0xE5484D), 0.35, Tail: false, Slim: false),
        _ => throw new ArgumentOutOfRangeException(nameof(style)),
    };

    public static bool IsAnimated(CursorRole role) => role is CursorRole.Wait or CursorRole.AppStarting;

    /// <summary>O arquivo completo de um estado: .ani para os que giram, .cur para os demais.</summary>
    public static byte[] Create(CursorStyle style, CursorRole role) => IsAnimated(role)
        ? CursorFile.WriteAnimated([.. Enumerable.Range(0, Frames).Select(f => CursorFile.Write([.. AnimatedSizes.Select(s => Render(style, role, s, (double)f / Frames))]))], Rate)
        : CursorFile.Write([.. Sizes.Select(s => Render(style, role, s))]);

    /// <param name="turn">Posição na volta, de 0 a 1, para os que giram.</param>
    public static CursorImage Render(CursorStyle style, CursorRole role, int size, double turn = 0)
    {
        var look = LookOf(style);
        var (layers, hotX, hotY) = Draw(look, role, turn);
        var pixels = new byte[size * size * 4];
        double unit = Grid / size;
        for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
            {
                double px = (x + 0.5) * unit, py = (y + 0.5) * unit, r = 0, g = 0, b = 0, a = 0;
                foreach (var (shape, fill, outline, width, shadow) in layers)
                {
                    if (shadow > 0) Over(new(0, 0, 0), shadow * Math.Pow(Math.Clamp(1 - ((shape(px - 0.6, py - 1.2) - width + 0.4) / 2.6), 0, 1), 2));
                    var distance = shape(px, py);
                    if (width > 0) Over(outline, Math.Clamp(0.5 - ((distance - width) / unit), 0, 1));
                    Over(fill, Math.Clamp(0.5 - (distance / unit), 0, 1));
                }

                if (a <= 0.002) continue;
                var i = ((y * size) + x) * 4;
                (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = (Byte(b / a), Byte(g / a), Byte(r / a), Byte(a));

                void Over(Ink ink, double coverage)
                {
                    var alpha = ink.A * coverage;
                    (r, g, b, a) = ((ink.R * alpha) + (r * (1 - alpha)), (ink.G * alpha) + (g * (1 - alpha)), (ink.B * alpha) + (b * (1 - alpha)), alpha + (a * (1 - alpha)));
                }
            }

        return new(size, pixels, (int)Math.Min(size - 1, hotX / unit), (int)Math.Min(size - 1, hotY / unit));

        static byte Byte(double value) => (byte)Math.Clamp(Math.Round(value * 255), 0, 255);
    }

    /// <summary>Distância até a borda da forma, negativa por dentro.</summary>
    private delegate double Shape(double x, double y);

    private readonly record struct Layer(Shape Shape, Ink Fill, Ink Outline, double Width, double Shadow);

    private static (List<Layer> Layers, double HotX, double HotY) Draw(Look look, CursorRole role, double turn)
    {
        var thin = look.Slim ? 0.7 : 1.05;
        Layer Solid(Shape shape, Ink? fill = null) => new(shape, fill ?? look.Fill, look.Outline, look.Width, look.Shadow);
        Layer Flat(Shape shape, Ink fill) => new(shape, fill, default, 0, 0);
        switch (role)
        {
            case CursorRole.Arrow: return ([Solid(Arrow(look))], 5, 3);
            case CursorRole.Hand:
                var hand = Union(Line(11.5, 6, 11.5, 18, 1.9), Line(15.3, 13, 15.3, 18, 1.9), Line(19, 14, 19, 19, 1.85), Line(22.5, 15.6, 22.5, 20, 1.7), Line(7, 17.4, 11, 22, 1.75), Rounded(Polygon(11.2, 15, 22.6, 17.4, 22.6, 21.5, 20.6, 26.4, 12.6, 26.4, 8.6, 20.8), 1.4));
                List<Layer> layers = [Solid(hand)];
                foreach (var x in new[] { 13.4, 17.2, 20.8 }) layers.Add(Flat(Line(x, 15.6, x, 19, 0.32), look.Outline with { A = look.Slim ? 0.45 : 0.7 }));
                return (layers, 11.5, 4.5);
            case CursorRole.IBeam:
                return ([Solid(Union(Line(16, 7.4, 16, 24.6, thin * 0.75), Line(16, 7.6, 13, 5.8, thin * 0.75), Line(16, 7.6, 19, 5.8, thin * 0.75), Line(16, 24.4, 13, 26.2, thin * 0.75), Line(16, 24.4, 19, 26.2, thin * 0.75)))], 16, 16);
            case CursorRole.Crosshair:
                return ([Solid(Union(Line(16, 5, 16, 13, thin * 0.75), Line(16, 19, 16, 27, thin * 0.75), Line(5, 16, 13, 16, thin * 0.75), Line(19, 16, 27, 16, thin * 0.75), Line(16, 16, 16, 16, thin * 0.8)))], 16, 16);
            case CursorRole.SizeNS: return ([Solid(Double(0, look.Slim))], 16, 16);
            case CursorRole.SizeWE: return ([Solid(Double(90, look.Slim))], 16, 16);
            case CursorRole.SizeNWSE: return ([Solid(Double(135, look.Slim))], 16, 16);
            case CursorRole.SizeNESW: return ([Solid(Double(45, look.Slim))], 16, 16);
            case CursorRole.SizeAll: return ([Solid(Union(Double(0, look.Slim), Double(90, look.Slim)))], 16, 16);
            case CursorRole.No:
                return ([Solid(Union(Ring(16, 16, 9, look.Slim ? 1 : 1.5), Line(9.7, 9.7, 22.3, 22.3, look.Slim ? 1 : 1.5)), look.Stop)], 16, 16);
            case CursorRole.Wait: return ([.. Spinner(look, 16, 16, 9, look.Slim ? 1.1 : 1.7, turn)], 16, 16);
            case CursorRole.AppStarting: return ([Solid(Arrow(look)), .. Spinner(look, 25, 23.5, 4.6, look.Slim ? 0.75 : 1.05, turn)], 5, 3);
            case CursorRole.Help:
                return ([Solid(Arrow(look)), Solid(Union(Arc(25, 18.6, 2.9, 0.85, -170, 235), Line(25, 21.6, 25, 23.4, 0.85), Line(25, 26.4, 25, 26.4, 1.1)))], 5, 3);
            case CursorRole.NWPen:
                var pen = Rounded(Polygon(5.5, 26.5, 7.3, 20.2, 20.6, 6.9, 25.1, 11.4, 11.8, 24.7), 0.5);
                return ([Solid(pen), Flat(Line(18.4, 9.4, 22.6, 13.6, 0.35), look.Outline), Flat(Polygon(5.6, 26.4, 6.4, 23.4, 8.6, 25.6), look.Outline)], 5, 27);
            case CursorRole.UpArrow:
                return ([Solid(Union(Rounded(Polygon(16, 4.6, 21.6, 11.6, 10.4, 11.6), 0.7), Line(16, 10, 16, 26, look.Slim ? 1 : 1.6)))], 16, 4);
            case CursorRole.Pin:
                return ([Solid(Arrow(look)), Solid(Union((x, y) => Math.Sqrt(Square(x - 25) + Square(y - 19.4)) - 3.7, Rounded(Polygon(21.7, 21, 28.3, 21, 25, 27.4), 0.3)), look.Accent), Flat((x, y) => Math.Sqrt(Square(x - 25) + Square(y - 19.4)) - 1.3, look.Outline)], 5, 3);
            default:
                return ([Solid(Arrow(look)), Solid(Union((x, y) => Math.Sqrt(Square(x - 25) + Square(y - 18)) - 2.3, Rounded(Polygon(21.9, 26, 21.9, 24.4, 23.4, 22.6, 26.6, 22.6, 28.1, 24.4, 28.1, 26), 0.7)), look.Accent)], 5, 3);
        }
    }

    private static Shape Arrow(Look look) => look.Tail ? Polygon(5, 3, 5, 22.4, 9.5, 18.3, 12.4, 25, 15.4, 23.7, 12.5, 17.1, 18.8, 17.1)
        : look.Slim ? Rounded(Polygon(5.4, 3.4, 10.6, 19.6, 13.2, 11.8, 21, 9.2), 0.5) : Rounded(Polygon(5.6, 4, 5.6, 21.4, 10.2, 16.9, 17.4, 16.9), 0.8);

    /// <summary>Trilho discreto com um arco girando por cima.</summary>
    private static IEnumerable<Layer> Spinner(Look look, double x, double y, double radius, double width, double turn)
    {
        yield return new(Ring(x, y, radius, width), look.Slim ? look.Outline : Mix(look.Fill, look.Outline, 0.8), look.Outline, look.Width * 0.8, look.Shadow);
        yield return new(Arc(x, y, radius, width, (turn * 360) - 90, 110), look.Accent, default, 0, 0);
    }

    private static Ink Mix(Ink a, Ink b, double t) => new(a.R + ((b.R - a.R) * t), a.G + ((b.G - a.G) * t), a.B + ((b.B - a.B) * t));

    /// <summary>Seta dupla girada em torno do centro.</summary>
    private static Shape Double(double degrees, bool slim)
    {
        var shape = Union(Line(16, 9, 16, 23, slim ? 0.85 : 1.35), Rounded(Polygon(16, 5, 20.2, 10.4, 11.8, 10.4), 0.6), Rounded(Polygon(16, 27, 20.2, 21.6, 11.8, 21.6), 0.6));
        var (sin, cos) = Math.SinCos(degrees * Math.PI / 180);
        return (x, y) => shape(16 + ((x - 16) * cos) + ((y - 16) * sin), 16 - ((x - 16) * sin) + ((y - 16) * cos));
    }

    private static double Square(double value) => value * value;
    private static Shape Union(params Shape[] shapes) => (x, y) => shapes.Min(s => s(x, y));
    private static Shape Rounded(Shape shape, double radius) => (x, y) => shape(x, y) - radius;
    private static Shape Line(double x1, double y1, double x2, double y2, double radius) => (x, y) => Math.Sqrt(ToSegment(x, y, x1, y1, x2, y2)) - radius;
    private static Shape Ring(double cx, double cy, double radius, double width) => (x, y) => Math.Abs(Math.Sqrt(Square(x - cx) + Square(y - cy)) - radius) - width;

    /// <summary>Arco com pontas redondas. Ângulos em graus, no sentido horário a partir da direita.</summary>
    private static Shape Arc(double cx, double cy, double radius, double width, double start, double sweep)
    {
        double from = start * Math.PI / 180, length = sweep * Math.PI / 180;
        var ends = Union(End(from), End(from + length));
        return (x, y) =>
        {
            var angle = (Math.Atan2(y - cy, x - cx) - from) % (2 * Math.PI);
            if (angle < 0) angle += 2 * Math.PI;
            return angle <= length ? Math.Abs(Math.Sqrt(Square(x - cx) + Square(y - cy)) - radius) - width : ends(x, y);
        };

        Shape End(double angle)
        {
            double x = cx + (radius * Math.Cos(angle)), y = cy + (radius * Math.Sin(angle));
            return Line(x, y, x, y, width);
        }
    }

    private static Shape Polygon(params double[] points) => (x, y) =>
    {
        var nearest = double.MaxValue;
        var inside = false;
        for (int i = 0, j = points.Length - 2; i < points.Length; j = i, i += 2)
        {
            double xi = points[i], yi = points[i + 1], xj = points[j], yj = points[j + 1];
            nearest = Math.Min(nearest, ToSegment(x, y, xi, yi, xj, yj));
            if (yi > y != yj > y && x < ((xj - xi) * (y - yi) / (yj - yi)) + xi) inside = !inside;
        }

        return inside ? -Math.Sqrt(nearest) : Math.Sqrt(nearest);
    };

    private static double ToSegment(double x, double y, double x1, double y1, double x2, double y2)
    {
        double dx = x2 - x1, dy = y2 - y1, length = Square(dx) + Square(dy);
        var t = length > 0 ? Math.Clamp((((x - x1) * dx) + ((y - y1) * dy)) / length, 0, 1) : 0;
        return Square(x - x1 - (t * dx)) + Square(y - y1 - (t * dy));
    }
}
