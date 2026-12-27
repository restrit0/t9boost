using System.Collections.Concurrent;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using T9Boost.App.Services;
using T9Boost.Core.Common;
using T9Boost.Core.Widgets;

namespace T9Boost.App.StartMenu;

/// <summary>
/// O céu de agora atrás da hora. As camadas são pintadas uma vez, fora da linha da interface, e depois só deslizam: as nuvens bem devagar e a
/// chuva ou a neve caindo. Parado com o menu fechado e quando as animações estão desligadas.
/// </summary>
public sealed class SkyView : Border
{
    private const int TileWidth = 500, TileHeight = 336;
    private const double Radius = 16;
    private static readonly ConcurrentDictionary<(WeatherSky, bool), Task<Layers>> Painted = new();

    public static readonly DependencyProperty SkyProperty = Register(nameof(Sky), WeatherSky.Clear), IsDayProperty = Register(nameof(IsDay), true), IsShownProperty = Register(nameof(IsShown), false),
        IsMovingProperty = DependencyProperty.Register(nameof(IsMoving), typeof(bool), typeof(SkyView), new PropertyMetadata(false, (d, _) => ((SkyView)d).Drift()));

    private readonly Grid _stage = new() { ClipToBounds = true };
    private readonly TranslateTransform _drift = new(), _fall = new();
    private (WeatherSky, bool)? _painted;

    private sealed record Layers(ImageSource Back, ImageSource? Clouds, ImageSource? Falling, bool IsSnow);

    public SkyView()
    {
        (Child, IsHitTestVisible) = (_stage, false);
        SizeChanged += (_, _) =>
        {
            Clip = new RectangleGeometry(new Rect(RenderSize), Radius, Radius);
            _painted = null;
            Paint();
        };
    }

    public WeatherSky Sky { get => (WeatherSky)GetValue(SkyProperty); set => SetValue(SkyProperty, value); }
    public bool IsDay { get => (bool)GetValue(IsDayProperty); set => SetValue(IsDayProperty, value); }

    /// <summary>Só depois de uma previsão de verdade: sem ela, nenhum céu é inventado.</summary>
    public bool IsShown { get => (bool)GetValue(IsShownProperty); set => SetValue(IsShownProperty, value); }
    public bool IsMoving { get => (bool)GetValue(IsMovingProperty); set => SetValue(IsMovingProperty, value); }

    internal bool IsPainted => _painted is not null && _stage.Children.Count > 0;

    /// <summary>Deixa o céu pronto antes de ele aparecer.</summary>
    public static Task PrepareAsync(WeatherSky sky, bool isDay) => LayersOf(sky, isDay);

    private static DependencyProperty Register<T>(string name, T value) => DependencyProperty.Register(name, typeof(T), typeof(SkyView), new PropertyMetadata(value, (d, _) => ((SkyView)d).Paint()));

    private static Task<Layers> LayersOf(WeatherSky sky, bool isDay) => Painted.GetOrAdd((sky, isDay), key => Task.Run(() =>
    {
        var (s, d) = key;
        return new Layers(Image(TileWidth, SkyPainter.Backdrop(TileWidth, TileHeight, s, d)), SkyPainter.HasClouds(s) ? Image(TileWidth * 2, SkyPainter.Clouds(TileWidth * 2, TileHeight, s, d)) : null,
            SkyPainter.Falls(s) ? Image(TileWidth, SkyPainter.Falling(TileWidth, TileHeight, s)) : null, s == WeatherSky.Snow);

        static BitmapSource Image(int width, byte[] pixels)
        {
            var image = BitmapSource.Create(width, TileHeight, 96, 96, PixelFormats.Pbgra32, null, pixels, width * 4);
            image.Freeze();
            return image;
        }
    }));

    private async void Paint()
    {
        var wanted = (Sky, IsDay);
        if (!IsShown || ActualWidth <= 0 || ActualHeight <= 0)
        {
            _stage.Children.Clear();
            _painted = null;
            Drift();
            return;
        }

        if (_painted == wanted) return;
        try
        {
            var layers = await LayersOf(Sky, IsDay);
            if (!IsShown || (Sky, IsDay) != wanted || _painted == wanted) return;
            _painted = wanted;
            Show(layers);
        }
        catch (Exception e)
        {
            Painted.TryRemove(wanted, out _);
            LocalLog.Error("Céu do menu Iniciar.", e); // Fica o fundo liso.
        }
    }

    private void Show(Layers layers)
    {
        var (width, height) = (ActualWidth, ActualHeight);
        _stage.Children.Clear();
        _stage.Children.Add(Picture(layers.Back, 0, 0, width, height));
        // Cada faixa vem em dobro: quando a primeira sai, a segunda está exatamente no lugar dela.
        if (layers.Clouds is { } clouds) _stage.Children.Add(Strip(_drift, Picture(clouds, 0, 0, width * 2, height), Picture(clouds, width * 2, 0, width * 2, height)));
        if (layers.Falling is { } falling) _stage.Children.Add(Strip(_fall, Picture(falling, 0, -height, width, height), Picture(falling, 0, 0, width, height)));
        (_drift.X, _fall.Y) = (0, 0);
        Drift();

        static Canvas Strip(Transform move, params Image[] images)
        {
            var strip = new Canvas { RenderTransform = move };
            foreach (var image in images) strip.Children.Add(image);
            return strip;
        }

        static Image Picture(ImageSource source, double x, double y, double width, double height)
        {
            var image = new Image { Source = source, Width = width, Height = height, Stretch = Stretch.Fill, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
            Canvas.SetLeft(image, x);
            Canvas.SetTop(image, y);
            return image;
        }
    }

    private void Drift()
    {
        var (x, y) = (_drift.X, _fall.Y);
        _drift.BeginAnimation(TranslateTransform.XProperty, null);
        _fall.BeginAnimation(TranslateTransform.YProperty, null);
        // Continua de onde parou, sem passar do fim da faixa.
        (x, y) = (ActualWidth > 0 ? x % (ActualWidth * 2) : 0, ActualHeight > 0 ? y % ActualHeight : 0);
        (_drift.X, _fall.Y) = (x, y);
        if (!IsMoving || _painted is not { } shown) return;
        if (SkyPainter.HasClouds(shown.Item1)) Loop(_drift, TranslateTransform.XProperty, x, -ActualWidth * 2, 150, 15);
        if (SkyPainter.Falls(shown.Item1)) Loop(_fall, TranslateTransform.YProperty, y, ActualHeight, shown.Item1 == WeatherSky.Snow ? 9 : 0.75, 30);

        static void Loop(TranslateTransform strip, DependencyProperty property, double from, double length, double seconds, int frames)
        {
            var move = new DoubleAnimation(0, length, TimeSpan.FromSeconds(seconds)) { RepeatBehavior = RepeatBehavior.Forever };
            Timeline.SetDesiredFrameRate(move, frames);
            var clock = move.CreateClock();
            strip.ApplyAnimationClock(property, clock);
            clock.Controller?.Seek(TimeSpan.FromSeconds(seconds * from / length), TimeSeekOrigin.BeginTime);
        }
    }
}
