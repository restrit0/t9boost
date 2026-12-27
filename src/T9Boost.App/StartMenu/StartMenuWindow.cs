using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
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
/// </summary>
internal sealed partial class StartMenuWindow : Window
{
    private const int Gap = 12, BlurAmount = 30;
    private readonly StartMenuModel _model;
    private readonly StartMenuView _view;
    private readonly WallpaperGlass _wallpaper = new();
    private readonly ScaleTransform _zoom = new(1, 1);
    private readonly bool _wantsBlur;
    private BackdropWindow? _blur;
    private ScreenArea _screen = Screens.All()[0];
    private nint _handle;
    private bool _open, _vanished;

    public StartMenuWindow(StartMenuModel model, bool hasEffects)
    {
        _model = model;
        _wantsBlur = hasEffects && StartMenuView.RadiusOf(model.Style) > 0;
        if (_wantsBlur) _blur = BackdropWindow.TryCreate();
        _view = new StartMenuView(model, _blur is not null) { LayoutTransform = _zoom };
        (Title, WindowStyle, ResizeMode, ShowInTaskbar, UseLayoutRounding) = ("Menu Iniciar do T9Boost", WindowStyle.None, ResizeMode.NoResize, false, true);
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        if (IsFull)
        {
            Background = Brushes.Black;
        }
        else
        {
            (AllowsTransparency, Background, Topmost, SizeToContent) = (true, Brushes.Transparent, true, SizeToContent.WidthAndHeight);
        }

        (Left, Top, Width, Height) = (-20000, -20000, double.NaN, double.NaN);
        Content = _view;
        SourceInitialized += OnSourceInitialized;
        SizeChanged += (_, _) => Place();
        Deactivated += (_, _) => Dismiss();
        model.Leaving += Vanish;
        model.CloseRequested += Dismiss;
        _ = new WindowInteropHelper(this).EnsureHandle();
    }

    public bool IsOpen => _open;
    internal nint Handle => _handle;
    internal StartMenuView View => _view;
    internal bool HasBlur => _blur is not null;
    private bool IsFull => _model.Style == StartStyle.FullScreen;

    /// <summary>Mostra o menu neste monitor, com o cursor na pesquisa.</summary>
    public void Open(ScreenArea screen)
    {
        if (_open) return;
        (_open, _vanished, _screen) = (true, false, screen);
        _model.Open();
        var fades = SystemParameters.ClientAreaAnimation;
        _view.BeginAnimation(OpacityProperty, null);
        _view.Opacity = fades ? 0 : 1;
        if (IsFull)
        {
            _wallpaper.Refresh();
            Background = _wallpaper.Behind(screen, Screens.BoundsOf(screen.Id));
        }

        Place(); // Primeiro no monitor certo: a escala dele define o tamanho.
        Show();
        UpdateLayout();
        Place();
        ComeForward();
        _view.Start();
        if (fades) _view.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(110)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
    }

    /// <summary>Monta os quadros antes do primeiro pedido, ainda sem aparecer.</summary>
    public void Warm()
    {
        var size = IsFull ? new Size(1440, 810) : Natural();
        _view.Measure(size);
        _view.Arrange(new Rect(size));
        _view.UpdateLayout();
    }

    public void Dismiss()
    {
        if (!_open) return;
        _open = false;
        _view.CloseMenu();
        _model.Close();
        Vanish();
        Hide();
        // Volta ao começo já escondida, para a próxima abertura não piscar com a pesquisa anterior.
        (_model.Query, _model.ShowsAll) = ("", false);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Handled || e.Key != Key.Escape) return;
        e.Handled = true;
        if (_model.IsListing) (_model.Query, _model.ShowsAll) = ("", false);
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
        _model.Leaving -= Vanish;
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

    /// <summary>Transparente na hora, ainda com o foco. Só quem está na frente pode passar a frente para o programa que vai abrir.</summary>
    private void Vanish()
    {
        _vanished = true;
        _view.BeginAnimation(OpacityProperty, null);
        _view.Opacity = 0;
        if (!IsFull) FollowBlur(hide: true);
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
        var y = area.Bottom - r.Height - (int)(Gap * area.Scale);
        SetWindowPos(_handle, 0, x, y, 0, 0, KeepSize | KeepOrder | WithoutActivating);
        FollowBlur();
    }

    private Size Natural() => _model.Style switch
    {
        StartStyle.Glass => new(660, 764), StartStyle.Columns => new(900, 712), StartStyle.Panel => new(1060, 652), _ => new(1080, 612),
    };

    private void FollowBlur(bool hide = false)
    {
        if (_blur is null || _handle == 0) return;
        try
        {
            if (hide) SetWindowPos(_blur.Handle, 0, 0, 0, 0, 0, KeepSize | KeepPosition | KeepOrder | WithoutActivating | 0x80);
            else _blur.Follow(_handle, StartMenuView.RadiusOf(_model.Style) * _zoom.ScaleX * _screen.Scale);
        }
        catch (Exception e) when (e is COMException or InvalidCastException or ArgumentException)
        {
            LocalLog.Warn($"O desfoque do menu Iniciar parou: {e.Message}");
            _blur.Dispose();
            _blur = null;
            foreach (var key in new[] { "MenuGlass", "MenuDark", "MenuPanel" }) _view.Resources[key] = _view.FindResource("MenuPlain");
        }
    }

    private nint Hook(nint window, int message, nint w, nint l, ref bool handled)
    {
        if (message == PositionChanged && _open && !_vanished && !IsFull) FollowBlur();
        if (message is DisplayChange or ScaleChange && _open) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, Place);
        return 0;
    }

    [LibraryImport("user32.dll")]
    private static partial nint GetForegroundWindow();

    [LibraryImport("user32.dll", EntryPoint = "SetPropW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SetProp(nint window, string name, nint value);
}
