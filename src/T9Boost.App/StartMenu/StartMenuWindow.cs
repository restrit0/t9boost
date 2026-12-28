using System.Buffers;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using T9Boost.App.Services;
using T9Boost.App.Widgets;
using T9Boost.Core.Common;
using T9Boost.Core.Performance;
using T9Boost.Core.StartMenu;
using T9Boost.Windows.Glass;
using T9Boost.Windows.StartMenu;
using static T9Boost.App.Services.WindowInterop;

namespace T9Boost.App.StartMenu;

/// <summary>
/// Janela do menu. Fica pronta e escondida entre uma abertura e outra, para aparecer na hora, sem ler nada enquanto está escondida.
/// Abre subindo de trás da barra, a partir do botão Iniciar, e fecha descendo de volta, junto com o desfoque; sem as animações do Windows, só
/// aparece e some. O movimento é do compositor do Windows, na taxa do monitor: ele recebe uma imagem do menu pronto e a move junto com o
/// desfoque, sem redesenhar a janela a cada quadro. Onde isso não existe, a própria janela se move.
/// </summary>
internal sealed partial class StartMenuWindow : Window
{
    private const int Gap = 12, BlurAmount = 30;
    private const double OpenMs = 340, CloseMs = 190, Smallest = 0.86, SmallestFull = 0.92, Leaving = 0.95, Below = 190, BelowFull = 60, Appearing = 0.6;
    private static readonly string[] Glasses = ["MenuGlass", "MenuDark", "MenuPanel"];
    private static readonly Curve Even = new(0, 0, 1, 1);

    /// <summary>Não se vê, mas ainda recebe o clique: o Windows deixa passar o que cai em um ponto sem nada pintado.</summary>
    private static readonly Brush Catcher = Frozen(Color.FromArgb(1, 0, 0, 0));

    private readonly StartMenuModel _model;
    private readonly StartMenuView _view;
    private readonly WallpaperGlass _wallpaper = new();
    private readonly ScaleTransform _zoom = new(1, 1);
    private readonly Grid _stage = new() { Opacity = 0 };
    private readonly ScaleTransform _grow = new(1, 1);
    private readonly TranslateTransform _rise = new();
    private readonly Stopwatch _clock = new();
    private (double Scale, double Opacity, double Drop) _from, _to;
    private double _origin = double.NaN;
    private (double Scale, double Opacity, double Drop) _at = (1, 0, 0);
    private bool _moving, _closing, _filming, _hasFilm = true, _hasBlur;
    private readonly DispatcherTimer _end = new(DispatcherPriority.Send);
    private Brush? _behind, _groundOf;
    private (int Width, int Height, double Radius) _groundSize;
    private Light[] _lights = [];
    private BackdropWindow? _blur;
    private ScreenArea _screen = Screens.All()[0];
    private nint _handle;
    private bool _open;

    public StartMenuWindow(StartMenuModel model, bool hasEffects)
    {
        _model = model;
        _blur = BackdropWindow.TryCreate();
        _hasBlur = _blur is not null && hasEffects && StartMenuView.RadiusOf(model.Style) > 0;
        _view = new StartMenuView(model, _hasBlur) { LayoutTransform = _zoom };
        (Title, WindowStyle, ResizeMode, ShowInTaskbar, UseLayoutRounding) = ("Menu Iniciar do T9Boost", WindowStyle.None, ResizeMode.NoResize, false, true);
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        (AllowsTransparency, Background) = (true, Brushes.Transparent);
        if (!IsFull) (Topmost, SizeToContent) = (true, SizeToContent.WidthAndHeight);
        (Left, Top, Width, Height) = (-20000, -20000, double.NaN, double.NaN);
        _stage.Children.Add(_view);
        Grower.RenderTransform = new TransformGroup { Children = { _grow, _rise } };
        // A janela vai até a barra, com um vão transparente: descendo, o menu some atrás dela, e não no ar.
        if (!IsFull) _stage.Margin = new(0, 0, 0, Gap);
        Content = _stage;
        _end.Tick += (_, _) => Settle();
        SourceInitialized += OnSourceInitialized;
        SizeChanged += (_, _) => Place();
        if (_hasBlur && model.Style == StartStyle.Panel) _view.LayoutUpdated += (_, _) => Relight();
        Deactivated += (_, _) => Dismiss();
        model.Leaving += Leave;
        model.CloseRequested += Dismiss;
        _ = new WindowInteropHelper(this).EnsureHandle();
    }

    public bool IsOpen => _open;

    /// <summary>Quanto do menu já apareceu, de 0 a 1, e quanto falta subir.</summary>
    internal (double Scale, double Opacity, double Drop) Pose => _filming ? Along() : _at;
    internal nint Handle => _handle;
    internal StartMenuView View => _view;
    internal bool HasBlur => _hasBlur;

    /// <summary>O movimento é do compositor do Windows.</summary>
    internal bool HasFilm => _hasFilm && _blur is not null;

    /// <summary>Quanto demorou para entregar a imagem do menu à placa de vídeo, na última vez.</summary>
    internal TimeSpan LastFilm { get; private set; }

    /// <summary>Quantos jogos têm a luz desenhada no fundo do menu.</summary>
    internal int LitGames => _blur is { HasGround: true } ? _lights.Length : 0;

    private double Lowest => IsFull ? BelowFull : Below;
    private bool IsFull => _model.Style == StartStyle.FullScreen;

    /// <summary>Em tela cheia só o conteúdo cresce: o papel de parede fica parado e apenas aparece.</summary>
    private FrameworkElement Grower => IsFull ? _view : _stage;

    /// <summary>Mostra o menu neste monitor, com o cursor na pesquisa.</summary>
    /// <param name="button">Meio do botão Iniciar, em pixels da tela. Sem ele, o menu sai do meio da barra.</param>
    public void Open(ScreenArea screen, int? button = null)
    {
        if (_open) return;
        var again = _closing; // Pedido de novo no meio do fechamento: volta de onde está.
        (_open, _closing, _screen, _origin) = (true, false, screen, button ?? double.NaN);
        (_stage.IsHitTestVisible, _view.IsCalm) = (true, false);
        if (!again) Draw(IsFull ? SmallestFull : Smallest, 0, Lowest);
        _model.Open();
        if (IsFull)
        {
            _wallpaper.Refresh();
            _behind = _wallpaper.Behind(screen, Screens.BoundsOf(screen.Id));
            if (!_filming) _stage.Background = _behind;
        }

        Place(); // Primeiro no monitor certo: a escala dele define o tamanho.
        Show();
        UpdateLayout();
        Place();
        ComeForward();
        _view.Start();
        Move(1, 1, 0);
    }

    /// <summary>Monta os quadros antes do primeiro pedido, ainda sem aparecer.</summary>
    public void Warm()
    {
        var size = IsFull ? new Size(1440, 810) : Natural();
        _view.Measure(size);
        _view.Arrange(new Rect(size));
        _view.UpdateLayout();
        _model.Warm();
        if (!HasFilm || !_blur!.PrepareFilm()) _hasFilm = false;
    }

    public void Dismiss()
    {
        if (!_open) return;
        _open = false;
        _closing = true;
        _view.CloseMenu();
        _model.Close();
        Leave();
    }

    /// <summary>
    /// Some aos poucos, ainda com o foco: só quem está na frente pode passar a frente para o programa que vai abrir. A janela só é escondida
    /// depois do pedido para fechar.
    /// </summary>
    private void Leave()
    {
        (_stage.IsHitTestVisible, _view.IsCalm, _model.IsLive) = (false, false, false);
        Move(Leaving, 0, Lowest * 0.6);
    }

    /// <summary>Leva o menu do jeito em que está ao pedido.</summary>
    private void Move(double scale, double opacity, double drop)
    {
        if (_moving && _to == (scale, opacity, drop)) return;
        (_from, _to) = (Pose, (scale, opacity, drop));
        if (_model.IsAnimated && _from != _to && StartFilm()) return;
        _clock.Reset(); // Só começa a contar no primeiro quadro: uma abertura demorada não corta o começo do movimento.
        if (_moving) return;
        if (!_model.IsAnimated || _from == _to)
        {
            Settle();
            return;
        }

        // Guardado como imagem na placa de vídeo durante o movimento: os textos não são desenhados de novo a cada quadro.
        Grower.CacheMode = new BitmapCache(_screen.Scale);
        _moving = true;
        CompositionTarget.Rendering += OnFrame;
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        var opening = _to.Opacity > 0;
        var at = Math.Min(1, _clock.Elapsed.TotalMilliseconds / (opening ? OpenMs : CloseMs));
        _clock.Start();
        if (at >= 1)
        {
            Settle();
            return;
        }

        var (scale, opacity, drop) = Between(at);
        Draw(scale, opacity, drop);
    }

    /// <summary>Rápido no começo e cada vez mais devagar até parar. A imagem aparece antes de o tamanho terminar.</summary>
    private (double Scale, double Opacity, double Drop) Between(double at)
    {
        var opening = _to.Opacity > 0;
        var moved = (opening ? Curve.Arrive : Curve.Depart).At(at);
        var shown = opening ? Curve.Appear.At(at / Appearing) : at;
        return (_from.Scale + (_to.Scale - _from.Scale) * moved, _from.Opacity + (_to.Opacity - _from.Opacity) * shown, _from.Drop + (_to.Drop - _from.Drop) * moved);
    }

    private (double Scale, double Opacity, double Drop) Along() => Between(Math.Min(1, _clock.Elapsed.TotalMilliseconds / (_to.Opacity > 0 ? OpenMs : CloseMs)));

    /// <summary>Entrega o movimento ao compositor. Falso quando ele não está disponível: a própria janela se move.</summary>
    private bool StartFilm()
    {
        if (!HasFilm || _blur is null || (_moving && !_filming)) return false;
        var started = Stopwatch.GetTimestamp();
        try
        {
            if (!_filming)
            {
                if (!_blur.PrepareFilm()) throw new InvalidOperationException("sem placa de vídeo");
                Expose();
                Shoot();
                PoseBlur();
            }

            var opening = _to.Opacity > 0;
            var length = opening ? OpenMs : CloseMs;
            _blur.Play(_to.Scale, _grow.CenterX * _screen.Scale, _grow.CenterY * _screen.Scale, _to.Opacity, _to.Drop * _screen.Scale, length, opening ? Curve.Arrive : Curve.Depart, opening ? Curve.Appear : Even, opening ? Appearing : 1);
            (_filming, _moving) = (true, true);
            _view.Opacity = 0;
            _stage.Background = Catcher;
            _clock.Restart();
            _end.Interval = TimeSpan.FromMilliseconds(length + 20);
            _end.Stop();
            _end.Start();
            LastFilm = Stopwatch.GetElapsedTime(started);
            return true;
        }
        catch (Exception e) when (e is COMException or InvalidCastException or ArgumentException or InvalidOperationException or OutOfMemoryException)
        {
            LocalLog.Warn($"O movimento do menu voltou para a própria janela: {e.Message}");
            (_hasFilm, _filming, _moving) = (false, false, false);
            _end.Stop();
            Expose();
            if (_hasBlur) KeepGround();
            try
            {
                _blur.DropFilm();
            }
            catch (COMException failed)
            {
                DropBlur(failed);
            }

            Draw(_from.Scale, _from.Opacity, _from.Drop);
            return false;
        }
    }

    /// <summary>A janela inteira, no lugar e no tamanho finais.</summary>
    private void Expose()
    {
        (_grow.ScaleX, _grow.ScaleY, _rise.Y) = (1, 1, 0);
        (_stage.Opacity, _view.Opacity, _stage.Background) = (1, 1, _behind);
    }

    /// <summary>Uma imagem do menu como ele está agora, desenhada uma vez para o movimento inteiro.</summary>
    private void Shoot()
    {
        _view.UpdateLayout();
        var scale = _screen.Scale;
        int width = Math.Max(1, (int)Math.Round(_view.ActualWidth * _zoom.ScaleX * scale)), height = Math.Max(1, (int)Math.Round(_view.ActualHeight * _zoom.ScaleY * scale));
        var radius = StartMenuView.RadiusOf(_model.Style) * _zoom.ScaleX * scale;
        // O fundo fica com o compositor também depois do movimento: a troca pela janela de verdade não escurece nada.
        if (_hasBlur && !_blur!.HasGround) KeepGround();
        var ground = IsFull ? _behind : _hasBlur && !_blur!.HasGround ? (Brush)_view.FindResource(StartMenuView.GlassOf(_model.Style)) : _groundOf;
        var lights = _hasBlur ? Lights() : [];
        if (ground is not null && (!_blur!.HasGround || ground != _groundOf || _groundSize != (width, height, radius) || !lights.SequenceEqual(_lights)))
        {
            var grow = IsFull ? 4 : 1; // O papel de parede já vem desfocado e reduzido.
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen()) dc.DrawRoundedRectangle(ground, null, new Rect(0, 0, (width + grow - 1) / grow, (height + grow - 1) / grow), radius, radius);
            Render(visual, (width + grow - 1) / grow, (height + grow - 1) / grow, 96, (pixels, w, h) =>
            {
                Shine(pixels, w, h, lights);
                _blur!.LoadGround(pixels, w, h, grow, still: IsFull);
            });
            (_groundOf, _groundSize, _lights) = (ground, (width, height, radius), lights);
            if (_hasBlur) LendGround();
            _view.UpdateLayout();
        }

        Render(_view, width, height, 96 * scale, _blur!.Load);
    }

    /// <summary>O fundo e a luz dos jogos ficam com a própria janela.</summary>
    private void KeepGround()
    {
        foreach (var key in Glasses) _view.Resources.Remove(key);
        _view.Resources.Remove("MenuLight");
        _lights = [];
    }

    /// <summary>O fundo e a luz dos jogos ficam com o compositor: a janela não os desenha.</summary>
    private void LendGround()
    {
        foreach (var key in Glasses) _view.Resources[key] = Catcher;
        _view.Resources["MenuLight"] = 0.0;
    }

    /// <summary>A luz de cada jogo à vista e o meio do ícone dele, em unidades do menu. O lugar é o final, sem os movimentos em andamento.</summary>
    private Light[] Lights()
    {
        if (_model.Style != StartStyle.Panel || StartMenuView.All<ScrollViewer>(_view).FirstOrDefault(s => s.Name == "PlayedRow") is not { IsVisible: true } row) return [];
        var start = PlaceOf(row);
        var inside = new Rect(start.X, start.Y, row.ActualWidth, row.ActualHeight);
        return [.. StartMenuView.All<Image>(row).Where(i => i is { Name: "Light", IsVisible: true, Source: BitmapSource, Parent: FrameworkElement }).Select(i =>
        {
            var icon = (FrameworkElement)i.Parent;
            var at = PlaceOf(icon);
            return new Light((BitmapSource)i.Source, at.X + (icon.ActualWidth / 2), at.Y + (icon.ActualHeight / 2), inside);
        })];
    }

    private Point PlaceOf(Visual element)
    {
        var place = new Point();
        for (DependencyObject? at = element; at is Visual visual && at != _view; at = VisualTreeHelper.GetParent(at)) place += VisualTreeHelper.GetOffset(visual);
        return place;
    }

    private void Shine(byte[] pixels, int width, int height, Light[] lights)
    {
        var scale = _zoom.ScaleX * _screen.Scale;
        var glow = new byte[IconPixels.GlowSize * IconPixels.GlowSize * 4];
        foreach (var light in lights)
        {
            light.Source.CopyPixels(glow, IconPixels.GlowSize * 4, 0);
            IconPixels.Shine(pixels, width, height, glow, (light.X * scale, light.Y * scale), IconPixels.GlowSize * scale, (light.Inside.Left * scale, light.Inside.Top * scale, light.Inside.Right * scale, light.Inside.Bottom * scale));
        }
    }

    /// <summary>Um jogo novo, um ícone trocado, a linha rolada ou outra página: a luz acompanha na hora. Sem mudança, nada é desenhado.</summary>
    private void Relight()
    {
        if (!_open || _filming || !_hasBlur || _blur is not { HasGround: true } || _groundOf is null) return;
        var lights = Lights();
        if (lights.SequenceEqual(_lights)) return;
        try
        {
            var (width, height, radius) = _groundSize;
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen()) dc.DrawRoundedRectangle(_groundOf, null, new Rect(0, 0, width, height), radius, radius);
            Render(visual, width, height, 96, (pixels, w, h) =>
            {
                Shine(pixels, w, h, lights);
                _blur.LoadGround(pixels, w, h, 1, still: false);
            });
            _lights = lights;
        }
        catch (Exception e) when (e is COMException or InvalidCastException or ArgumentException or InvalidOperationException or OutOfMemoryException)
        {
            _lights = lights; // O fundo de antes continua; a próxima abertura desenha de novo.
            LocalLog.Warn($"A luz dos jogos no menu não foi atualizada: {e.Message}");
        }
    }

    private readonly record struct Light(BitmapSource Source, double X, double Y, Rect Inside);

    private static void Render(Visual visual, int width, int height, double dpi, Action<byte[], int, int> use)
    {
        var picture = new RenderTargetBitmap(width, height, dpi, dpi, PixelFormats.Pbgra32);
        picture.Render(visual);
        var pixels = ArrayPool<byte>.Shared.Rent(width * height * 4);
        try
        {
            picture.CopyPixels(pixels, width * 4, 0);
            use(pixels, width, height);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(pixels);
        }
    }

    /// <summary>
    /// A janela de verdade, já com o conteúdo de volta, toma o lugar da imagem. O Windows não avisa quando uma janela transparente foi
    /// desenhada, mas o WPF, ao receber o tamanho dela, desenha na hora e só volta depois de entregar a imagem. Contar quadros ou esperar um tempo
    /// deixava o papel de parede sozinho por um instante ou o menu desenhado duas vezes, mais claro.
    /// </summary>
    private void Swap()
    {
        UpdateLayout();
        if (GetWindowRect(_handle, out var r)) SendMessage(_handle, SizeMessage, 0, (r.Height << 16) | (r.Width & 0xFFFF)); // Sem bordas, a janela e o conteúdo têm o mesmo tamanho.
        try
        {
            _blur?.Unload();
        }
        catch (COMException failed)
        {
            DropBlur(failed);
        }
    }

    private void Settle()
    {
        var filmed = _filming;
        Rest();
        // Fechando, a janela de verdade continua invisível: ela só volta a aparecer na próxima abertura.
        if (_to.Opacity > 0) Expose();
        Draw(_to.Scale, _to.Opacity, _to.Drop);
        if (filmed && _to.Opacity > 0)
        {
            Swap();
            Relight();
        }

        if (_to.Opacity > 0)
        {
            _view.IsCalm = true;
            _model.IsLive = _model.IsAnimated;
            return;
        }

        FollowBlur(hide: true);
        if (!_closing) return; // O programa pedido ainda está abrindo: a janela continua na frente, invisível.
        _closing = false;
        Hide();
        // Volta ao começo já escondida, para a próxima abertura não piscar com a pesquisa anterior.
        _model.GoHome();
    }

    private void Rest()
    {
        if (!_moving) return;
        _moving = _filming = false;
        _end.Stop();
        CompositionTarget.Rendering -= OnFrame;
        Grower.CacheMode = null;
    }

    private void Draw(double scale, double opacity, double drop)
    {
        _at = (scale, opacity, drop);
        _grow.ScaleX = _grow.ScaleY = scale;
        _rise.Y = drop;
        _stage.Opacity = opacity;
        PoseBlur();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (!_open) e.Handled = true; // Já está fechando.
        if (e.Handled || e.Key != Key.Escape) return;
        e.Handled = true;
        if (_view.CancelDrag()) return;
        if (_model.IsListing) _model.GoHome();
        else Dismiss();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_open) // Alt+F4: a janela só é descartada ao trocar de menu.
        {
            e.Cancel = true;
            Dispatcher.BeginInvoke(Dismiss);
        }

        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        Rest();
        _model.Leaving -= Leave;
        _model.CloseRequested -= Dismiss;
        _view.Release();
        _blur?.Dispose();
        _blur = null;
        _wallpaper.Clear();
        _model.Dispose();
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _handle = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(_handle)!.AddHook(Hook); // Escondida, a janela ainda não tem o conteúdo ligado a ela.
        SetWindowLongPtr(_handle, ExtendedStyle, GetWindowLongPtr(_handle, ExtendedStyle) | (nint)ToolWindow);
        if (IsFull) _ = SetProp(_handle, "NonRudeHWND", 1); // Documentado: cobre o monitor sem esconder a barra de tarefas.
        if (_blur is null) return;
        if (_hasBlur) _blur.Amount = BlurAmount;
        if (IsFull) _ = SetProp(_blur.Handle, "NonRudeHWND", 1);
    }

    private void ComeForward()
    {
        for (var i = 0; i < 4 && GetForegroundWindow() != _handle; i++)
        {
            StartTrigger.AllowForeground();
            SetForegroundWindow(_handle);
            Activate();
        }

        if (GetForegroundWindow() != _handle) LocalLog.Info("Menu Iniciar aberto sem o foco do teclado.");
    }

    private void Place()
    {
        if (_handle == 0) return;
        var area = _screen;
        if (IsFull)
        {
            var all = Screens.BoundsOf(area.Id);
            if (all.Width <= 0) all = new() { Left = area.Left, Top = area.Top, Right = area.Right, Bottom = area.Bottom };
            SetWindowPos(_handle, 0, all.Left, all.Top, all.Width, all.Height, KeepOrder | WithoutActivating);
            Aim(all.Left, all.Width, all.Height, _screen.Bottom - all.Top);
            FollowBlur();
            return;
        }

        // Em telas baixas ou com muita escala, o menu inteiro diminui em vez de sair da área visível.
        var natural = Natural();
        var fit = Math.Min(1, Math.Min((area.Right - area.Left - 2 * Gap * area.Scale) / (natural.Width * area.Scale), (area.Bottom - area.Top - 2 * Gap * area.Scale) / (natural.Height * area.Scale)));
        if (Math.Abs(_zoom.ScaleX - fit) > 0.002)
        {
            _zoom.ScaleX = _zoom.ScaleY = fit;
            UpdateLayout();
        }

        if (!GetWindowRect(_handle, out var r)) return;
        var x = area.Left + (area.Right - area.Left - r.Width) / 2;
        var y = area.Bottom - r.Height;
        SetWindowPos(_handle, 0, x, y, 0, 0, KeepSize | KeepOrder | WithoutActivating);
        Aim(x, r.Width, r.Height, area.Bottom - y);
        FollowBlur();
    }

    /// <summary>O ponto parado do movimento é o alto da barra, bem em cima do botão Iniciar: é dele que o menu sai.</summary>
    private void Aim(int left, int width, int height, int bar)
    {
        var x = double.IsNaN(_origin) ? width / 2.0 : Math.Clamp(_origin - left, 0, width);
        (_grow.CenterX, _grow.CenterY) = (x / _screen.Scale, Math.Clamp(bar, 0, height + 2 * Gap * _screen.Scale) / _screen.Scale);
    }

    private Size Natural() => _model.Style switch
    {
        StartStyle.Glass => new(660, 764), StartStyle.Columns => new(900, 712), StartStyle.Panel => new(1080, 580), _ => new(1080, 612),
    };

    private void FollowBlur(bool hide = false)
    {
        if (_blur is null || _handle == 0) return;
        try
        {
            if (hide) SetWindowPos(_blur.Handle, 0, 0, 0, 0, 0, KeepSize | KeepPosition | KeepOrder | WithoutActivating | 0x80);
            else
            {
                _blur.Follow(_handle, StartMenuView.RadiusOf(_model.Style) * _zoom.ScaleX * _screen.Scale, IsFull ? 0 : (int)Math.Round(Gap * _screen.Scale));
                PoseBlur();
            }
        }
        catch (Exception e) when (e is COMException or InvalidCastException or ArgumentException)
        {
            DropBlur(e);
        }
    }

    private void PoseBlur()
    {
        if (_blur is null || _handle == 0 || _filming) return;
        try
        {
            _blur.Pose(_at.Scale, _grow.CenterX * _screen.Scale, _grow.CenterY * _screen.Scale, _at.Opacity, _at.Drop * _screen.Scale);
        }
        catch (Exception e) when (e is COMException or InvalidCastException or ArgumentException)
        {
            DropBlur(e);
        }
    }

    private void DropBlur(Exception e)
    {
        LocalLog.Warn($"O desfoque do menu Iniciar parou: {e.Message}");
        _blur?.Dispose();
        _blur = null;
        if (_filming) // Sem a imagem, o menu aparece direto no lugar.
        {
            Rest();
            Expose();
            Draw(_to.Scale, _to.Opacity, _to.Drop);
        }

        if (!_hasBlur) return;
        _hasBlur = false;
        KeepGround();
        foreach (var key in Glasses) _view.Resources[key] = _view.FindResource("MenuPlain");
    }

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private nint Hook(nint window, int message, nint w, nint l, ref bool handled)
    {
        if (message == PositionChanged && _open && _to.Opacity > 0 && !IsFull) FollowBlur();
        if (message is DisplayChange or ScaleChange && _open) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, Place);
        return 0;
    }

    [LibraryImport("user32.dll")]
    private static partial nint GetForegroundWindow();

    [LibraryImport("user32.dll", EntryPoint = "SendMessageW")]
    private static partial nint SendMessage(nint window, int message, nint w, nint l);

    [LibraryImport("user32.dll", EntryPoint = "SetPropW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SetProp(nint window, string name, nint value);
}
