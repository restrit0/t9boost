namespace T9Boost.Core.Performance;

/// <summary>Como arrastar os widgets e o painel flutuante.</summary>
public sealed record PlacementSettings
{
    /// <summary>As posições prontas atraem a janela arrastada.</summary>
    public bool Magnetic { get; init; } = true;

    /// <summary>Vale o monitor inteiro, com a parte da barra de tarefas.</summary>
    public bool WholeScreen { get; init; }
}

/// <summary>Linhas que atraem, em cada direção: começo, meio e fim da tela.</summary>
public enum MagnetLine
{
    None,
    Start,
    Middle,
    End,
}

/// <summary>Um lugar da tela e as linhas em que ele está.</summary>
public readonly record struct MagnetSpot(int X, int Y, MagnetLine Column, MagnetLine Row)
{
    public bool IsPreset => Column != MagnetLine.None && Row != MagnetLine.None;

    public ScreenCorner Corner => (Column, Row) switch
    {
        (MagnetLine.Start, MagnetLine.Start) => ScreenCorner.TopLeft,
        (MagnetLine.Middle, MagnetLine.Start) => ScreenCorner.Top,
        (MagnetLine.End, MagnetLine.Start) => ScreenCorner.TopRight,
        (MagnetLine.Start, MagnetLine.Middle) => ScreenCorner.Left,
        (MagnetLine.Middle, MagnetLine.Middle) => ScreenCorner.Center,
        (MagnetLine.End, MagnetLine.Middle) => ScreenCorner.Right,
        (MagnetLine.Start, MagnetLine.End) => ScreenCorner.BottomLeft,
        (MagnetLine.Middle, MagnetLine.End) => ScreenCorner.Bottom,
        (MagnetLine.End, MagnetLine.End) => ScreenCorner.BottomRight,
        _ => ScreenCorner.Free,
    };
}

/// <summary>
/// Posicionamento magnético, em pixels físicos. Cada direção é independente: o cruzamento de três linhas por três dá as nove posições
/// prontas, e uma janela também pode ficar presa só a uma borda ou só ao meio. Longe das linhas, qualquer lugar vale.
/// </summary>
public static class Magnet
{
    /// <summary>Distância até a borda da tela nas posições prontas.</summary>
    public const int PanelMargin = 12, WidgetMargin = 24;

    /// <summary>Até onde a linha atrai e a distância em que ela segura a janela parada.</summary>
    public const int Reach = 48, Hold = 14;

    public static IReadOnlyList<MagnetLine> Lines { get; } = [MagnetLine.Start, MagnetLine.Middle, MagnetLine.End];

    public static (MagnetLine Column, MagnetLine Row) LinesOf(ScreenCorner corner) => corner switch
    {
        ScreenCorner.TopLeft => (MagnetLine.Start, MagnetLine.Start),
        ScreenCorner.Top => (MagnetLine.Middle, MagnetLine.Start),
        ScreenCorner.TopRight => (MagnetLine.End, MagnetLine.Start),
        ScreenCorner.Left => (MagnetLine.Start, MagnetLine.Middle),
        ScreenCorner.Center => (MagnetLine.Middle, MagnetLine.Middle),
        ScreenCorner.Right => (MagnetLine.End, MagnetLine.Middle),
        ScreenCorner.BottomLeft => (MagnetLine.Start, MagnetLine.End),
        ScreenCorner.Bottom => (MagnetLine.Middle, MagnetLine.End),
        ScreenCorner.BottomRight => (MagnetLine.End, MagnetLine.End),
        _ => (MagnetLine.None, MagnetLine.None),
    };

    /// <summary>Monitor em que está o centro da janela ou, fora de todos, o mais próximo.</summary>
    public static ScreenArea ScreenOf(IReadOnlyList<ScreenArea> screens, int x, int y, int width, int height)
    {
        int centerX = x + (width / 2), centerY = y + (height / 2);
        return screens.MinBy(s => Outside(centerX, s.Left, s.Right) + Outside(centerY, s.Top, s.Bottom))!;

        static long Outside(int value, int low, int high) => value < low ? low - value : value > high ? value - high : 0;
    }

    /// <summary>Onde a janela fica em uma posição pronta.</summary>
    public static MagnetSpot At(ScreenArea screen, MagnetLine column, MagnetLine row, int width, int height, int margin)
    {
        var edge = (int)(margin * screen.Scale);
        return Inside(screen, On(column, screen.Left, screen.Right, width, edge), On(row, screen.Top, screen.Bottom, height, edge), width, height) with { Column = column, Row = row };
    }

    /// <summary>Onde a janela fica ao ser solta: na linha que a atrai ou no próprio lugar, sempre dentro da tela.</summary>
    public static MagnetSpot Land(ScreenArea screen, int x, int y, int width, int height, int margin, bool magnetic = true)
    {
        var spot = Inside(screen, x, y, width, height);
        if (!magnetic) return spot;
        var (column, toX, _) = Nearest(spot.X, screen.Left, screen.Right, width, margin, screen.Scale);
        var (row, toY, _) = Nearest(spot.Y, screen.Top, screen.Bottom, height, margin, screen.Scale);
        return new(toX, toY, column, row);
    }

    /// <summary>
    /// Onde a janela aparece enquanto o mouse a segura neste ponto. A atração cresce aos poucos ao chegar perto da linha e solta do mesmo
    /// jeito, sem salto em nenhum ponto do caminho.
    /// </summary>
    public static (double X, double Y) Attract(ScreenArea screen, int x, int y, int width, int height, int margin) =>
        (Pull(x, Nearest(x, screen.Left, screen.Right, width, margin, screen.Scale)), Pull(y, Nearest(y, screen.Top, screen.Bottom, height, margin, screen.Scale)));

    private static double Pull(int value, (MagnetLine Line, int To, double Reach) near)
    {
        if (near.Line == MagnetLine.None) return value;
        double distance = value - near.To, hold = near.Reach * Hold / Reach, far = Math.Abs(distance);
        if (far <= hold) return near.To;
        var t = Math.Min(1, (far - hold) / (near.Reach - hold));
        return near.To + (distance * t * t * (3 - (2 * t)));
    }

    /// <summary>Linha ao alcance, o lugar dela e o alcance. Em uma tela pequena o alcance encolhe, para sempre sobrar lugar livre entre elas.</summary>
    private static (MagnetLine Line, int To, double Reach) Nearest(int value, int low, int high, int size, int margin, double scale)
    {
        var edge = (int)(margin * scale);
        var reach = Math.Min(Reach * scale, (((high - low - size) / 2.0) - edge) / 2.5);
        if (reach < 1) return (MagnetLine.None, value, 0);
        var (line, to) = Lines.Select(l => (Line: l, To: On(l, low, high, size, edge))).MinBy(l => Math.Abs(l.To - value));
        return Math.Abs(to - value) <= reach ? (line, to, reach) : (MagnetLine.None, value, 0);
    }

    private static int On(MagnetLine line, int low, int high, int size, int edge) => line switch
    {
        MagnetLine.Middle => low + ((high - low - size) / 2),
        MagnetLine.End => high - size - edge,
        _ => low + edge,
    };

    private static MagnetSpot Inside(ScreenArea s, int x, int y, int width, int height) =>
        new(Math.Max(s.Left, Math.Min(x, s.Right - width)), Math.Max(s.Top, Math.Min(y, s.Bottom - height)), MagnetLine.None, MagnetLine.None);
}

/// <summary>Mola que leva um valor até o destino com um balanço curto. Fora do movimento, não custa nada.</summary>
public struct Spring
{
    private const double Stiffness = 22, Damping = 0.66, Slice = 0.002, Longest = 0.05;

    public double Value { get; private set; }
    public double Speed { get; private set; }

    /// <summary>Muda o ponto de partida e mantém o embalo.</summary>
    public void Start(double value) => Value = value;

    public void Stop(double value) => (Value, Speed) = (value, 0);

    /// <summary>Avança estes segundos. Verdadeiro enquanto ainda houver movimento visível.</summary>
    public bool Step(double target, double seconds)
    {
        // Um quadro atrasado não vira salto.
        for (var left = Math.Clamp(seconds, 0, Longest); left > 0; left -= Slice)
        {
            var step = Math.Min(left, Slice);
            Speed += ((Stiffness * Stiffness * (target - Value)) - (2 * Damping * Stiffness * Speed)) * step;
            Value += Speed * step;
        }

        if (Math.Abs(target - Value) >= 0.4 || Math.Abs(Speed) >= 12) return true;
        Stop(target);
        return false;
    }
}
