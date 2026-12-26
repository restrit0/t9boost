namespace T9Boost.Core.Experience;

/// <summary>Limites de um monitor em pixels, com direita e inferior exclusivos.</summary>
public readonly record struct Bounds(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;
    public int Height => Bottom - Top;
}

/// <summary>
/// Decide quando um canto foi acionado: o ponteiro precisa ficar parado nele por duas leituras seguidas, sem botão pressionado, e só aciona
/// de novo depois de se afastar.
/// </summary>
public sealed class HotCornerTracker
{
    private const int Reach = 2, Release = 48;
    private (int X, int Y)? _resting;
    private int _readings;
    private bool _fired;

    public CornerAction Update(int x, int y, bool buttonDown, IReadOnlyList<Bounds> screens, HotCornerSettings corners)
    {
        if (_resting is { } at && Math.Max(Math.Abs(x - at.X), Math.Abs(y - at.Y)) > (_fired ? Release : Reach)) (_resting, _readings, _fired) = (null, 0, false);
        if (_fired) return CornerAction.None;
        var (corner, action) = Find(x, y, screens, corners);
        if (corner is null || buttonDown)
        {
            (_resting, _readings) = (null, 0);
            return CornerAction.None;
        }

        _resting = corner;
        if (++_readings < 2) return CornerAction.None;
        _fired = true;
        return action;
    }

    private static ((int X, int Y)?, CornerAction) Find(int x, int y, IReadOnlyList<Bounds> screens, HotCornerSettings corners)
    {
        foreach (var s in screens)
        {
            bool left = x >= s.Left && x < s.Left + Reach, right = x < s.Right && x >= s.Right - Reach, top = y >= s.Top && y < s.Top + Reach, bottom = y < s.Bottom && y >= s.Bottom - Reach;
            if (!(left || right) || !(top || bottom)) continue;
            // Um canto colado em outro monitor é passagem do ponteiro, não um canto.
            int beyondX = left ? s.Left - 1 : s.Right, beyondY = top ? s.Top - 1 : s.Bottom;
            if (screens.Any(o => o != s && (Contains(o, beyondX, y) || Contains(o, x, beyondY)))) continue;
            var action = (left, top) switch { (true, true) => corners.TopLeft, (false, true) => corners.TopRight, (true, false) => corners.BottomLeft, _ => corners.BottomRight };
            if (action != CornerAction.None) return ((left ? s.Left : s.Right - 1, top ? s.Top : s.Bottom - 1), action);
        }

        return (null, CornerAction.None);
    }

    private static bool Contains(Bounds s, int x, int y) => x >= s.Left && x < s.Right && y >= s.Top && y < s.Bottom;
}
