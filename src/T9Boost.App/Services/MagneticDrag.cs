using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using T9Boost.Core.Performance;
using static T9Boost.App.Services.WindowInterop;

namespace T9Boost.App.Services;

/// <summary>
/// Arraste magnético e elástico, igual nos widgets e no painel. Longe das linhas, a janela segue o mouse sem atraso. Perto delas, uma mola
/// a leva até o lugar e a segura. Só há quadros enquanto a mola se mexe; parada, nada roda.
/// </summary>
internal sealed class MagneticDrag(Window window, int margin, Func<PlacementSettings> settings, Action<int, int> landed, Action settled, Action? moved = null)
{
    /// <summary>Só o autoteste liga: as máquinas de teste não aceitam ligar as animações do Windows.</summary>
    internal static bool AlwaysAnimated { get; set; }
    internal static bool IsAnimated => AlwaysAnimated || SystemParameters.ClientAreaAnimation;

    private const int Threshold = 4, ShiftKey = 0x10;

    private IReadOnlyList<ScreenArea> _screens = [];
    private (NativePoint Offset, NativePoint Start)? _grab;
    private NativePoint _base; // Onde a janela estaria sem a mola.
    private (double X, double Y) _target;
    private Spring _x, _y;
    private MagnetGuide? _guide;
    private long _last;
    private bool _dragged, _gliding, _listening;

    /// <summary>Segurando ou ainda deslizando: ninguém mais deve posicionar a janela.</summary>
    public bool IsActive => _grab is not null || _gliding;

    /// <summary>Com Shift, a janela fica exatamente onde for solta.</summary>
    public bool IsMagnetic { get; private set; } = true;

    internal MagnetGuide? Marks => _guide;

    /// <summary>Verdadeiro só enquanto a mola pede quadros.</summary>
    internal bool IsAnimating => _listening;

    private nint Handle => new WindowInteropHelper(window).Handle;

    public void Begin()
    {
        if (!GetCursorPos(out var cursor) || !GetWindowRect(Handle, out var r)) return;
        Stop();
        _screens = Screens.For(settings());
        _grab = (new() { X = cursor.X - r.Left, Y = cursor.Y - r.Top }, cursor);
        _dragged = false;
        window.CaptureMouse();
    }

    public void Move()
    {
        if (_grab is not var (offset, start) || !GetCursorPos(out var cursor) || !GetWindowRect(Handle, out var r)) return;
        // Um clique com a mão trêmula não tira a janela do lugar.
        if (!_dragged && Math.Abs(cursor.X - start.X) < Threshold && Math.Abs(cursor.Y - start.Y) < Threshold) return;
        _dragged = true;
        IsMagnetic = settings().Magnetic && !IsKeyDown(ShiftKey);
        _base = new() { X = cursor.X - offset.X, Y = cursor.Y - offset.Y };
        var screen = Magnet.ScreenOf(_screens, _base.X, _base.Y, r.Width, r.Height);
        var (x, y) = IsMagnetic ? Magnet.Attract(screen, _base.X, _base.Y, r.Width, r.Height, margin) : (_base.X, _base.Y);
        _target = (x - _base.X, y - _base.Y);
        Guide(screen, r);
        Follow();
        Put();
    }

    public void End()
    {
        Move(); // O último movimento pode chegar junto com o botão solto.
        if (_grab is null) return;
        _grab = null;
        _guide?.Leave();
        _guide = null;
        if (!_dragged || !GetWindowRect(Handle, out var r)) return;
        var spot = Magnet.Land(Magnet.ScreenOf(_screens, _base.X, _base.Y, r.Width, r.Height), _base.X, _base.Y, r.Width, r.Height, margin, IsMagnetic);
        GlideFrom(r, spot.X, spot.Y);
    }

    /// <summary>Leva a janela até este ponto, como se tivesse sido solta ali.</summary>
    public void Glide(int x, int y)
    {
        if (!GetWindowRect(Handle, out var r)) return;
        Stop();
        IsMagnetic = true;
        GlideFrom(r, x, y);
    }

    /// <summary>Interrompe tudo onde estiver.</summary>
    public void Stop()
    {
        _x.Stop(0);
        _y.Stop(0);
        (_target, _grab, _gliding) = ((0, 0), null, false);
        _guide?.Leave();
        _guide = null;
        Listen(false);
    }

    private void GlideFrom(NativeRect from, int x, int y)
    {
        _base = new() { X = x, Y = y };
        _target = (0, 0);
        _x.Start(from.Left - x);
        _y.Start(from.Top - y);
        _gliding = true;
        Follow();
        landed(x, y); // Guardado já, mesmo que o T9Boost feche antes de a janela chegar.
        if (_gliding && !_listening) Arrive();
    }

    private void Follow()
    {
        if (!IsAnimated)
        {
            _x.Stop(_target.X);
            _y.Stop(_target.Y);
        }
        else if (_x.Value != _target.X || _y.Value != _target.Y || _x.Speed != 0 || _y.Speed != 0) Listen(true);
    }

    private void Listen(bool on)
    {
        if (_listening == on) return;
        _listening = on;
        _last = Stopwatch.GetTimestamp();
        if (on) CompositionTarget.Rendering += OnFrame;
        else CompositionTarget.Rendering -= OnFrame;
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        var now = Stopwatch.GetTimestamp();
        var seconds = Stopwatch.GetElapsedTime(_last, now).TotalSeconds;
        _last = now;
        var moves = _x.Step(_target.X, seconds) | _y.Step(_target.Y, seconds);
        Put();
        if (moves) return;
        Listen(false);
        if (_gliding) Arrive();
    }

    private void Arrive()
    {
        Put();
        _gliding = false;
        settled();
    }

    private void Put()
    {
        SetWindowPos(Handle, 0, _base.X + (int)Math.Round(_x.Value), _base.Y + (int)Math.Round(_y.Value), 0, 0, KeepSize | KeepOrder | WithoutActivating);
        moved?.Invoke();
    }

    private void Guide(ScreenArea screen, NativeRect r)
    {
        if (_guide is not null && (!IsMagnetic || _guide.Screen != screen))
        {
            _guide.Leave();
            _guide = null;
        }

        if (!IsMagnetic) return;
        _guide ??= MagnetGuide.Open(screen, r.Width, r.Height, margin, Handle);
        _guide.Point(Magnet.Land(screen, _base.X, _base.Y, r.Width, r.Height, margin));
    }
}
