using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using T9Boost.App.Services;
using T9Boost.Core.Experience;
using T9Boost.Core.Performance;
using T9Boost.Windows.Desktop;
using T9Boost.Windows.Glass;
using static T9Boost.App.Services.WindowInterop;

namespace T9Boost.App.Experience;

/// <summary>
/// Janela flutuante de vidro, usada pela central de controle e pela pesquisa. O que está atrás é fotografado uma vez, na abertura: um vídeo
/// por baixo não se move dentro do vidro, e em troca não há desfoque contínuo. Fecha ao clicar fora ou com Esc.
/// </summary>
internal sealed class GlassPopup : Window
{
    /// <summary>Espaço em volta para a sombra.</summary>
    private static readonly Thickness Room = new(36, 28, 36, 46);
    private readonly GlassSurface _surface = new();
    private readonly SurfaceSettings _look;
    private readonly int _tallest;
    private Pixels? _behind;
    private nint _handle;
    private bool _shown, _closing;

    /// <param name="tallest">Altura máxima que o conteúdo pode alcançar enquanto aberto.</param>
    public GlassPopup(string title, UIElement content, double width, int tallest, SurfaceSettings look)
    {
        (_look, _tallest) = (look, tallest);
        Title = title;
        (WindowStyle, ResizeMode, AllowsTransparency, Background) = (WindowStyle.None, ResizeMode.NoResize, true, Brushes.Transparent);
        (ShowInTaskbar, ShowActivated, Topmost, SizeToContent, UseLayoutRounding, Opacity) = (false, false, true, SizeToContent.WidthAndHeight, true, 0);
        Left = Top = -10000;
        _surface.Width = width;
        _surface.MaxHeight = tallest;
        _surface.Margin = Room;
        _surface.Child = content;
        _surface.VerticalAlignment = VerticalAlignment.Top;
        Content = _surface;
        SourceInitialized += (_, _) =>
        {
            var source = (HwndSource)PresentationSource.FromVisual(this);
            _handle = source.Handle;
            source.CompositionTarget!.RenderMode = RenderMode.SoftwareOnly;
            SetWindowLongPtr(_handle, ExtendedStyle, GetWindowLongPtr(_handle, ExtendedStyle) | (nint)ToolWindow);
        };
        _surface.SizeChanged += (_, _) =>
        {
            if (_shown) Paint();
        };
        Deactivated += (_, _) => Dismiss();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            Dismiss();
        };
    }

    internal GlassSurface Surface => _surface;
    internal nint Handle => _handle;

    /// <summary>Área da superfície na tela, sem a sombra.</summary>
    internal NativeRect Area
    {
        get
        {
            if (!GetWindowRect(_handle, out var r)) return default;
            var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
            int left = r.Left + (int)Math.Round(Room.Left * scale), top = r.Top + (int)Math.Round(Room.Top * scale);
            return new() { Left = left, Top = top, Right = left + (int)Math.Round(_surface.ActualWidth * scale), Bottom = top + (int)Math.Round(_surface.ActualHeight * scale) };
        }
    }

    /// <param name="place">Canto superior esquerdo da superfície, a partir da área útil do monitor e do tamanho dela em pixels.</param>
    public void Open(ScreenArea screen, Func<ScreenArea, int, int, (int X, int Y)> place)
    {
        Show();
        // Primeiro no monitor certo, para a escala dele valer no tamanho; ainda invisível.
        SetWindowPos(_handle, 0, screen.Left, screen.Top, 0, 0, KeepSize | KeepOrder | WithoutActivating);
        UpdateLayout();
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        int width = (int)Math.Round(_surface.ActualWidth * scale), height = (int)Math.Round(_surface.ActualHeight * scale);
        var (x, y) = place(screen, width, height);
        SetWindowPos(_handle, 0, x - (int)Math.Round(Room.Left * scale), y - (int)Math.Round(Room.Top * scale), 0, 0, KeepSize | KeepOrder | WithoutActivating);
        const int edge = GlassSurface.Edge * GlassSurface.Reduction;
        _behind = ScreenCapture.Take(new(x - edge, y - edge, x + width + edge, y + (int)(_tallest * scale) + edge), GlassSurface.Reduction);
        _shown = true;
        Paint();
        Appear();
        TakeFocus(_handle);
        Activate();
    }

    public void Dismiss()
    {
        if (_closing) return;
        _closing = true;
        if (!Animated)
        {
            Close();
            return;
        }

        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(110));
        fade.Completed += (_, _) => Close();
        BeginAnimation(OpacityProperty, fade);
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        _closing = true;
        _behind = null;
    }

    private bool Animated => _look.Animations && SystemParameters.ClientAreaAnimation;

    private void Paint()
    {
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var behind = _behind?.Crop(0, 0, (int)(_surface.ActualWidth * scale / GlassSurface.Reduction) + (2 * GlassSurface.Edge), (int)(_surface.ActualHeight * scale / GlassSurface.Reduction) + (2 * GlassSurface.Edge));
        _surface.Paint(behind, _look, WindowsInterface.IsDark, scale);
    }

    private void Appear()
    {
        if (!Animated)
        {
            Opacity = 1;
            return;
        }

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var zoom = new ScaleTransform(1, 1);
        _surface.RenderTransformOrigin = new(0.5, 0);
        _surface.RenderTransform = zoom;
        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)));
        foreach (var axis in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty }) zoom.BeginAnimation(axis, new DoubleAnimation(0.96, 1, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
    }

    /// <summary>Espera o conteúdo assentar antes de focar um campo.</summary>
    internal void Focus(IInputElement element) => Dispatcher.BeginInvoke(DispatcherPriority.Input, () => Keyboard.Focus(element));
}
