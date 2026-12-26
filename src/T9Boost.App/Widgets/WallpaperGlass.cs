using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using T9Boost.App.Services;
using T9Boost.Core.Common;
using T9Boost.Core.Experience;
using T9Boost.Core.Performance;
using T9Boost.Windows.Desktop;

namespace T9Boost.App.Widgets;

/// <summary>
/// Fundo de vidro dos widgets. Eles ficam sempre colados ao papel de parede, então basta desfocá-lo uma vez por monitor, em tamanho
/// reduzido, e mostrar em cada widget o pedaço que está atrás dele. Não há desfoque ao vivo nem uso da placa de vídeo.
/// </summary>
internal sealed class WallpaperGlass
{
    private const int Width = 480;
    private const double Blur = 11;
    private readonly Dictionary<string, (WallpaperReading Source, NativeRect Bounds, BitmapSource Picture)> _ready = [];

    /// <summary>Pedaço desfocado do papel de parede sob esta área, em pixels da tela.</summary>
    public Brush Behind(ScreenArea screen, NativeRect area)
    {
        var (picture, box) = Find(screen, area);
        var brush = new ImageBrush(picture) { ViewboxUnits = BrushMappingMode.Absolute, Stretch = Stretch.Fill, Viewbox = box };
        brush.Freeze();
        return brush;
    }

    /// <summary>Luz média do papel de parede nesta área, para escolher entre texto claro e escuro.</summary>
    public double Luminance(ScreenArea screen, NativeRect area)
    {
        var (picture, box) = Find(screen, area);
        int left = Math.Clamp((int)box.X, 0, picture.PixelWidth - 1), top = Math.Clamp((int)box.Y, 0, picture.PixelHeight - 1);
        var cut = new Int32Rect(left, top, Math.Clamp((int)Math.Ceiling(box.Width), 1, picture.PixelWidth - left), Math.Clamp((int)Math.Ceiling(box.Height), 1, picture.PixelHeight - top));
        var data = new byte[cut.Width * cut.Height * 4];
        picture.CopyPixels(cut, data, cut.Width * 4, 0);
        return LiquidGlass.Luminance(new(data, cut.Width, cut.Height));
    }

    private (BitmapSource Picture, Rect Box) Find(ScreenArea screen, NativeRect area)
    {
        var bounds = Screens.BoundsOf(screen.Id);
        if (bounds.Width <= 0) bounds = new() { Left = screen.Left, Top = screen.Top, Right = screen.Right, Bottom = screen.Bottom };
        if (!_ready.TryGetValue(screen.Id, out var ready) || !Same(ready.Bounds, bounds)) _ready[screen.Id] = ready = Render(DesktopProbe.Wallpaper(screen), bounds);
        var scale = ready.Picture.PixelWidth / (double)bounds.Width;
        return (ready.Picture, new Rect((area.Left - bounds.Left) * scale, (area.Top - bounds.Top) * scale, Math.Max(1, area.Width * scale), Math.Max(1, area.Height * scale)));
    }

    /// <summary>Descarta o que ficou diferente do papel de parede atual. Verdadeiro se algum mudou.</summary>
    public bool Refresh()
    {
        var changed = false;
        foreach (var screen in Screens.All().Where(s => _ready.ContainsKey(s.Id)))
            if (_ready[screen.Id].Source != DesktopProbe.Wallpaper(screen)) changed |= _ready.Remove(screen.Id);
        return changed;
    }

    public bool IsEmpty => _ready.Count == 0;
    public void Clear() => _ready.Clear();

    private static bool Same(NativeRect a, NativeRect b) => (a.Left, a.Top, a.Right, a.Bottom) == (b.Left, b.Top, b.Right, b.Bottom);

    private static (WallpaperReading, NativeRect, BitmapSource) Render(WallpaperReading source, NativeRect bounds)
    {
        var scale = Width / (double)bounds.Width;
        var height = Math.Max(1, (int)Math.Round(bounds.Height * scale));
        var scene = new Rect(0, 0, Width, height);
        var visual = new DrawingVisual { Effect = new BlurEffect { Radius = Blur, KernelType = KernelType.Gaussian, RenderingBias = RenderingBias.Performance } };
        using (var dc = visual.RenderOpen())
        {
            var wide = scene;
            wide.Inflate(Blur * 2, Blur * 2); // Para as bordas não escurecerem com o desfoque.
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(source.Red, source.Green, source.Blue)), null, wide);
            if (source.File is not null && Picture(source, scale, bounds) is { } picture) dc.DrawRectangle(picture, null, wide);
        }

        var image = new RenderTargetBitmap(Width, height, 96, 96, PixelFormats.Pbgra32);
        image.Render(visual);
        image.Freeze();
        return (source, bounds, image);
    }

    private static ImageBrush? Picture(WallpaperReading source, double scale, NativeRect bounds)
    {
        try
        {
            using var stream = File.OpenRead(source.File!);
            var natural = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0];
            var (width, height) = (natural.PixelWidth, natural.PixelHeight);
            stream.Position = 0;
            var picture = new BitmapImage();
            picture.BeginInit();
            (picture.CacheOption, picture.CreateOptions, picture.DecodePixelWidth, picture.StreamSource) = (BitmapCacheOption.OnLoad, BitmapCreateOptions.IgnoreColorProfile, Math.Min(width, Width * 2), stream);
            picture.EndInit();
            picture.Freeze();
            var brush = new ImageBrush(picture) { ViewportUnits = BrushMappingMode.Absolute };
            var all = source.Fit == WallpaperFit.Span ? Screens.Virtual : bounds;
            var area = new Rect((all.Left - bounds.Left) * scale, (all.Top - bounds.Top) * scale, all.Width * scale, all.Height * scale);
            var size = new Size(width * scale, height * scale);
            (brush.Stretch, brush.Viewport, brush.TileMode) = source.Fit switch
            {
                WallpaperFit.Tile => (Stretch.Fill, new Rect(size), TileMode.Tile),
                WallpaperFit.Center => (Stretch.Fill, new Rect(new Point((area.Width - size.Width) / 2, (area.Height - size.Height) / 2), size), TileMode.None),
                WallpaperFit.Stretch => (Stretch.Fill, area, TileMode.FlipXY),
                WallpaperFit.Fit => (Stretch.Uniform, area, TileMode.None),
                _ => (Stretch.UniformToFill, area, TileMode.FlipXY),
            };
            return brush;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException or System.Runtime.InteropServices.COMException or ArgumentException or OverflowException)
        {
            LocalLog.Info($"Papel de parede não lido para os widgets: {e.GetType().Name}.");
            return null; // Fica a cor de fundo do Windows.
        }
    }
}
