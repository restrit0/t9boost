namespace T9Boost.Core.Common;

/// <summary>
/// Curva de um movimento, com os mesmos quatro números que o compositor do Windows recebe (cubic-bezier). Serve para saber, sem perguntar a ele,
/// onde o movimento está em cada momento.
/// </summary>
public readonly record struct Curve(float X1, float Y1, float X2, float Y2)
{
    /// <summary>Rápido no começo e cada vez mais devagar até parar.</summary>
    public static readonly Curve Arrive = new(0.16f, 1f, 0.3f, 1f);

    /// <summary>Aparece depressa, sem corte.</summary>
    public static readonly Curve Appear = new(0.25f, 0.46f, 0.45f, 0.94f);

    /// <summary>Começa devagar e acelera, como o que vai embora.</summary>
    public static readonly Curve Depart = new(0.4f, 0f, 1f, 1f);

    /// <summary>Quanto do caminho já foi feito, de 0 a 1, neste ponto do tempo, também de 0 a 1.</summary>
    public double At(double time)
    {
        if (time <= 0) return 0;
        if (time >= 1) return 1;
        double low = 0, high = 1;
        for (var i = 0; i < 24; i++)
        {
            var middle = (low + high) / 2;
            if (On(X1, X2, middle) < time) low = middle;
            else high = middle;
        }

        return On(Y1, Y2, (low + high) / 2);
    }

    private static double On(double first, double second, double t) => (3 * (1 - t) * (1 - t) * t * first) + (3 * (1 - t) * t * t * second) + (t * t * t);
}
