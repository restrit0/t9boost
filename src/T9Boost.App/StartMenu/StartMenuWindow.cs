using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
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
/// aparece e some.
/// </summary>
internal sealed partial class StartMenuWindow : Window
{
    private const int Gap = 12, BlurAmount = 30;
    private const double OpenMs = 340, CloseMs = 190, Smallest = 0.86, SmallestFull = 0.92, Leaving = 0.95, Below = 190, BelowFull = 60;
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
    private bool _moving, _closing;
    private BackdropWindow? _blur;
    private ScreenArea _screen = Screens.All()[0];
    private nint _handle;
    private bool _open;

    public StartMenuWindow(StartMenuModel model, bool hasEffects)
    {
        _model = model;
        if (hasEffects && StartMenuView.RadiusOf(model.Style) > 0) _blur = BackdropWindow.TryCreate();
        _view = new StartMenuView(model, _blur is not null) { LayoutTransform = _zoom };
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
        SourceInitialized += OnSourceInitialized;
        SizeChanged += (_, _) => Place();
        Deactivated += (_, _) => Dismiss();
        model.Leaving += Leave;
        model.CloseRequested += Dismiss;
        _ = new WindowInteropHelper(this).EnsureHandle();
    }

    public bool IsOpen => _open;

    /// <summary>Quanto do menu já apareceu, de 0 a 1, e quanto falta subir.</summary>
    internal (double Scale, double Opacity, double Drop) Pose => (_grow.ScaleX, _stage.Opacity, _rise.Y);
    internal nint Handle => _handle;
    internal StartMenuView View => _view;
    internal bool HasBlur => _blur is not null;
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
            _stage.Background = _wallpaper.Behind(screen, Screens.BoundsOf(screen.Id));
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

        // Rápido no começo e cada vez mais devagar até parar. A imagem aparece antes de o tamanho terminar.
        var moved = opening ? 1 - Math.Pow(1 - at, 4) : at * at;
        var shown = opening ? 1 - Math.Pow(1 - Math.Min(1, at / 0.6), 2) : at;
        Draw(_from.Scale + (_to.Scale - _from.Scale) * moved, _from.Opacity + (_to.Opacity - _from.Opacity) * shown, _from.Drop + (_to.Drop - _from.Drop) * moved);
    }

    private void Settle()
    {
        Rest();
        Draw(_to.Scale, _to.Opacity, _to.Drop);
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
        _moving = false;
        CompositionTarget.Rendering -= OnFrame;
        Grower.CacheMode = null;
    }

    private void Draw(double scale, double opacity, double drop)
    {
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
        if (_blur is not null) _blur.Amount = BlurAmount;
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
        StartStyle.Glass => new(660, 764), StartStyle.Columns => new(900, 712), StartStyle.Panel => new(1080, 668), _ => new(1080, 612),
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
        if (_blur is null || _handle == 0) return;
        try
        {
            _blur.Pose(_grow.ScaleX, _grow.CenterX * _screen.Scale, _grow.CenterY * _screen.Scale, _stage.Opacity, _rise.Y * _screen.Scale);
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
        foreach (var key in new[] { "MenuGlass", "MenuDark", "MenuPanel" }) _view.Resources[key] = _view.FindResource("MenuPlain");
    }

    private nint Hook(nint window, int message, nint w, nint l, ref bool handled)
    {
        if (message == PositionChanged && _open && _to.Opacity > 0 && !IsFull) FollowBlur();
        if (message is DisplayChange or ScaleChange && _open) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, Place);
        return 0;
    }

    [LibraryImport("user32.dll")]
    private static partial nint GetForegroundWindow();

    [LibraryImport("user32.dll", EntryPoint = "SetPropW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SetProp(nint window, string name, nint value);
}
