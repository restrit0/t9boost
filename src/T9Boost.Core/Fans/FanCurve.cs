namespace T9Boost.Core.Fans;

/// <param name="Percent">Porcentagem de controle (PWM ou tensão). Não é porcentagem de rotação.</param>
public sealed record FanPoint(double Celsius, double Percent);

public enum FanRole
{
    Processor,
    Case,

    /// <summary>Bomba de water cooler. O T9Boost nunca altera.</summary>
    Pump,
}

public enum FanSource
{
    Processor,
    Graphics,

    /// <summary>A mais quente entre processador e placa de vídeo.</summary>
    Hottest,
    Board,
}

public enum FanProfile
{
    /// <summary>Controle da placa-mãe, como configurado na BIOS.</summary>
    Bios,
    Silent,
    Balanced,
    Performance,
    Gaming,
    Custom,
}

/// <summary>Temperatura para velocidade, com interpolação entre os pontos.</summary>
public sealed record FanCurve(IReadOnlyList<FanPoint> Points)
{
    public const int MaximumPoints = 12;
    public const double MinimumCelsius = 20, MaximumCelsius = 100;

    /// <summary>Limite para o qual as curvas prontas foram escritas. Em outro processador elas acompanham o limite dele.</summary>
    private const double ReferenceLimit = 90;

    /// <summary>Menor valor aceito. Abaixo disso muitas ventoinhas param, e a do processador não pode parar.</summary>
    public static double Floor(FanRole role) => role == FanRole.Processor ? 30 : 20;

    public double At(double celsius)
    {
        if (celsius <= Points[0].Celsius) return Points[0].Percent;
        for (var i = 1; i < Points.Count; i++)
        {
            var (a, b) = (Points[i - 1], Points[i]);
            if (celsius <= b.Celsius) return a.Percent + (b.Percent - a.Percent) * (celsius - a.Celsius) / (b.Celsius - a.Celsius);
        }

        return Points[^1].Percent;
    }

    /// <summary>Motivo da recusa, pronto para o usuário; nulo quando a curva é segura.</summary>
    public string? Problem(FanRole role, double? limit = null)
    {
        if (Points.Count is < 2 or > MaximumPoints) return $"A curva precisa ter de 2 a {MaximumPoints} pontos.";
        if (Points.Any(p => !double.IsFinite(p.Celsius) || !double.IsFinite(p.Percent) || p.Celsius is < MinimumCelsius or > MaximumCelsius || p.Percent > 100)) return "Há um ponto fora do gráfico.";
        if (Points.Any(p => p.Percent < Floor(role))) return $"O mínimo é {Floor(role):0}%, para a ventoinha não parar.";
        for (var i = 1; i < Points.Count; i++)
        {
            if (Points[i].Celsius <= Points[i - 1].Celsius) return "Cada ponto precisa de uma temperatura maior que a do anterior.";
            if (Points[i].Percent < Points[i - 1].Percent) return "A velocidade não pode cair enquanto a temperatura sobe.";
        }

        var hot = (limit ?? ReferenceLimit) - FanEngine.FullSpeedMargin;
        return At(hot) < 80 ? $"A curva precisa chegar a pelo menos 80% até {hot:0} °C." : null;
    }

    /// <summary>Muda um ponto sem passar dos vizinhos: a curva continua sempre subindo.</summary>
    public FanCurve Move(int index, double celsius, double percent, FanRole role)
    {
        var (low, high) = (index > 0 ? Points[index - 1] : new(MinimumCelsius - 1, Floor(role)), index < Points.Count - 1 ? Points[index + 1] : new(MaximumCelsius + 1, 100));
        var moved = new FanPoint(Math.Clamp(Math.Round(celsius), low.Celsius + 1, high.Celsius - 1), Math.Clamp(Math.Round(percent), Math.Max(low.Percent, Floor(role)), high.Percent));
        return new([.. Points.Select((p, i) => i == index ? moved : p)]);
    }

    /// <summary>Ponto novo sobre a própria linha. Sem espaço ou no máximo de pontos, nada muda.</summary>
    public FanCurve Add(double celsius)
    {
        celsius = Math.Round(Math.Clamp(celsius, MinimumCelsius, MaximumCelsius));
        return Points.Count >= MaximumPoints || Points.Any(p => Math.Abs(p.Celsius - celsius) < 1) ? this : new([.. Points.Append(new(celsius, Math.Round(At(celsius)))).OrderBy(p => p.Celsius)]);
    }

    public FanCurve Remove(int index) => Points.Count <= 2 || index < 0 || index >= Points.Count ? this : new([.. Points.Where((_, i) => i != index)]);

    public static FanCurve Example { get; } = Of((30, 30), (40, 40), (50, 50), (60, 70), (70, 90), (80, 100));

    /// <summary>Curva pronta do perfil, ajustada ao limite térmico do processador.</summary>
    public static FanCurve For(FanProfile profile, FanRole role, double? limit)
    {
        var curve = profile switch
        {
            FanProfile.Silent => Of((40, 30), (60, 40), (70, 55), (78, 80), (85, 100)),
            FanProfile.Balanced => Of((40, 35), (55, 50), (65, 65), (75, 85), (82, 100)),
            FanProfile.Gaming => Of((40, 45), (55, 60), (65, 80), (75, 100)),
            FanProfile.Performance or FanProfile.Custom => Example,
            _ => throw new ArgumentOutOfRangeException(nameof(profile)),
        };
        var scale = Math.Clamp((limit ?? ReferenceLimit) / ReferenceLimit, 0.67, 1.15);
        return new([.. curve.Points.Select(p => new FanPoint(Math.Round(p.Celsius * scale), Math.Max(p.Percent, Floor(role))))]);
    }

    private static FanCurve Of(params (double Celsius, double Percent)[] points) => new([.. points.Select(p => new FanPoint(p.Celsius, p.Percent))]);

    public bool Equals(FanCurve? other) => other is not null && Points.SequenceEqual(other.Points);
    public override int GetHashCode() => Points.Aggregate(0, HashCode.Combine);
}
