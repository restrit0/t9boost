using System.Globalization;
using System.IO.Compression;

namespace T9Boost.Core.Widgets;

/// <summary>
/// Diz qual cidade fica em um ponto, sem consultar a internet: a lista vai dentro do aplicativo. São todos os
/// municípios do Brasil e, no resto do mundo, as cidades do GeoNames com mais de 15 mil habitantes. É lida só na hora de procurar, e nada fica na memória.
/// </summary>
public static class CityIndex
{
    /// <summary>Mais longe que isso, dizer o nome de uma cidade seria inventar.</summary>
    private const double Farthest = 60;

    /// <summary>
    /// A cidade deste ponto, com as coordenadas dela, e não as do ponto: a posição exata não vai para lugar nenhum. Longe de todas, uma região de
    /// uns 10 km, sem nome.
    /// </summary>
    public static WeatherCity Nearest(double latitude, double longitude)
    {
        var (best, nearest) = (default(string), Farthest);
        var (bestLatitude, bestLongitude, bestScore) = (0.0, 0.0, double.MaxValue);
        using var stream = typeof(CityIndex).Assembly.GetManifestResourceStream("cidades.gz")!;
        using var reader = new StreamReader(new GZipStream(stream, CompressionMode.Decompress));
        while (reader.ReadLine() is { } line)
        {
            var fields = line.Split(';');
            var (y, x) = (double.Parse(fields[3], CultureInfo.InvariantCulture), double.Parse(fields[4], CultureInfo.InvariantCulture));
            if (Math.Abs(y - latitude) > 0.6) continue;
            var distance = Distance(latitude, longitude, y, x);
            if (distance > nearest) continue;
            // O centro de uma cidade grande fica longe dos bairros dela: o tamanho encurta a distância, sem passar por cima das vizinhas.
            var score = distance / (1 + Math.Log10(1 + double.Parse(fields[5], CultureInfo.InvariantCulture)));
            if (score >= bestScore) continue;
            (best, bestLatitude, bestLongitude, bestScore) = (line, y, x, score);
        }

        if (best is null) return new("Perto de você", "", Math.Round(latitude, 1), Math.Round(longitude, 1));
        var found = best.Split(';');
        return new(found[2], found[1].Length > 0 ? found[1] : Country(found[0]), bestLatitude, bestLongitude);
    }

    private static string Country(string code)
    {
        try
        {
            return new RegionInfo(code).NativeName;
        }
        catch (ArgumentException)
        {
            return "";
        }
    }

    /// <summary>Em quilômetros. Para distâncias curtas, a Terra plana basta.</summary>
    private static double Distance(double latitude, double longitude, double y, double x)
    {
        const double degree = 111.2;
        var across = Math.Abs(x - longitude);
        if (across > 180) across = 360 - across;
        across *= Math.Cos(latitude * Math.PI / 180);
        return degree * Math.Sqrt(((y - latitude) * (y - latitude)) + (across * across));
    }
}
