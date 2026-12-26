using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using T9Boost.App.Experience;
using T9Boost.Core.Experience;
using T9Boost.Windows.Glass;

namespace T9Boost.App.Controls;

/// <summary>
/// Prévia do vidro líquido. Não é um desenho à parte: é a mesma superfície usada na central de controle, com o mesmo cálculo, sobre o papel
/// de parede do usuário.
/// </summary>
public sealed class SurfacePreview : Grid
{
    public static readonly DependencyProperty LookProperty = DependencyProperty.Register(nameof(Look), typeof(SurfaceSettings), typeof(SurfacePreview), new((d, _) => ((SurfacePreview)d).Paint()));
    private const int SceneHeight = 210, PaneWidth = 380, PaneHeight = 124;
    private readonly GlassSurface _surface = new() { Width = PaneWidth, Height = PaneHeight, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };

    public SurfacePreview()
    {
        Height = SceneHeight;
        ClipToBounds = true;
        var title = new TextBlock { Text = "Liquid Glass", FontSize = 20, FontWeight = FontWeights.SemiBold };
        var note = new TextBlock { Text = "A mesma superfície da central de controle e da pesquisa.", FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new(0, 6, 0, 0) };
        title.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        note.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        _surface.Child = new StackPanel { Margin = new(24, 0, 24, 0), VerticalAlignment = VerticalAlignment.Center, Children = { title, note } };
        Children.Add(_surface);
        IsVisibleChanged += (_, _) => Paint();
    }

    public SurfaceSettings? Look { get => (SurfaceSettings?)GetValue(LookProperty); set => SetValue(LookProperty, value); }

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        Clip = new RectangleGeometry(new(0, 0, ActualWidth, ActualHeight), 12, 12);
        Paint();
    }

    private void Paint()
    {
        if (!IsVisible || Look is not { } look || ActualWidth < PaneWidth) return;
        int width = (int)ActualWidth, height = (int)ActualHeight;
        if (Background is not ImageBrush { ImageSource: BitmapSource scene } || scene.PixelWidth != width) Background = Scene(width, height, out scene);
        const int edge = GlassSurface.Edge * GlassSurface.Reduction;
        var area = new Int32Rect((width - PaneWidth) / 2 - edge, (height - PaneHeight) / 2 - edge, PaneWidth + (2 * edge), PaneHeight + (2 * edge));
        var small = new TransformedBitmap(new CroppedBitmap(scene, area), new ScaleTransform(1.0 / GlassSurface.Reduction, 1.0 / GlassSurface.Reduction));
        var data = new byte[small.PixelWidth * small.PixelHeight * 4];
        small.CopyPixels(data, small.PixelWidth * 4, 0);
        _surface.Paint(new(data, small.PixelWidth, small.PixelHeight), look, WindowsInterface.IsDark, 1);
    }

    private static ImageBrush Scene(int width, int height, out BitmapSource scene)
    {
        var visual = new DrawingVisual();
        using (var drawing = visual.RenderOpen()) drawing.DrawRectangle(new ImageBrush(GlassPreview.Load()) { Stretch = Stretch.UniformToFill }, null, new(0, 0, width, height));
        var image = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        image.Render(visual);
        image.Freeze();
        scene = image;
        return new(image) { Stretch = Stretch.UniformToFill };
    }
}

/// <summary>Linha de ajuste: nome e explicação à esquerda, controle à direita.</summary>
public sealed class OptionRow : HeaderedContentControl
{
    public static readonly DependencyProperty NoteProperty = DependencyProperty.Register(nameof(Note), typeof(string), typeof(OptionRow), new(""));
    public string Note { get => (string)GetValue(NoteProperty); set => SetValue(NoteProperty, value); }
}
