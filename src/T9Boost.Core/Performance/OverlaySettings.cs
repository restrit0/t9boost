namespace T9Boost.Core.Performance;

public enum ScreenCorner
{
    TopLeft,
    TopRight,
    BottomLeft,
    BottomRight,

    /// <summary>Posição livre, guardada em proporção da tela.</summary>
    Free,
}

/// <summary>Preferências do painel flutuante.</summary>
public sealed record OverlaySettings
{
    public bool Enabled { get; init; } = true;

    /// <summary>Abre a cada entrada no Windows, mesmo que tenha sido fechado antes. Depende de o T9Boost iniciar com o Windows.</summary>
    public bool OpenWithWindows { get; init; } = true;

    /// <summary>Só abre sozinho depois de autorizado pelo usuário.</summary>
    public bool OpenWithGames { get; init; }
    public bool CloseWithGames { get; init; } = true;

    /// <summary>O painel estava aberto quando o T9Boost foi encerrado.</summary>
    public bool IsOpen { get; init; }
    public bool IsMinimized { get; init; }
    public bool AlwaysOnTop { get; init; } = true;
    public bool ClickThrough { get; init; }

    /// <summary>Identificador do monitor no Windows; vazio usa o principal.</summary>
    public string Monitor { get; init; } = "";
    public ScreenCorner Corner { get; init; } = ScreenCorner.TopRight;
    public double X { get; init; }
    public double Y { get; init; }
    public int OpacityPercent { get; init; } = 85;
    public int ScalePercent { get; init; } = 100;
    public string Hotkey { get; init; } = "Ctrl+Shift+F10";
    public int IntervalMs { get; init; } = 1000;
    public bool ShowLogo { get; init; } = true;
    public bool ShowFrameTime { get; init; }
    public bool ShowClocks { get; init; }
    public bool ShowVideoMemory { get; init; }
    public bool ShowPower { get; init; }

    /// <summary>Rotação da ventoinha do processador e, com o Fan Boost ativo, o perfil em uso.</summary>
    public bool ShowCooling { get; init; }
    public AlertSensitivity Alerts { get; init; } = AlertSensitivity.Critical;

    /// <summary>Temperatura de aviso escolhida pelo usuário; zero usa o limite do modelo.</summary>
    public int CpuAlertCelsius { get; init; }
    public int GpuAlertCelsius { get; init; }

    /// <summary>Permite iniciar o processo administrativo que lê a temperatura do processador.</summary>
    public bool ReadCpuTemperature { get; init; }
    public CpuPrompt CpuPrompt { get; init; }

    /// <summary>Por que a autorização não pôde ser guardada, pronto para o usuário. Enquanto existir, o T9Boost só pede de novo no clique.</summary>
    public string? CpuPromptProblem { get; init; }
}

/// <summary>Área útil de um monitor, em pixels físicos da área de trabalho virtual.</summary>
public sealed record ScreenArea(string Id, int Left, int Top, int Right, int Bottom, bool IsPrimary, double Scale = 1);

/// <summary>Contas de posição do painel, separadas da janela para poderem ser testadas com qualquer combinação de monitores.</summary>
public static class OverlayPlacement
{
    private const int Margin = 12, SnapDistance = 28;

    /// <summary>Monitor escolhido ou, se ele foi desconectado, o principal.</summary>
    public static ScreenArea Choose(IReadOnlyList<ScreenArea> screens, string id) => screens.FirstOrDefault(s => s.Id == id) ?? screens.FirstOrDefault(s => s.IsPrimary) ?? screens[0];

    public static (int X, int Y) Resolve(OverlaySettings settings, ScreenArea screen, int width, int height)
    {
        var margin = (int)(Margin * screen.Scale);
        var (x, y) = settings.Corner switch
        {
            ScreenCorner.TopLeft => (screen.Left + margin, screen.Top + margin),
            ScreenCorner.TopRight => (screen.Right - width - margin, screen.Top + margin),
            ScreenCorner.BottomLeft => (screen.Left + margin, screen.Bottom - height - margin),
            ScreenCorner.BottomRight => (screen.Right - width - margin, screen.Bottom - height - margin),
            _ => (screen.Left + (int)Math.Round(Fraction(settings.X) * Math.Max(0, screen.Right - screen.Left - width)), screen.Top + (int)Math.Round(Fraction(settings.Y) * Math.Max(0, screen.Bottom - screen.Top - height))),
        };
        return Clamp(screen, x, y, width, height);
    }

    /// <summary>Converte o ponto em que o painel foi solto em uma preferência: canto, se estiver perto de um, ou posição proporcional.</summary>
    public static OverlaySettings Drop(OverlaySettings settings, IReadOnlyList<ScreenArea> screens, int x, int y, int width, int height)
    {
        int centerX = x + width / 2, centerY = y + height / 2;
        var screen = screens.MinBy(s => Distance(centerX, s.Left, s.Right) + Distance(centerY, s.Top, s.Bottom))!;
        (x, y) = Clamp(screen, x, y, width, height);
        var near = (Margin + SnapDistance) * screen.Scale;
        bool left = x - screen.Left <= near, right = screen.Right - x - width <= near, top = y - screen.Top <= near, bottom = screen.Bottom - y - height <= near;
        var corner = (left, right, top, bottom) switch
        {
            (true, _, true, _) => ScreenCorner.TopLeft,
            (_, true, true, _) => ScreenCorner.TopRight,
            (true, _, _, true) => ScreenCorner.BottomLeft,
            (_, true, _, true) => ScreenCorner.BottomRight,
            _ => ScreenCorner.Free,
        };
        return settings with
        {
            Monitor = screen.Id, Corner = corner,
            X = (x - screen.Left) / (double)Math.Max(1, screen.Right - screen.Left - width), Y = (y - screen.Top) / (double)Math.Max(1, screen.Bottom - screen.Top - height),
        };
    }

    private static double Fraction(double value) => double.IsFinite(value) ? Math.Clamp(value, 0, 1) : 0;
    private static long Distance(int value, int low, int high) => value < low ? low - value : value > high ? value - high : 0;
    private static (int, int) Clamp(ScreenArea s, int x, int y, int width, int height) =>
        (Math.Max(s.Left, Math.Min(x, s.Right - width)), Math.Max(s.Top, Math.Min(y, s.Bottom - height)));
}
