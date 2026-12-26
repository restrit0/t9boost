using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using T9Boost.Core.Experience;

namespace T9Boost.App.Experience;

/// <summary>
/// Uma superfície de vidro líquido: sombra, fundo desfocado e dobrado nas bordas, cor, reflexo e contorno. O texto troca sozinho entre claro
/// e escuro conforme o que está atrás.
/// </summary>
[ContentProperty(nameof(Child))]
public sealed class GlassSurface : Grid
{
    /// <summary>A imagem de trás é tratada na metade do tamanho: o desfoque esconde a diferença.</summary>
    public const int Reduction = 2;

    /// <summary>Faixa capturada em volta, em pixels da imagem reduzida.</summary>
    public const int Edge = 14;

    /// <summary>Um menu tem pouco espaço em volta: a sombra é menor, para não aparecer cortada.</summary>
    public bool IsMenu { get; set; }

    private readonly Border _shadow = new(), _glass = new(), _tint = new(), _shine = new(), _line = new();
    private readonly ContentPresenter _content = new();
    private double _radius;

    public GlassSurface()
    {
        foreach (var layer in new[] { _shadow, _glass, _tint, _shine, _line }) Children.Add(layer);
        Children.Add(_content);
        _line.BorderThickness = new(1);
        _shadow.IsHitTestVisible = _glass.IsHitTestVisible = _shine.IsHitTestVisible = _line.IsHitTestVisible = false;
        Resources.MergedDictionaries.Add(new());
        SetInk(light: true);
    }

    public UIElement? Child { get => _content.Content as UIElement; set => _content.Content = value; }

    /// <summary>O texto está claro, sobre um fundo escuro.</summary>
    public bool IsInkLight { get; private set; }
    public bool HasGlass => _glass.Background is not null;

    /// <param name="behind">O que está atrás, em metade do tamanho e com a faixa em volta; nulo quando não pôde ser capturado.</param>
    /// <param name="dark">Tema do Windows: a cor da superfície é escura ou clara.</param>
    /// <param name="scale">Pixels da tela por unidade.</param>
    public void Paint(Pixels? behind, SurfaceSettings look, bool dark, double scale)
    {
        _radius = look.Radius;
        foreach (var layer in new[] { _shadow, _glass, _tint, _shine, _line }) layer.CornerRadius = new(_radius);
        var tone = dark ? Color.FromRgb(0x16, 0x18, 0x1E) : Color.FromRgb(0xF6, 0xF7, 0xFA);
        // Sem nada para mostrar atrás, a superfície fica quase opaca, para o texto continuar legível.
        var opacity = (behind is null ? Math.Max(look.Opacity, 92) : look.Opacity) / 100.0;
        double light = dark ? 0 : 1;
        if (behind is not null)
        {
            var picture = look.Blur == 0 ? behind.Crop(Edge, Edge, behind.Width - (2 * Edge), behind.Height - (2 * Edge))
                : LiquidGlass.Render(behind, Edge, (int)Math.Round(look.Blur * scale / Reduction), (int)Math.Round(_radius * scale / Reduction), look.Reflection / 100.0);
            light = LiquidGlass.Luminance(picture);
            // Sem desfoque, o que está atrás aparece ao vivo, pela transparência da própria janela.
            _glass.Background = look.Blur == 0 ? null : Brush(picture);
        }
        else
        {
            _glass.Background = null;
        }

        SetInk(LiquidGlass.NeedsLightText(LiquidGlass.Tinted(light, LiquidGlass.Luminance(tone.R, tone.G, tone.B), opacity)));
        // Um mínimo invisível, para o Windows entregar os cliques também no espaço vazio.
        _tint.Background = Solid(tone, Math.Max(opacity, 0.004));
        var shine = look.Reflection / 100.0;
        _shine.Background = Gradient(new(0, 0), new(0, 1), (0.16 * shine, 0), (0, 0.32), (0, 1));
        _line.BorderBrush = Gradient(new(0, 0), new(1, 1), (0.14 + (0.6 * shine), 0), (0.08 + (0.1 * shine), 0.45), (0.1 + (0.4 * shine), 1));
        _shadow.Background = look.Shadow > 0 ? Brushes.Black : null;
        _shadow.Effect = look.Shadow > 0 ? new DropShadowEffect { BlurRadius = IsMenu ? 16 : 34, ShadowDepth = IsMenu ? 5 : 9, Direction = 270, Opacity = look.Shadow / 100.0 * 0.8, RenderingBias = RenderingBias.Performance } : null;
        CutShadow();
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        CutShadow();
    }

    /// <summary>A sombra existe só em volta: por baixo do vidro ela o escureceria.</summary>
    private void CutShadow()
    {
        if (ActualWidth <= 0 || ActualHeight <= 0) return;
        const double room = 60;
        var around = new RectangleGeometry(new(-room, -room, ActualWidth + (2 * room), ActualHeight + (2 * room)));
        _shadow.Clip = new CombinedGeometry(GeometryCombineMode.Exclude, around, new RectangleGeometry(new(0, 0, ActualWidth, ActualHeight), _radius, _radius));
    }

    private void SetInk(bool light)
    {
        if (Resources.MergedDictionaries[0].Count > 0 && IsInkLight == light) return;
        IsInkLight = light;
        Resources.MergedDictionaries[0] = Ink(light);
    }

    /// <summary>As cores do tema escuro têm texto claro, e as do claro, texto escuro.</summary>
    internal static ResourceDictionary Ink(bool light)
    {
        var theme = new ResourceDictionary { Source = new($"pack://application:,,,/Themes/{(light ? "Dark" : "Light")}.xaml") };
        // Dentro do vidro, os blocos são véus da cor do texto, e não os cartões opacos da janela.
        var ink = ((SolidColorBrush)theme["Text"]).Color;
        theme["GlassTile"] = Solid(ink, 0.1);
        theme["GlassHover"] = Solid(ink, 0.18);
        theme["GlassMenu"] = Solid(((SolidColorBrush)theme["CardTop"]).Color, 0.97);
        theme["Muted"] = Solid(ink, 0.78);
        theme["Faint"] = Solid(ink, 0.6);
        theme["Track"] = theme["BorderStrong"] = Solid(ink, 0.24);
        return theme;
    }

    internal static ImageBrush Brush(Pixels picture)
    {
        var source = BitmapSource.Create(picture.Width, picture.Height, 96, 96, PixelFormats.Bgr32, null, picture.Data, picture.Stride);
        source.Freeze();
        var brush = new ImageBrush(source) { Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality);
        brush.Freeze();
        return brush;
    }

    internal static SolidColorBrush Solid(Color color, double opacity)
    {
        var brush = new SolidColorBrush(color) { Opacity = opacity };
        brush.Freeze();
        return brush;
    }

    private static LinearGradientBrush Gradient(Point start, Point end, params ReadOnlySpan<(double Opacity, double At)> stops)
    {
        var brush = new LinearGradientBrush { StartPoint = start, EndPoint = end };
        foreach (var (opacity, at) in stops) brush.GradientStops.Add(new(Color.FromArgb((byte)Math.Round(opacity * 255), 255, 255, 255), at));
        brush.Freeze();
        return brush;
    }
}
