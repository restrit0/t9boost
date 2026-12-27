using System.Globalization;
using T9Boost.Core.Performance;

namespace T9Boost.Core.Widgets;

public enum WidgetKind
{
    Clock,
    Weekday,
    Date,
    Calendar,
    Weather,
    Notes,
    Cpu,
    CpuTemperature,
    Memory,
    Gpu,
    Storage,
    Network,
    Fans,
    Media,
}

/// <summary>Aparência e lugar de um widget. Vazio em fonte, cor ou monitor usa o padrão.</summary>
public sealed record WidgetSettings
{
    public const int MinimumScale = 50, MaximumScale = 300;

    public bool Enabled { get; init; }
    public string Monitor { get; init; } = "";

    /// <summary>Posição em proporção do espaço livre da área útil, para valer em qualquer resolução.</summary>
    public double X { get; init; }
    public double Y { get; init; }

    /// <summary>Tamanho do widget inteiro, em porcentagem. É o que muda ao arrastar o canto.</summary>
    public int Scale { get; init; } = 100;

    /// <summary>Só das anotações, que crescem para caber mais texto.</summary>
    public int Width { get; init; } = 268;
    public int Height { get; init; } = 190;
    public string Font { get; init; } = "";

    /// <summary>Tamanho do texto dentro do widget, em porcentagem.</summary>
    public int TextSize { get; init; } = 100;
    public string Color { get; init; } = "";
    public string Accent { get; init; } = "";
    public int Opacity { get; init; } = 100;
    public bool Glass { get; init; } = true;
    public int Border { get; init; } = 1;
    public int Radius { get; init; } = 18;
    public bool Locked { get; init; }

    public WidgetSettings Normalize() => this with
    {
        Monitor = Monitor ?? "", Font = Font ?? "", X = Fraction(X), Y = Fraction(Y), Scale = Math.Clamp(Scale, MinimumScale, MaximumScale), Width = Math.Clamp(Width, 160, 800), Height = Math.Clamp(Height, 90, 800),
        TextSize = Math.Clamp(TextSize, 70, 150), Color = IsColor(Color) ? Color : "", Accent = IsColor(Accent) ? Accent : "", Opacity = Math.Clamp(Opacity, 20, 100), Border = Math.Clamp(Border, 0, 3), Radius = Math.Clamp(Radius, 0, 40),
    };

    /// <summary>Somente o formato #RRGGBB.</summary>
    public static bool IsColor(string? text) => text is { Length: 7 } && text[0] == '#' && int.TryParse(text.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out _);

    private static double Fraction(double value) => double.IsFinite(value) ? Math.Clamp(value, 0, 1) : 0;
}

/// <summary>Cidade reconhecida pelo Windows ou escolhida na busca. As coordenadas dela são as únicas informações enviadas ao serviço de previsão.</summary>
public sealed record WeatherCity(string Name, string Region, double Latitude, double Longitude);

public sealed record DesktopSettings
{
    public const string NotesPlaceholder = "Clique para anotar";

    public bool Enabled { get; init; }
    public bool LowPower { get; init; }
    public bool HideInGames { get; init; } = true;

    /// <summary>Os widgets já foram distribuídos na tela deste computador.</summary>
    public bool Arranged { get; init; }
    public WeatherCity? City { get; init; }

    /// <summary>A cidade é reconhecida sozinha, pela localização do Windows. Escolher ou esquecer uma cidade desliga.</summary>
    public bool FindsCity { get; init; } = true;

    /// <summary>A cidade atual foi reconhecida, e não escolhida: só ela pode ser trocada sozinha.</summary>
    public bool IsCityFound { get; init; }

    public DesktopSettings Choose(WeatherCity? city) => this with { City = city, FindsCity = false, IsCityFound = false };
    public DesktopSettings Recognize(WeatherCity city) => WantsCity ? this with { City = city, IsCityFound = true } : this;

    /// <summary>Uma cidade escolhida à mão, inclusive em versões anteriores, nunca é trocada.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool WantsCity => FindsCity && (City is null || IsCityFound);

    /// <summary>Por nome do widget, para uma versão antiga ignorar os que não conhece.</summary>
    public IReadOnlyDictionary<string, WidgetSettings> Items { get; init; } = Enum.GetValues<WidgetKind>().ToDictionary(k => k.ToString(), Default);

    public WidgetSettings Of(WidgetKind kind) => (Items.TryGetValue(kind.ToString(), out var saved) && saved is not null ? saved : Default(kind)).Normalize();

    public DesktopSettings With(WidgetKind kind, Func<WidgetSettings, WidgetSettings> change) =>
        this with { Items = new Dictionary<string, WidgetSettings>(Items) { [kind.ToString()] = change(Of(kind)).Normalize() } };

    /// <summary>Data, relógio e dia da semana ficam soltos sobre o papel de parede; os demais têm fundo de vidro.</summary>
    public static WidgetSettings Default(WidgetKind kind)
    {
        var loose = kind is WidgetKind.Clock or WidgetKind.Weekday or WidgetKind.Date;
        return new()
        {
            Enabled = loose || kind is WidgetKind.Calendar or WidgetKind.Cpu or WidgetKind.CpuTemperature or WidgetKind.Memory or WidgetKind.Gpu,
            Glass = !loose, Border = loose ? 0 : 1,
        };
    }
}

/// <summary>De quanto em quanto tempo cada informação é lida. Nada é lido para um widget desligado ou coberto.</summary>
public static class WidgetPace
{
    public static TimeSpan Sensors(bool lowPower) => TimeSpan.FromSeconds(lowPower ? 5 : 2);
    public static TimeSpan Media(bool lowPower) => TimeSpan.FromSeconds(lowPower ? 10 : 3);
    public static TimeSpan Weather(bool lowPower) => TimeSpan.FromMinutes(lowPower ? 60 : 30);
    public static readonly TimeSpan Storage = TimeSpan.FromMinutes(1);

    /// <summary>O relógio mostra minutos: só acorda na virada.</summary>
    public static TimeSpan UntilNextMinute(DateTime now) => TimeSpan.FromMinutes(1) - TimeSpan.FromTicks(now.Ticks % TimeSpan.TicksPerMinute) + TimeSpan.FromMilliseconds(20);

    public static bool UsesSensors(WidgetKind kind) => kind is WidgetKind.Cpu or WidgetKind.CpuTemperature or WidgetKind.Memory or WidgetKind.Gpu or WidgetKind.Fans;
}

public readonly record struct WidgetSize(WidgetKind Kind, int Width, int Height);
public readonly record struct WidgetSpot(int X, int Y);

/// <summary>Contas de posição, separadas das janelas para serem testadas com qualquer tela.</summary>
public static class WidgetPlacement
{
    private const int Margin = 24, Gap = 14;

    /// <summary>Espaço à esquerda para a primeira coluna de ícones da área de trabalho.</summary>
    private const int IconColumn = 116;

    private static readonly WidgetKind[] Header = [WidgetKind.Weekday, WidgetKind.Date, WidgetKind.Clock];
    private static readonly WidgetKind[] Gauges = [WidgetKind.Cpu, WidgetKind.CpuTemperature, WidgetKind.Memory, WidgetKind.Gpu];
    private static readonly WidgetKind[] Right = [WidgetKind.Calendar, WidgetKind.Weather, WidgetKind.Media, WidgetKind.Network];

    public static (int X, int Y) Resolve(WidgetSettings settings, ScreenArea screen, int width, int height) =>
        (screen.Left + (int)Math.Round(settings.X * Math.Max(0, screen.Right - screen.Left - width)), screen.Top + (int)Math.Round(settings.Y * Math.Max(0, screen.Bottom - screen.Top - height)));

    /// <summary>Converte o ponto em que o widget foi solto em posição proporcional, no monitor onde está o centro dele.</summary>
    public static WidgetSettings Drop(WidgetSettings settings, IReadOnlyList<ScreenArea> screens, int x, int y, int width, int height)
    {
        int centerX = x + (width / 2), centerY = y + (height / 2);
        var screen = screens.MinBy(s => Distance(centerX, s.Left, s.Right) + Distance(centerY, s.Top, s.Bottom))!;
        return Pin(settings with { Monitor = screen.Id }, screen, x - screen.Left, y - screen.Top, width, height);
    }

    public static WidgetSettings Pin(WidgetSettings settings, ScreenArea screen, int x, int y, int width, int height) =>
        (settings with { X = x / (double)Math.Max(1, screen.Right - screen.Left - width), Y = y / (double)Math.Max(1, screen.Bottom - screen.Top - height) }).Normalize();

    /// <summary>
    /// Distribui sem sobrepor: título e medidores no centro, calendário à direita e o restante à esquerda, depois da primeira coluna de
    /// ícones. O que não cabe no próprio lugar vai para o primeiro espaço livre.
    /// </summary>
    public static IReadOnlyDictionary<WidgetKind, WidgetSpot> Arrange(IReadOnlyList<WidgetSize> widgets, int width, int height, double scale = 1)
    {
        int margin = Px(Margin), gap = Px(Gap);
        var placed = new List<(WidgetKind Kind, int X, int Y, int W, int H)>();
        var waiting = new List<WidgetSize>();

        var y = Px(48);
        foreach (var size in Pick(Header))
        {
            Place(size, (width - size.Width) / 2, y);
            y += size.Height + Px(2);
        }

        var gauges = Pick(Gauges);
        var row = gauges.Sum(g => g.Width) + (gap * Math.Max(0, gauges.Count - 1));
        var x = (width - row) / 2;
        y += gap;
        foreach (var size in gauges)
        {
            Place(size, x, y);
            x += size.Width + gap;
        }

        Column(Pick(Right), size => width - margin - size.Width);
        Column([.. widgets.Where(w => !Header.Contains(w.Kind) && !Gauges.Contains(w.Kind) && !Right.Contains(w.Kind))], _ => Px(IconColumn));
        foreach (var size in waiting) Fit(size);
        return placed.ToDictionary(p => p.Kind, p => new WidgetSpot(p.X, p.Y));

        int Px(int logical) => (int)Math.Round(logical * scale);
        List<WidgetSize> Pick(WidgetKind[] order) => [.. order.SelectMany(k => widgets.Where(w => w.Kind == k))];

        void Column(List<WidgetSize> sizes, Func<WidgetSize, int> left)
        {
            var top = margin;
            foreach (var size in sizes) if (Place(size, left(size), top)) top += size.Height + gap;
        }

        bool Place(WidgetSize size, int left, int top)
        {
            if (!IsFree(size, left, top))
            {
                waiting.Add(size);
                return false;
            }

            placed.Add((size.Kind, left, top, size.Width, size.Height));
            return true;
        }

        bool IsFree(WidgetSize size, int left, int top) => left >= 0 && top >= 0 && left + size.Width <= width && top + size.Height <= height
            && placed.All(p => left >= p.X + p.W || p.X >= left + size.Width || top >= p.Y + p.H || p.Y >= top + size.Height);

        void Fit(WidgetSize size)
        {
            var spot = FindFree([.. placed.Select(p => (p.X, p.Y, p.W, p.H))], size.Width, size.Height, width, height, scale);
            placed.Add((size.Kind, spot.X, spot.Y, size.Width, size.Height));
        }
    }

    /// <summary>Primeiro espaço livre, da direita para a esquerda. Sem nenhum, fica em cascata, e o usuário escolhe o que manter.</summary>
    public static WidgetSpot FindFree(IReadOnlyList<(int X, int Y, int Width, int Height)> taken, int width, int height, int areaWidth, int areaHeight, double scale = 1)
    {
        int margin = (int)(Margin * scale), step = Math.Max(8, (int)(16 * scale));
        for (var left = areaWidth - margin - width; left >= 0; left -= step)
            for (var top = margin; top + height <= areaHeight; top += step)
                if (taken.All(t => left >= t.X + t.Width || t.X >= left + width || top >= t.Y + t.Height || t.Y >= top + height)) return new(left, top);
        var shift = margin + ((int)(Gap * scale) * taken.Count);
        return new(Math.Max(0, Math.Min(shift, areaWidth - width)), Math.Max(0, Math.Min(shift, areaHeight - height)));
    }

    private static long Distance(int value, int low, int high) => value < low ? low - value : value > high ? value - high : 0;
}

/// <summary>
/// Se o T9Boost fechar duas vezes seguidas logo depois de abrir os widgets, eles ficam desligados na abertura seguinte. Assim um defeito
/// neles nunca impede o aplicativo de abrir.
/// </summary>
public sealed class WidgetStartGuard(string file)
{
    private const int Limit = 2;

    /// <summary>Marca o começo da abertura. Falso quando as últimas não terminaram bem.</summary>
    public bool Begin()
    {
        var failures = Failures;
        if (failures >= Limit)
        {
            Settle();
            return false;
        }

        try
        {
            File.WriteAllText(file, (failures + 1).ToString(CultureInfo.InvariantCulture));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Common.LocalLog.Error("Proteção de abertura dos widgets.", e);
        }

        return true;
    }

    public void Settle()
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Common.LocalLog.Error("Proteção de abertura dos widgets.", e);
        }
    }

    private int Failures
    {
        get
        {
            try
            {
                return File.Exists(file) && int.TryParse(File.ReadAllText(file), NumberStyles.None, CultureInfo.InvariantCulture, out var count) ? count : 0;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return 0;
            }
        }
    }
}
