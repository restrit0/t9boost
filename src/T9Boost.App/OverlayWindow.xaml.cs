using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using T9Boost.App.Services;
using T9Boost.App.ViewModels;
using T9Boost.Core.Performance;
using T9Boost.Core.Persistence;

namespace T9Boost.App;

/// <summary>
/// Janela comum do Windows, independente do processo do jogo. Nunca recebe foco nem teclado, e desenha sem usar a placa de vídeo.
/// </summary>
public partial class OverlayWindow : Window
{
    private const int ExtendedStyle = -20;
    private const long NoActivate = 0x08000000, ToolWindow = 0x80, Transparent = 0x20;
    private const uint KeepSize = 0x1, KeepPosition = 0x2, KeepOrder = 0x4, WithoutActivating = 0x10;
    private static readonly nint TopMost = -1, NotTopMost = -2;

    private readonly OverlayViewModel _model;
    private readonly SettingsStore _settings;
    private nint _handle;
    private OverlaySettings _options;
    private Point? _grab;
    private bool _placing;

    public OverlayWindow(OverlayViewModel model, SettingsStore settings)
    {
        (_model, _settings, _options) = (model, settings, settings.Current.Overlay);
        InitializeComponent();
        DataContext = model;
        Left = Top = -10000; // Evita um quadro no lugar errado antes de posicionar.
        ApplyLook();
        SourceInitialized += OnSourceInitialized;
        SizeChanged += (_, _) => Place();
        model.Refreshed += OnRefreshed;
        Closed += (_, _) => model.Refreshed -= OnRefreshed;
        MouseLeftButtonDown += OnGrab;
        MouseMove += OnDrag;
        MouseLeftButtonUp += (o, e) =>
        {
            OnDrag(o, e); // O último movimento pode chegar junto com o botão solto.
            ReleaseMouseCapture();
        };
        LostMouseCapture += (_, _) => Release();
    }

    internal nint Handle => _handle;

    internal void Apply(OverlaySettings options)
    {
        _options = options;
        ApplyLook();
        if (_handle == 0) return;
        ApplyStyle();
        UpdateLayout();
        Place();
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var source = (HwndSource)PresentationSource.FromVisual(this);
        _handle = source.Handle;
        source.CompositionTarget!.RenderMode = RenderMode.SoftwareOnly; // Área pequena: mais barato do que disputar a GPU com o jogo.
        source.AddHook(Hook);
        ApplyStyle();
        Dispatcher.BeginInvoke(Place);
    }

    private void ApplyLook()
    {
        Zoom.ScaleX = Zoom.ScaleY = Math.Clamp(_options.ScalePercent, 70, 200) / 100.0;
        Backdrop.Opacity = Math.Clamp(_options.OpacityPercent, 20, 100) / 100.0;
    }

    private void ApplyStyle()
    {
        var style = GetWindowLongPtr(_handle, ExtendedStyle) | (nint)(NoActivate | ToolWindow);
        style = _options.ClickThrough ? style | (nint)Transparent : style & ~(nint)Transparent;
        SetWindowLongPtr(_handle, ExtendedStyle, style);
        SetWindowPos(_handle, _options.AlwaysOnTop ? TopMost : NotTopMost, 0, 0, 0, 0, KeepSize | KeepPosition | WithoutActivating);
    }

    private void OnRefreshed()
    {
        // Um jogo sem bordas pode ter se colocado à frente.
        if (_options.AlwaysOnTop && _model.IsBoosting) SetWindowPos(_handle, TopMost, 0, 0, 0, 0, KeepSize | KeepPosition | WithoutActivating);
        if (!_model.IsBoosting || !SystemParameters.ClientAreaAnimation) return;
        // Um pulso curto por leitura, em poucos quadros, no lugar de uma animação contínua.
        var pulse = new DoubleAnimation(1, 0.35, TimeSpan.FromMilliseconds(260)) { AutoReverse = true, FillBehavior = FillBehavior.Stop };
        Timeline.SetDesiredFrameRate(pulse, 12);
        Pulse.BeginAnimation(OpacityProperty, pulse);
    }

    private void Place()
    {
        if (_handle == 0 || _grab is not null || _placing || !GetWindowRect(_handle, out var r)) return;
        _placing = true;
        var (x, y) = OverlayPlacement.Resolve(_options, OverlayPlacement.Choose(Screens.All(), _options.Monitor), r.Right - r.Left, r.Bottom - r.Top);
        SetWindowPos(_handle, 0, x, y, 0, 0, KeepSize | KeepOrder | WithoutActivating);
        _placing = false;
    }

    private void OnGrab(object sender, MouseButtonEventArgs e)
    {
        if (!GetCursorPos(out var cursor) || !GetWindowRect(_handle, out var r)) return;
        _grab = new(cursor.X - r.Left, cursor.Y - r.Top);
        CaptureMouse();
    }

    private void OnDrag(object sender, MouseEventArgs e)
    {
        if (_grab is { } grab && GetCursorPos(out var cursor)) SetWindowPos(_handle, 0, cursor.X - (int)grab.X, cursor.Y - (int)grab.Y, 0, 0, KeepSize | KeepOrder | WithoutActivating);
    }

    private void Release()
    {
        if (_grab is null) return;
        _grab = null;
        if (GetWindowRect(_handle, out var r)) MoveTo(r.Left, r.Top);
    }

    /// <summary>Guarda a posição e encaixa no canto mais próximo.</summary>
    internal void MoveTo(int x, int y)
    {
        if (!GetWindowRect(_handle, out var r)) return;
        _settings.Update(s => s with { Overlay = OverlayPlacement.Drop(s.Overlay, Screens.All(), x, y, r.Right - r.Left, r.Bottom - r.Top) });
        Apply(_settings.Current.Overlay);
    }

    internal (int Left, int Top, int Right, int Bottom) Bounds => GetWindowRect(_handle, out var r) ? (r.Left, r.Top, r.Right, r.Bottom) : default;
    internal long NativeStyle => GetWindowLongPtr(_handle, ExtendedStyle);

    private nint Hook(nint window, int message, nint w, nint l, ref bool handled)
    {
        switch (message)
        {
            case 0x0021: // WM_MOUSEACTIVATE: aceita o clique sem tirar o foco do jogo.
                handled = true;
                return 3; // MA_NOACTIVATE
            case 0x007E or 0x02E0: // Mudança de resolução, de monitores ou de escala.
                Dispatcher.BeginInvoke(Place);
                break;
        }

        return 0;
    }

    private struct NativeRect
    {
        public int Left, Top, Right, Bottom;
    }

    private struct NativePoint
    {
        public int X, Y;
    }

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static partial nint GetWindowLongPtr(nint window, int index);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static partial nint SetWindowLongPtr(nint window, int index, nint value);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(nint window, out NativeRect rect);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetCursorPos(out NativePoint point);
}
