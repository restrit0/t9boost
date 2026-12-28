using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using T9Boost.Core.Performance;
using static T9Boost.App.Services.WindowInterop;

namespace T9Boost.App.Services;

/// <summary>
/// Marcas das nove posições prontas, só enquanto algo é arrastado: um ponto em cada uma e o contorno do lugar onde a janela vai encaixar.
/// Fica logo atrás da janela arrastada, não recebe cliques nem foco, e só é redesenhada quando o lugar muda.
/// </summary>
internal sealed class MagnetGuide : Window
{
    private readonly int _width, _height, _margin;
    private readonly nint _dragged;
    private readonly Marks _marks;
    private nint _handle;

    private MagnetGuide(ScreenArea screen, int width, int height, int margin, nint dragged)
    {
        (Screen, _width, _height, _margin, _dragged) = (screen, width, height, margin, dragged);
        Title = "T9Boost - Posições";
        (WindowStyle, ResizeMode, AllowsTransparency, Background) = (WindowStyle.None, ResizeMode.NoResize, true, Brushes.Transparent);
        (ShowInTaskbar, ShowActivated, IsHitTestVisible) = (false, false, false);
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Themes/Dark.xaml") });
        Left = Top = -10000;
        Width = Height = 1;
        Content = _marks = new(this) { Opacity = 0 };
        SourceInitialized += (_, _) =>
        {
            var source = (HwndSource)PresentationSource.FromVisual(this);
            _handle = source.Handle;
            source.CompositionTarget!.RenderMode = RenderMode.SoftwareOnly; // Parada quase o tempo todo: a placa de vídeo fica livre.
            SetWindowLongPtr(_handle, ExtendedStyle, GetWindowLongPtr(_handle, ExtendedStyle) | (nint)(ToolWindow | NoActivate | ClickThrough));
            Cover();
        };
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(Cover);
    }

    public ScreenArea Screen { get; }
    internal MagnetSpot Spot { get; private set; }

    public static MagnetGuide Open(ScreenArea screen, int width, int height, int margin, nint dragged)
    {
        var guide = new MagnetGuide(screen, width, height, margin, dragged);
        guide.Show();
        guide.Cover(); // Ao mostrar, o WPF volta ao tamanho inicial.
        guide.Fade(1, null);
        return guide;
    }

    /// <summary>Destaca o lugar que está atraindo.</summary>
    public void Point(MagnetSpot spot)
    {
        var changed = (spot.Column, spot.Row) != (Spot.Column, Spot.Row);
        Spot = spot;
        if (changed) _marks.InvalidateVisual();
    }

    public void Leave() => Fade(0, Close);

    private void Cover()
    {
        SetWindowPos(_handle, _dragged, Screen.Left, Screen.Top, Screen.Right - Screen.Left, Screen.Bottom - Screen.Top, WithoutActivating);
        _marks.InvalidateVisual();
    }

    private void Fade(double to, Action? then)
    {
        if (!SystemParameters.ClientAreaAnimation)
        {
            _marks.Opacity = to;
            then?.Invoke();
            return;
        }

        var fade = new DoubleAnimation(to, TimeSpan.FromMilliseconds(140));
        Timeline.SetDesiredFrameRate(fade, 30);
        if (then is not null) fade.Completed += (_, _) => then();
        _marks.BeginAnimation(OpacityProperty, fade);
    }

    private sealed class Marks(MagnetGuide guide) : FrameworkElement
    {
        protected override void OnRender(DrawingContext drawing)
        {
            var dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
            var (screen, spot) = (guide.Screen, guide.Spot);
            Brush text = Brush("Text", 0.5), accent = Brush("Accent", 1), soft = Brush("Accent", 0.14), shade = Brush("Bg", 0.45);
            double right = (screen.Right - screen.Left) / dpi, bottom = (screen.Bottom - screen.Top) / dpi;
            foreach (var column in Magnet.Lines)
                foreach (var row in Magnet.Lines)
                {
                    var place = Place(Magnet.At(screen, column, row, guide._width, guide._height, guide._margin));
                    var center = new Point(place.X + (place.Width / 2), place.Y + (place.Height / 2));
                    drawing.DrawEllipse(shade, null, center, 5, 5); // Um fundo escuro mantém o ponto à vista em papel de parede claro.
                    drawing.DrawEllipse(text, null, center, 3, 3);
                }

            if (spot.IsPreset)
            {
                var pen = new Pen(accent, 1.5);
                pen.Freeze();
                drawing.DrawRoundedRectangle(soft, pen, Place(Magnet.At(screen, spot.Column, spot.Row, guide._width, guide._height, guide._margin)), 16, 16);
                return;
            }

            // Preso só em uma direção: uma linha fina mostra qual.
            var line = Brush("Accent", 0.55);
            if (spot.Column != MagnetLine.None) drawing.DrawRectangle(line, null, new(Along(spot.Column, right) - 0.5, 0, 1, bottom));
            if (spot.Row != MagnetLine.None) drawing.DrawRectangle(line, null, new(0, Along(spot.Row, bottom) - 0.5, right, 1));

            Rect Place(MagnetSpot at) => new((at.X - screen.Left) / dpi, (at.Y - screen.Top) / dpi, guide._width / dpi, guide._height / dpi);
            double Along(MagnetLine at, double length) => at switch { MagnetLine.Middle => length / 2, MagnetLine.End => length - (guide._margin * screen.Scale / dpi), _ => guide._margin * screen.Scale / dpi };

            Brush Brush(string key, double opacity)
            {
                var brush = new SolidColorBrush(((SolidColorBrush)guide.FindResource(key)).Color) { Opacity = opacity };
                brush.Freeze();
                return brush;
            }
        }
    }
}
