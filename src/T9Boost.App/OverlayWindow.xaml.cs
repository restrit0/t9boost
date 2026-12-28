using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using T9Boost.App.Services;
using T9Boost.App.ViewModels;
using T9Boost.Core.Common;
using T9Boost.Core.Glass;
using T9Boost.Core.Performance;
using T9Boost.Core.Persistence;
using T9Boost.Windows.Glass;
using static T9Boost.App.Services.WindowInterop;

namespace T9Boost.App;

/// <summary>
/// Janela comum do Windows, independente do processo do jogo. Nunca recebe foco nem teclado, e desenha sem usar a placa de vídeo.
/// </summary>
public partial class OverlayWindow : Window
{
    private readonly OverlayViewModel _model;
    private readonly SettingsStore _settings;
    private nint _handle;
    private OverlaySettings _options;
    private PanelFill? _fill;
    private BackdropWindow? _backdrop;
    private bool _light, _noBackdrop;
    private readonly MagneticDrag _drag;
    private bool _placing;

    public OverlayWindow(OverlayViewModel model, SettingsStore settings, PanelFill? fill)
    {
        (_model, _settings, _options, _fill) = (model, settings, settings.Current.Overlay, fill);
        InitializeComponent();
        _drag = new(this, Magnet.PanelMargin, () => settings.Current.Placement, OnLanded, Place);
        DataContext = model;
        Left = Top = -10000; // Evita um quadro no lugar errado antes de posicionar.
        ApplyLook();
        SourceInitialized += OnSourceInitialized;
        SizeChanged += (_, _) => Place();
        model.Refreshed += OnRefreshed;
        Closed += (_, _) =>
        {
            model.Refreshed -= OnRefreshed;
            _drag.Stop();
            _backdrop?.Dispose();
            _backdrop = null;
        };
        MouseLeftButtonDown += (_, _) => _drag.Begin();
        MouseMove += (_, _) => _drag.Move();
        MouseLeftButtonUp += (_, _) => ReleaseMouseCapture();
        LostMouseCapture += (_, _) => _drag.End();
    }

    internal nint Handle => _handle;
    internal BackdropWindow? Blur => _backdrop;

    /// <summary>Este Windows recusou o desfoque: o painel usa a cor no lugar.</summary>
    internal bool HasNoBlur => _noBackdrop;

    internal void Apply(OverlaySettings options)
    {
        _options = options;
        ApplyLook();
        if (_handle == 0) return;
        ApplyStyle();
        UpdateLayout();
        Place();
    }

    /// <summary>O Windows Glass mudou. Nada além do fundo e das cores de leitura acompanha.</summary>
    internal void Apply(PanelFill? fill)
    {
        _fill = fill;
        ApplyLook();
        FollowBackdrop();
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var source = (HwndSource)PresentationSource.FromVisual(this);
        _handle = source.Handle;
        source.CompositionTarget!.RenderMode = RenderMode.SoftwareOnly; // Área pequena: mais barato do que disputar a GPU com o jogo.
        source.AddHook(Hook);
        ApplyStyle();
        Dispatcher.BeginInvoke(Place);
        FollowBackdrop();
    }

    private void ApplyLook()
    {
        Zoom.ScaleX = Zoom.ScaleY = Math.Clamp(_options.ScalePercent, 70, 200) / 100.0;
        var look = _noBackdrop ? _fill?.WithoutBlur() : _fill;
        var light = look is { IsDark: false };
        if (light != _light)
        {
            _light = light;
            Resources.MergedDictionaries[0] = new ResourceDictionary { Source = new Uri($"pack://application:,,,/Themes/{(light ? "Light" : "Dark")}.xaml") };
        }

        if (look is not { } fill)
        {
            Backdrop.SetResourceReference(Border.BackgroundProperty, "Bg");
            Backdrop.SetResourceReference(Border.BorderBrushProperty, "BorderStrong");
            Backdrop.Opacity = Math.Clamp(_options.OpacityPercent, 20, 100) / 100.0;
            return;
        }

        var argb = fill.Argb;
        var background = new SolidColorBrush(Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb));
        background.Freeze();
        (Backdrop.Background, Backdrop.Opacity) = (background, 1);
        Backdrop.SetResourceReference(Border.BorderBrushProperty, fill.HasEdge ? "GlassEdge" : "PanelEdge");
    }

    /// <summary>A janela do desfoque só existe quando há desfoque. Sem suporte no Windows, uma cor translúcida fica no lugar.</summary>
    private void FollowBackdrop()
    {
        if (_handle == 0) return;
        if (_fill is not { Blur: > 0 } fill)
        {
            _backdrop?.Dispose();
            _backdrop = null;
            return;
        }

        if (_noBackdrop) return;
        try
        {
            var created = _backdrop is null;
            _backdrop ??= BackdropWindow.TryCreate();
            if (_backdrop is null)
            {
                _noBackdrop = true;
                ApplyLook();
                return;
            }

            _backdrop.Amount = fill.Blur;
            _backdrop.Follow(_handle, Backdrop.CornerRadius.TopLeft * Zoom.ScaleX * VisualTreeHelper.GetDpi(this).DpiScaleX);
            if (created) LocalLog.Info("Painel com o desfoque do Windows.");
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidCastException or ArgumentException)
        {
            LocalLog.Warn($"O desfoque do painel parou: {e.Message}");
            _backdrop?.Dispose();
            _backdrop = null;
            _noBackdrop = true;
            ApplyLook();
        }
    }

    private void ApplyStyle()
    {
        var style = GetWindowLongPtr(_handle, ExtendedStyle) | (nint)(NoActivate | ToolWindow);
        style = _options.ClickThrough ? style | (nint)WindowInterop.ClickThrough : style & ~(nint)WindowInterop.ClickThrough;
        SetWindowLongPtr(_handle, ExtendedStyle, style);
        SetWindowPos(_handle, _options.AlwaysOnTop ? TopMost : NotTopMost, 0, 0, 0, 0, KeepSize | KeepPosition | WithoutActivating);
    }

    private void OnRefreshed()
    {
        // Um jogo sem bordas pode ter se colocado à frente; na tela toda, a barra de tarefas também.
        if (_options.AlwaysOnTop && (_model.IsBoosting || _settings.Current.Placement.WholeScreen)) SetWindowPos(_handle, TopMost, 0, 0, 0, 0, KeepSize | KeepPosition | WithoutActivating);
        if (!_model.IsBoosting || !SystemParameters.ClientAreaAnimation) return;
        // Um pulso curto por leitura, em poucos quadros, no lugar de uma animação contínua.
        var pulse = new DoubleAnimation(1, 0.35, TimeSpan.FromMilliseconds(260)) { AutoReverse = true, FillBehavior = FillBehavior.Stop };
        Timeline.SetDesiredFrameRate(pulse, 12);
        Pulse.BeginAnimation(OpacityProperty, pulse);
    }

    private void Place()
    {
        if (_handle == 0 || _drag.IsActive || _placing || !GetWindowRect(_handle, out var r)) return;
        _placing = true;
        var (x, y) = OverlayPlacement.Resolve(_options, OverlayPlacement.Choose(Screens.For(_settings.Current.Placement), _options.Monitor), r.Right - r.Left, r.Bottom - r.Top);
        SetWindowPos(_handle, 0, x, y, 0, 0, KeepSize | KeepOrder | WithoutActivating);
        _placing = false;
    }

    private void OnLanded(int x, int y)
    {
        if (!GetWindowRect(_handle, out var r)) return;
        var place = _settings.Current.Placement;
        _settings.Update(s => s with { Overlay = OverlayPlacement.Drop(s.Overlay, Screens.For(place), x, y, r.Width, r.Height, _drag.IsMagnetic) });
        Apply(_settings.Current.Overlay);
    }

    /// <summary>Desliza até uma posição pronta.</summary>
    internal void GoTo(ScreenCorner corner)
    {
        if (!GetWindowRect(_handle, out var r)) return;
        var (column, row) = Magnet.LinesOf(corner);
        var spot = Magnet.At(OverlayPlacement.Choose(Screens.For(_settings.Current.Placement), _options.Monitor), column, row, r.Width, r.Height, Magnet.PanelMargin);
        _drag.Glide(spot.X, spot.Y);
    }

    internal MagneticDrag Drag => _drag;
    internal (int Left, int Top, int Right, int Bottom) Bounds => GetWindowRect(_handle, out var r) ? (r.Left, r.Top, r.Right, r.Bottom) : default;
    internal long NativeStyle => GetWindowLongPtr(_handle, ExtendedStyle);

    private nint Hook(nint window, int message, nint w, nint l, ref bool handled)
    {
        switch (message)
        {
            case MouseActivate: // Aceita o clique sem tirar o foco do jogo.
                handled = true;
                return NoActivateOnClick;
            case PositionChanged when _backdrop is not null: // Mudou de lugar, de tamanho, de ordem ou de visibilidade.
                FollowBackdrop();
                break;
            case DisplayChange or ScaleChange: // Mudança de resolução, de monitores ou de escala.
                Dispatcher.BeginInvoke(() =>
                {
                    Place();
                    FollowBackdrop(); // Os cantos mudam com a escala, mesmo sem mudar de lugar.
                });
                break;
        }

        return 0;
    }
}
