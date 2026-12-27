namespace T9Boost.Core.Widgets;

/// <summary>
/// Céu desenhado por cálculo, sem nenhuma imagem pronta: o fundo com sol, lua e estrelas, uma faixa de nuvens que emenda nas laterais e uma de
/// chuva ou neve que emenda em cima e embaixo. Cada camada é pintada uma vez e depois só desliza. Pontos em azul, verde, vermelho e opacidade,
/// com a cor já multiplicada pela opacidade.
/// </summary>
public static class SkyPainter
{
    private readonly record struct Tone(double Red, double Green, double Blue)
    {
        public static Tone Of(int rgb) => new((rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255);
        public Tone To(Tone other, double part) => new(Red + ((other.Red - Red) * part), Green + ((other.Green - Green) * part), Blue + ((other.Blue - Blue) * part));
    }

    public static bool HasClouds(WeatherSky sky) => sky != WeatherSky.Clear;
    public static bool Falls(WeatherSky sky) => sky is WeatherSky.Rain or WeatherSky.Storm or WeatherSky.Snow;

    /// <summary>O que fica parado: a cor do céu e, quando aparecem, o sol ou a lua com as estrelas.</summary>
    public static byte[] Backdrop(int width, int height, WeatherSky sky, bool isDay)
    {
        var (top, bottom) = Colors(sky, isDay);
        var pixels = new byte[width * height * 4];
        var open = sky is WeatherSky.Clear or WeatherSky.PartlyCloudy;
        double sunX = width * 0.86, sunY = height * 0.16, reach = width * 0.95, moon = height * 0.13;
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var tone = top.To(bottom, Smooth((double)y / height));
                var away = Math.Sqrt(((x - sunX) * (x - sunX)) + ((y - sunY) * (y - sunY)));
                if (isDay && open)
                {
                    var glow = Math.Max(0, 1 - (away / reach));
                    tone = tone.To(Tone.Of(0xFFF6E2), Math.Min(1, (0.55 * Math.Pow(glow, 3.2)) + (0.9 * Math.Pow(Math.Max(0, 1 - (away / (height * 0.42))), 2.2))));
                }
                else if (!isDay && open)
                {
                    tone = tone.To(Tone.Of(0x9FB4DC), 0.34 * Math.Pow(Math.Max(0, 1 - (away / (height * 0.75))), 2.4));
                    // A parte escura da lua crescente é um segundo círculo, deslocado.
                    var lit = Math.Clamp(moon - away + 0.5, 0, 1) * Math.Clamp(Math.Sqrt(Square(x - sunX + (moon * 0.52)) + Square(y - sunY + (moon * 0.2))) - (moon * 0.92) + 0.5, 0, 1);
                    tone = tone.To(Tone.Of(0xF6F1E2), lit);
                }

                Put(pixels, ((y * width) + x) * 4, tone, 1);
            }
        }

        if (!isDay && open) Stars(pixels, width, height, sky == WeatherSky.Clear ? 70 : 34, sunX, sunY, moon * 2);
        return pixels;
    }

    /// <summary>Nuvens com volume. A borda esquerda continua na direita.</summary>
    public static byte[] Clouds(int width, int height, WeatherSky sky, bool isDay)
    {
        var pixels = new byte[width * height * 4];
        if (!HasClouds(sky)) return pixels;
        var (cover, softness, most) = sky switch
        {
            WeatherSky.PartlyCloudy => (0.50, 0.26, 0.96), WeatherSky.Fog => (0.30, 0.55, 0.62), WeatherSky.Snow => (0.36, 0.42, 0.9), _ => (0.34, 0.42, 0.96),
        };
        var (light, dark) = sky switch
        {
            WeatherSky.PartlyCloudy => isDay ? (0xFFFFFF, 0xA9BBD3) : (0x8492AE, 0x2A3348), WeatherSky.Storm => isDay ? (0x8D97A6, 0x2B323E) : (0x5B6475, 0x12161E),
            WeatherSky.Rain => isDay ? (0xB3BCC8, 0x56616F) : (0x626C7E, 0x1A202B), WeatherSky.Snow or WeatherSky.Fog => isDay ? (0xF4F7FA, 0xAEB9C5) : (0x8A93A3, 0x3B4350),
            _ => isDay ? (0xD9DEE4, 0x7C8793) : (0x6C7587, 0x222834),
        };
        var (bright, shadow) = (Tone.Of(light), Tone.Of(dark));
        const int cells = 4;
        var density = new double[width * height];
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                // Mais largas do que altas, e torcidas por outra camada de ruído para não parecerem manchas redondas.
                double u = (double)x / width * cells, v = (double)y / width * cells * 1.7;
                var bend = Cloudy(u + 1.7, v + 9.2, cells, 3) - 0.5;
                density[(y * width) + x] = Cloudy(u + (bend * 0.9), v + (bend * 0.7) + 3.1, cells, 6);
            }

        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var here = density[(y * width) + x];
                var alpha = Smooth((here - cover) / softness) * most;
                if (sky == WeatherSky.PartlyCloudy) alpha *= Smooth(((double)y / height * 1.5) + 0.1); // O sol fica descoberto no alto.
                // Claro em cima, onde a luz bate, e escuro embaixo, onde a própria nuvem faz sombra.
                var above = density[(Math.Max(0, y - (height / 18)) * width) + ((x + (width / 60)) % width)];
                var lit = Math.Clamp(0.62 + ((here - above) * 3.4) - ((here - cover) * 0.7), 0, 1);
                Put(pixels, ((y * width) + x) * 4, shadow.To(bright, lit), alpha);
            }

        return pixels;
    }

    /// <summary>Riscos de chuva ou flocos de neve. A borda de cima continua na de baixo.</summary>
    public static byte[] Falling(int width, int height, WeatherSky sky)
    {
        var alpha = new double[width * height];
        if (!Falls(sky)) return new byte[width * height * 4];
        var random = new Random(7);
        var snow = sky == WeatherSky.Snow;
        for (var i = 0; i < width * height / (snow ? 620 : 420); i++)
        {
            double x = random.NextDouble() * width, y = random.NextDouble() * height, near = random.NextDouble();
            if (snow)
            {
                var radius = 0.8 + (near * 1.5);
                for (var dy = -3; dy <= 3; dy++)
                    for (var dx = -3; dx <= 3; dx++) Add(x + dx, y + dy, Math.Clamp(radius + 0.5 - Math.Sqrt((dx * dx) + (dy * dy)), 0, 1) * (0.35 + (near * 0.5)));
                continue;
            }

            var length = 9 + (near * 17);
            for (var step = 0.0; step < length; step++) Add(x - (step * 0.16), y + step, (0.10 + (near * 0.26)) * Math.Sin(Math.PI * step / length));
        }

        var pixels = new byte[width * height * 4];
        for (var i = 0; i < alpha.Length; i++) Put(pixels, i * 4, new(235, 242, 252), Math.Min(0.85, alpha[i]));
        return pixels;

        void Add(double x, double y, double value)
        {
            // Dividido entre os dois pontos vizinhos, para o risco inclinado não ficar serrilhado.
            var left = (int)Math.Floor(x);
            var part = x - left;
            var row = (((int)Math.Floor(y) % height) + height) % height * width;
            alpha[row + (((left % width) + width) % width)] += value * (1 - part);
            alpha[row + ((((left + 1) % width) + width) % width)] += value * part;
        }
    }

    private static (Tone Top, Tone Bottom) Colors(WeatherSky sky, bool isDay)
    {
        var (top, bottom) = (sky, isDay) switch
        {
            (WeatherSky.Clear, true) => (0x2F74B8, 0x86B6DE), (WeatherSky.Clear, false) => (0x0A1226, 0x2A3A60),
            (WeatherSky.PartlyCloudy, true) => (0x3A79B8, 0x8FB4D8), (WeatherSky.PartlyCloudy, false) => (0x0D152A, 0x2C3854),
            (WeatherSky.Cloudy, true) => (0x6F7D8C, 0x98A3AE), (WeatherSky.Cloudy, false) => (0x181D28, 0x363F4E),
            (WeatherSky.Fog, true) => (0x8D98A3, 0xB4BCC4), (WeatherSky.Fog, false) => (0x262B35, 0x474E5A),
            (WeatherSky.Rain, true) => (0x4A5665, 0x78848F), (WeatherSky.Rain, false) => (0x121722, 0x2C3442),
            (WeatherSky.Snow, true) => (0x8696A8, 0xBECAD6), (WeatherSky.Snow, false) => (0x222A39, 0x4A5567),
            (WeatherSky.Storm, true) => (0x2F3744, 0x565F6E), _ => (0x0B0E16, 0x232935),
        };
        return (Tone.Of(top), Tone.Of(bottom));
    }

    private static void Stars(byte[] pixels, int width, int height, int count, double moonX, double moonY, double clear)
    {
        var random = new Random(11);
        for (var i = 0; i < count; i++)
        {
            int x = random.Next(1, width - 1), y = random.Next(1, (int)(height * 0.8));
            var light = 0.25 + (random.NextDouble() * 0.7);
            if (Math.Sqrt(Square(x - moonX) + Square(y - moonY)) < clear) continue;
            Mix(x, y, light);
            if (light < 0.8) continue;
            foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) }) Mix(x + dx, y + dy, light * 0.3);
        }

        void Mix(int x, int y, double part)
        {
            for (var (c, at) = (0, ((y * width) + x) * 4); c < 3; c++) pixels[at + c] = (byte)(pixels[at + c] + ((255 - pixels[at + c]) * part));
        }
    }

    /// <summary>Ruído suave em várias escalas, de 0 a 1, que se repete a cada <paramref name="period"/> na horizontal.</summary>
    private static double Cloudy(double x, double y, int period, int octaves)
    {
        double sum = 0, size = 0.5, total = 0;
        for (var i = 0; i < octaves; i++)
        {
            sum += Noise(x, y + (i * 17.3), period) * size;
            total += size;
            (x, y, period, size) = (x * 2, y * 2, period * 2, size * 0.52);
        }

        return sum / total;
    }

    private static double Noise(double x, double y, int period)
    {
        int left = (int)Math.Floor(x), top = (int)Math.Floor(y);
        double u = Smooth(x - left), v = Smooth(y - top);
        var upper = Point(left, top) + ((Point(left + 1, top) - Point(left, top)) * u);
        var lower = Point(left, top + 1) + ((Point(left + 1, top + 1) - Point(left, top + 1)) * u);
        return upper + ((lower - upper) * v);

        double Point(int px, int py)
        {
            var hash = unchecked((uint)((((px % period) + period) % period * 374761393) + (py * 668265263) + (period * 69069)));
            hash = unchecked((hash ^ (hash >> 13)) * 1274126177);
            return ((hash ^ (hash >> 16)) & 0xFFFF) / 65535.0;
        }
    }

    private static double Smooth(double value) => Math.Clamp(value, 0, 1) is var t ? t * t * (3 - (2 * t)) : 0;
    private static double Square(double value) => value * value;

    private static void Put(byte[] pixels, int at, Tone tone, double alpha)
    {
        pixels[at] = (byte)(tone.Blue * alpha);
        pixels[at + 1] = (byte)(tone.Green * alpha);
        pixels[at + 2] = (byte)(tone.Red * alpha);
        pixels[at + 3] = (byte)(255 * alpha);
    }
}
