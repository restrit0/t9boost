using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using T9Boost.Core.Common;
using T9Boost.Core.Glass;
using T9Boost.Windows.Glass;

namespace T9Boost.App.Controls;

/// <summary>
/// Aproximação do efeito sobre o papel de parede real. É uma imagem parada: só é desenhada de novo quando o nível, os componentes ou o
/// tamanho mudam.
/// </summary>
public sealed class GlassPreview : FrameworkElement
{
    public static readonly DependencyProperty LevelProperty = DependencyProperty.Register(nameof(Level), typeof(GlassLevel), typeof(GlassPreview), new FrameworkPropertyMetadata(GlassLevel.Light, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty PartsProperty = DependencyProperty.Register(nameof(Parts), typeof(IReadOnlyList<GlassPart>), typeof(GlassPreview), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty IsDarkProperty = DependencyProperty.Register(nameof(IsDark), typeof(bool), typeof(GlassPreview), new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    private const int SceneWidth = 960, SceneHeight = 400;
    private static readonly Rect Scene = new(0, 0, SceneWidth, SceneHeight);
    private readonly Dictionary<double, ImageSource> _blurred = [];
    private ImageSource? _wallpaper;

    public static readonly DependencyProperty DockProperty = DependencyProperty.Register(nameof(Dock), typeof(DockSettings), typeof(GlassPreview), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public GlassLevel Level { get => (GlassLevel)GetValue(LevelProperty); set => SetValue(LevelProperty, value); }
    public IReadOnlyList<GlassPart>? Parts { get => (IReadOnlyList<GlassPart>?)GetValue(PartsProperty); set => SetValue(PartsProperty, value); }
    public DockSettings? Dock { get => (DockSettings?)GetValue(DockProperty); set => SetValue(DockProperty, value); }
    public bool IsDark { get => (bool)GetValue(IsDarkProperty); set => SetValue(IsDarkProperty, value); }

    protected override Size MeasureOverride(Size available)
    {
        var width = double.IsInfinity(available.Width) ? SceneWidth : available.Width;
        return new(width, width * SceneHeight / SceneWidth);
    }

    protected override void OnRender(DrawingContext drawing)
    {
        if (ActualWidth <= 0) return;
        _wallpaper ??= Load();
        var scale = ActualWidth / SceneWidth;
        drawing.PushTransform(new ScaleTransform(scale, scale));
        drawing.PushClip(new RectangleGeometry(Scene, 12, 12));
        drawing.DrawImage(_wallpaper, Scene);
        var (blur, tint) = GlassPlan.Strength(Level);
        var tone = IsDark ? Color.FromRgb(0x20, 0x20, 0x20) : Color.FromRgb(0xF3, 0xF3, 0xF3);

        // Explorador: o mesmo fundo da barra. Sem ela, com o Mica, só as cores do papel de parede; nos demais, transparência de verdade.
        const int windowsBlur = 30;
        var window = new Rect(70, 34, 560, 292);
        if (Parts is { } parts && FolderFill.For(new() { Parts = parts, Dock = Dock ?? new() }, IsDark) is { } fill) Pane(drawing, window, 9, true, fill.Blur ? windowsBlur : 0, fill.Opacity / 100.0, Color.FromRgb(fill.Red, fill.Green, fill.Blue));
        else Pane(drawing, window, 9, Has(GlassPart.Explorer), GlassPlan.ExplorerMaterial(Level, IsDark).StartsWith("mica", StringComparison.Ordinal) ? 60 : blur, Level switch { GlassLevel.Light => 0.8, GlassLevel.Balanced => 0.6, _ => 0.35 }, tone);
        DrawExplorer(drawing, window);

        var start = new Rect(668, 74, 222, 252);
        Pane(drawing, start, 9, Has(GlassPart.StartMenu), blur, tint, tone);
        DrawStart(drawing, start);

        var dock = Has(GlassPart.Taskbar) ? (Dock ?? new()).Normalize() : null;
        var ink = IsDark || dock?.Mode == TaskbarMode.DarkDock ? Colors.White : Colors.Black;
        if (dock?.Mode == TaskbarMode.DarkDock) tone = Color.FromRgb(0x0B, 0x0C, 0x10);
        if (dock is { Enabled: true }) DrawDock(drawing, dock, tone, ink);
        else
        {
            var bar = new Rect(0, SceneHeight - 44, SceneWidth, 44);
            if (dock is null) Pane(drawing, bar, 0, false, 0, 1, tone);
            else if (dock.HasBackground) Pane(drawing, bar, 0, true, dock.Blur, dock.Opacity / 100.0, tone);
            DrawTaskbar(drawing, bar, dock?.Hidden ?? TaskbarItems.None, ink);
        }

        drawing.Pop();
        drawing.Pop();
    }

    private bool Has(GlassPart part) => Parts?.Contains(part) == true;

    private void Pane(DrawingContext drawing, Rect area, double radius, bool glass, double blur, double tint, Color tone)
    {
        var shape = new RectangleGeometry(area, radius, radius);
        if (glass)
        {
            drawing.PushClip(shape);
            drawing.DrawImage(blur > 0 ? Blurred(blur) : _wallpaper, Scene);
            drawing.Pop();
        }

        var line = new Pen(new SolidColorBrush(IsDark ? Color.FromArgb(0x40, 255, 255, 255) : Color.FromArgb(0x30, 0, 0, 0)), 1);
        drawing.DrawGeometry(new SolidColorBrush(tone) { Opacity = glass ? tint : 1 }, radius > 0 ? line : null, shape);
    }

    private ImageSource Blurred(double radius)
    {
        if (_blurred.TryGetValue(radius, out var ready)) return ready;
        var visual = new DrawingVisual { Effect = new BlurEffect { Radius = radius, KernelType = KernelType.Gaussian, RenderingBias = RenderingBias.Performance } };
        using (var drawing = visual.RenderOpen())
        {
            // Maior que a cena, para as bordas não escurecerem com o desfoque.
            var wide = Scene;
            wide.Inflate(radius, radius);
            drawing.DrawImage(_wallpaper, wide);
        }

        var image = new RenderTargetBitmap(SceneWidth, SceneHeight, 96, 96, PixelFormats.Pbgra32);
        image.Render(visual);
        image.Freeze();
        return _blurred[radius] = image;
    }

    private void DrawExplorer(DrawingContext drawing, Rect area)
    {
        Text(drawing, "Documentos", area.X + 20, area.Y + 11, 12.5, 1);
        foreach (var i in Enumerable.Range(0, 3)) Bar(drawing, area.Right - 78 + (i * 22), area.Y + 16, 10, 2, 0.7);
        Bar(drawing, area.X + 16, area.Y + 42, area.Width - 32, 24, 0.08, 5);
        Text(drawing, "Este Computador  ›  Documentos", area.X + 28, area.Y + 46, 11, 0.8);
        foreach (var (name, i) in new[] { "Início", "Área de Trabalho", "Downloads", "Imagens", "Vídeos" }.Select((n, i) => (n, i))) Text(drawing, name, area.X + 24, area.Y + 88 + (i * 27), 11.5, 0.85);
        foreach (var (name, i) in new[] { "Projetos", "Fotos", "Clientes", "Contratos", "Modelos", "Viagens" }.Select((n, i) => (n, i)))
        {
            double x = area.X + 180 + (i % 3 * 122), y = area.Y + 90 + (i / 3 * 96);
            var folder = new SolidColorBrush(Color.FromRgb(0xF5, 0xC2, 0x4B));
            drawing.DrawRoundedRectangle(folder, null, new(x, y, 22, 10), 3, 3);
            drawing.DrawRoundedRectangle(folder, null, new(x, y + 5, 50, 36), 4, 4);
            Text(drawing, name, x - 2, y + 48, 11.5, 0.95);
        }
    }

    private void DrawStart(DrawingContext drawing, Rect area)
    {
        Bar(drawing, area.X + 16, area.Y + 16, area.Width - 32, 24, 0.1, 12);
        Text(drawing, "Fixado", area.X + 18, area.Y + 52, 11.5, 0.95);
        Color[] colors = [Colors.DodgerBlue, Colors.MediumSeaGreen, Colors.Orange, Colors.MediumPurple, Colors.Crimson, Colors.Teal, Colors.SlateBlue, Colors.Goldenrod];
        for (var i = 0; i < colors.Length; i++) drawing.DrawRoundedRectangle(new SolidColorBrush(colors[i]), null, new(area.X + 22 + (i % 4 * 48), area.Y + 82 + (i / 4 * 50), 28, 28), 6, 6);
        Text(drawing, "Recomendações", area.X + 18, area.Y + 188, 11.5, 0.95);
        Bar(drawing, area.X + 20, area.Y + 214, 84, 5, 0.35);
        Bar(drawing, area.X + 120, area.Y + 214, 72, 5, 0.35);
    }

    /// <summary>Iniciar, os botões do Windows que continuam visíveis e alguns aplicativos.</summary>
    private static List<Color> Buttons(TaskbarItems hidden)
    {
        List<Color> buttons = [Color.FromRgb(0x2B, 0x8C, 0xFF)];
        if (!hidden.HasFlag(TaskbarItems.Search)) buttons.Add(Colors.Gray);
        if (!hidden.HasFlag(TaskbarItems.TaskView)) buttons.Add(Colors.DarkGray);
        buttons.AddRange([Color.FromRgb(0xF5, 0xC2, 0x4B), Colors.MediumSeaGreen, Colors.MediumPurple, Colors.Orange, Colors.Crimson]);
        return buttons;
    }

    private void DrawTaskbar(DrawingContext drawing, Rect area, TaskbarItems hidden, Color ink)
    {
        var buttons = Buttons(hidden);
        for (var i = 0; i < buttons.Count; i++) drawing.DrawRoundedRectangle(new SolidColorBrush(buttons[i]), null, new((SceneWidth - (buttons.Count * 40)) / 2.0 + 9 + (i * 40), area.Y + 11, 22, 22), 5, 5);
        Text(drawing, DateTime.Now.ToString("HH:mm", CultureInfo.InvariantCulture), area.Right - 62, area.Y + 13, 12, 1, ink);
    }

    /// <summary>A barra nas medidas escolhidas, na mesma redução do restante da cena.</summary>
    private void DrawDock(DrawingContext drawing, DockSettings dock, Color tone, Color ink)
    {
        const double reduction = 0.86;
        var buttons = Buttons(dock.Hidden);
        double height = dock.Height * reduction, icon = dock.IconSize * reduction, step = (dock.IconSize + dock.Spacing) * reduction, gap = dock.TrayGap * reduction, radius = dock.Radius * reduction, tray = 132, padding = dock.Padding * reduction;
        double width = (step * buttons.Count) + (2 * padding), top = SceneHeight - (dock.Bottom * reduction) - height, edge = dock.Side * reduction;
        var beside = dock.Tray == TrayPlacement.Beside;
        var bar = new Rect((SceneWidth - (beside ? width + gap + tray : width)) / 2, top, width, height);
        var corner = new Rect(beside ? bar.Right + gap : SceneWidth - edge - tray, top, tray, height);
        if (dock.HasBackground)
            foreach (var area in new[] { bar, corner }) Pane(drawing, area, radius, true, dock.Blur, dock.Opacity / 100.0, tone);
        for (var i = 0; i < buttons.Count; i++)
            drawing.DrawRoundedRectangle(new SolidColorBrush(buttons[i]), null, new(bar.X + padding + (i * step) + ((step - icon) / 2), top + ((height - icon) / 2), icon, icon), icon / 4.5, icon / 4.5);
        for (var i = 0; i < 3; i++) drawing.DrawEllipse(new SolidColorBrush(ink) { Opacity = 0.85 }, null, new(corner.X + 18 + (i * 17), top + (height / 2)), 4, 4);
        Text(drawing, DateTime.Now.ToString("HH:mm", CultureInfo.InvariantCulture), corner.Right - 54, top + (height / 2) - 9, 12.5, 1, ink);
    }

    private SolidColorBrush Ink(double opacity) => new(IsDark ? Colors.White : Colors.Black) { Opacity = opacity };
    private void Bar(DrawingContext drawing, double x, double y, double width, double height, double opacity, double radius = 1) => drawing.DrawRoundedRectangle(Ink(opacity), null, new(x, y, width, height), radius, radius);

    private void Text(DrawingContext drawing, string text, double x, double y, double size, double opacity, Color? ink = null) =>
        drawing.DrawText(new(text, Format.Culture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), size, ink is { } color ? new SolidColorBrush(color) { Opacity = opacity } : Ink(opacity), VisualTreeHelper.GetDpi(this).PixelsPerDip), new(x, y));

    /// <summary>O papel de parede já reduzido e recortado para a cena. Sem ele, um fundo nas cores do T9Boost.</summary>
    private static ImageSource Load()
    {
        var visual = new DrawingVisual();
        using (var drawing = visual.RenderOpen())
        {
            try
            {
                if (WindowsInterface.Wallpaper is not { } file) throw new FileNotFoundException();
                var picture = new BitmapImage();
                using (var stream = File.OpenRead(file))
                {
                    picture.BeginInit();
                    (picture.CacheOption, picture.DecodePixelWidth, picture.StreamSource) = (BitmapCacheOption.OnLoad, SceneWidth, stream);
                    picture.EndInit();
                }

                drawing.DrawRectangle(new ImageBrush(picture) { Stretch = Stretch.UniformToFill }, null, Scene);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException or System.Runtime.InteropServices.COMException or ArgumentException)
            {
                drawing.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x0A, 0x2A, 0x5E), Color.FromRgb(0x2B, 0x8C, 0xFF), 35), null, Scene);
                for (var i = 0; i < 5; i++) drawing.DrawEllipse(new SolidColorBrush(Color.FromArgb(0x66, 0x9F, 0xD0, 0xFF)), null, new(120 + (i * 190), 90 + (i % 2 * 190)), 90, 90);
            }
        }

        var image = new RenderTargetBitmap(SceneWidth, SceneHeight, 96, 96, PixelFormats.Pbgra32);
        image.Render(visual);
        image.Freeze();
        return image;
    }
}
