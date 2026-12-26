using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using T9Boost.App.Services;
using T9Boost.Core.Experience;
using T9Boost.Core.Performance;
using T9Boost.Windows.Desktop;
using T9Boost.Windows.Glass;
using static T9Boost.App.Services.WindowInterop;

namespace T9Boost.App.Experience;

/// <summary>
/// Barra superior de um monitor. O espaço é reservado pelo recurso oficial de barras do Windows, que o devolve quando a janela fecha. Atrás
/// dela só há o papel de parede, então o vidro é ele desfocado, sem captura contínua.
/// </summary>
internal sealed partial class MenuBarWindow : Window
{
    private const int LineHeight = 28;
    private readonly ExperienceController _controller;
    private readonly string _screen;
    private EdgeBar? _edge;
    private nint _handle;
    private bool _placing, _hidden, _covered, _closed;
    private bool? _light;

    public MenuBarWindow(ExperienceController controller, string screen)
    {
        (_controller, _screen) = (controller, screen);
        InitializeComponent();
        Root.Resources.MergedDictionaries.Add(GlassSurface.Ink(true));
        DataContext = controller.Bar;
        Left = Top = -10000;
        (Width, Height) = (400, LineHeight);
        SourceInitialized += (_, _) =>
        {
            var source = (HwndSource)PresentationSource.FromVisual(this);
            _handle = source.Handle;
            source.CompositionTarget!.RenderMode = RenderMode.SoftwareOnly;
            source.AddHook(Hook);
            SetWindowLongPtr(_handle, ExtendedStyle, GetWindowLongPtr(_handle, ExtendedStyle) | (nint)(NoActivate | ToolWindow));
            _edge = new(_handle);
        };
    }

    internal nint Handle => _handle;
    internal bool IsReserved => _edge is { IsReserved: true };

    /// <summary>Recolhida pela ocultação automática.</summary>
    internal bool IsHidden => _hidden;
    internal bool IsInkLight => _light == true;
    internal NativeRect Area => GetWindowRect(_handle, out var r) ? r : default;

    /// <summary>Posição, reserva e aparência conforme as preferências.</summary>
    public void Apply()
    {
        if (_handle == 0 || _placing || _closed || Screens.All().FirstOrDefault(s => s.Id == _screen) is not { } screen) return;
        _placing = true; // Reservar o espaço faz o Windows avisar a própria barra.
        try
        {
            var bounds = ExperienceController.BoundsOf(screen);
            var height = (int)Math.Round(LineHeight * screen.Scale);
            var area = bounds with { Bottom = bounds.Top + height };
            if (_controller.Options.MenuBar.AutoHide) _edge!.Release();
            else area = _edge!.Reserve(bounds, height);
            _hidden = _controller.Options.MenuBar.AutoHide && !_controller.Menus.IsOpen;
            Move(area);
            Paint();
        }
        finally
        {
            _placing = false;
        }
    }

    public void Paint()
    {
        if (_handle == 0 || Screens.All().FirstOrDefault(s => s.Id == _screen) is not { } screen) return;
        var (options, dark) = (_controller.Options, WindowsInterface.IsDark);
        var bounds = ExperienceController.BoundsOf(screen);
        var area = new NativeRect { Left = bounds.Left, Top = bounds.Top, Right = bounds.Right, Bottom = bounds.Top + (int)Math.Round(LineHeight * screen.Scale) };
        var tone = dark ? Color.FromRgb(0x16, 0x18, 0x1E) : Color.FromRgb(0xF6, 0xF7, 0xFA);
        var opacity = options.MenuBar.Opacity / 100.0;
        // Recolhida, ela abre por cima das janelas: sem fundo, o texto ficaria sobre qualquer coisa.
        if (options.MenuBar.AutoHide) opacity = Math.Max(opacity, 0.85);
        Backdrop.Background = options.Surface.Blur > 0 ? _controller.Glass.Behind(screen, area) : null;
        Tone.Background = GlassSurface.Solid(tone, Math.Max(opacity, 0.004));
        var light = LiquidGlass.NeedsLightText(LiquidGlass.Tinted(_controller.Glass.Luminance(screen, area), LiquidGlass.Luminance(tone.R, tone.G, tone.B), opacity));
        if (_light == light) return;
        _light = light;
        Root.Resources.MergedDictionaries[0] = GlassSurface.Ink(light);
    }

    /// <summary>Ocultação automática: aparece com o ponteiro no topo do monitor e some quando ele se afasta.</summary>
    public void Follow(int x, int y)
    {
        if (Screens.All().FirstOrDefault(s => s.Id == _screen) is not { } screen) return;
        var bounds = ExperienceController.BoundsOf(screen);
        var height = (int)Math.Round(LineHeight * screen.Scale);
        var inside = x >= bounds.Left && x < bounds.Right && y >= bounds.Top;
        var wanted = _hidden ? inside && y <= bounds.Top + 1 && !ActiveWindow.IsFullScreen : (inside && y < bounds.Top + height + 8) || _controller.Menus.IsOpen || _controller.Popup is not null;
        if (wanted == !_hidden) return;
        _hidden = !wanted;
        Move(bounds with { Bottom = bounds.Top + height });
    }

    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        base.OnClosed(e);
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        _edge?.Dispose(); // Antes de a janela deixar de existir, para o Windows devolver o espaço na hora.
    }

    private void Move(Bounds area)
    {
        var top = _hidden ? area.Top - area.Height - 4 : area.Top;
        SetWindowPos(_handle, _covered ? Bottom : TopMost, area.Left, top, area.Width, area.Height, WithoutActivating);
    }

    private nint Hook(nint window, int message, nint w, nint l, ref bool handled)
    {
        if (message == EdgeBar.ExplorerRestarted)
        {
            _edge!.Forget();
            _controller.Rebuild();
            return 0;
        }

        switch (message)
        {
            case MouseActivate:
                handled = true;
                return NoActivateOnClick;
            case DisplayChange or ScaleChange:
                _controller.Rebuild();
                return 0;
            case EdgeBar.Message when w == EdgeBar.PositionChanged && !_placing:
                Dispatcher.BeginInvoke(Apply);
                return 0;
            case EdgeBar.Message when w == EdgeBar.FullScreen:
                // Um vídeo ou programa em tela cheia neste monitor fica por cima da barra.
                _covered = l != 0;
                SetWindowPos(_handle, _covered ? Bottom : TopMost, 0, 0, 0, 0, KeepSize | KeepPosition | WithoutActivating);
                return 0;
            default:
                return 0;
        }
    }
}
