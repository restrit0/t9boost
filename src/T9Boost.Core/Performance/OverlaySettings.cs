namespace T9Boost.Core.Performance;

public enum ScreenCorner
{
    TopLeft,
    TopRight,
    BottomLeft,
    BottomRight,

    /// <summary>Posição livre, guardada em proporção da tela.</summary>
    Free,
    Top,
    Bottom,
    Left,
    Right,
    Center,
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

    /// <summary>Última arrumação única do painel já feita para este usuário.</summary>
    public int LayoutRevision { get; init; }
    public const int CurrentLayoutRevision = 1;

    /// <summary>
    /// Volta uma única vez ao painel inteiro. Nas versões anteriores, minimizado, o botão de detalhes não fazia nada visível, e o painel
    /// parecia ter perdido o uso do processador, da placa de vídeo e da memória.
    /// </summary>
    public OverlaySettings Restored() => LayoutRevision >= CurrentLayoutRevision ? this : this with { IsMinimized = false, LayoutRevision = CurrentLayoutRevision };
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
    /// <summary>Monitor escolhido ou, se ele foi desconectado, o principal.</summary>
    public static ScreenArea Choose(IReadOnlyList<ScreenArea> screens, string id) => screens.FirstOrDefault(s => s.Id == id) ?? screens.FirstOrDefault(s => s.IsPrimary) ?? screens[0];

    public static (int X, int Y) Resolve(OverlaySettings settings, ScreenArea screen, int width, int height)
    {
        var (column, row) = Magnet.LinesOf(settings.Corner);
        if (column != MagnetLine.None) return Point(Magnet.At(screen, column, row, width, height, Magnet.PanelMargin));
        return Point(Magnet.Land(screen, screen.Left + (int)Math.Round(Fraction(settings.X) * Math.Max(0, screen.Right - screen.Left - width)),
            screen.Top + (int)Math.Round(Fraction(settings.Y) * Math.Max(0, screen.Bottom - screen.Top - height)), width, height, 0, magnetic: false));

        static (int, int) Point(MagnetSpot spot) => (spot.X, spot.Y);
    }

    /// <summary>Converte o ponto em que o painel foi solto em uma preferência: posição pronta, se uma o atraiu, ou lugar proporcional.</summary>
    public static OverlaySettings Drop(OverlaySettings settings, IReadOnlyList<ScreenArea> screens, int x, int y, int width, int height, bool magnetic = true)
    {
        var screen = Magnet.ScreenOf(screens, x, y, width, height);
        var spot = Magnet.Land(screen, x, y, width, height, Magnet.PanelMargin, magnetic);
        return settings with
        {
            Monitor = screen.Id, Corner = spot.Corner,
            X = (spot.X - screen.Left) / (double)Math.Max(1, screen.Right - screen.Left - width), Y = (spot.Y - screen.Top) / (double)Math.Max(1, screen.Bottom - screen.Top - height),
        };
    }

    private static double Fraction(double value) => double.IsFinite(value) ? Math.Clamp(value, 0, 1) : 0;
}
