using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using T9Boost.App.Services;
using T9Boost.Core.Performance;
using T9Boost.Core.Widgets;
using static T9Boost.App.Services.WindowInterop;

namespace T9Boost.App.Widgets;

/// <summary>
/// Um widget: janela pequena, presa ao fundo, atrás de qualquer programa. Não é filha da área de trabalho nem altera o Explorador, por
/// isso continua funcionando se ele reiniciar.
/// </summary>
internal sealed class WidgetWindow : Window
{
    private const double GlassTint = 0.45, EdgeStrength = 0.22;
    private readonly WidgetController _controller;
    private readonly WidgetActions _actions;
    private readonly ScaleTransform _zoom = new();
    private readonly Grid _root = new();
    private readonly Border _glass = new(), _pane = new(), _grip;
    private WidgetSettings _look;
    private WidgetBody _body = null!;
    private nint _handle;
    private bool _raised, _placing;
    private readonly MagneticDrag _drag;
    private (NativePoint Cursor, WidgetSettings Look, int Width)? _stretch;
    private WidgetSettings? _stretched;

    public WidgetWindow(WidgetKind kind, WidgetSettings look, WidgetController controller, WidgetActions actions)
    {
        (Kind, _look, _controller, _actions) = (kind, look, controller, actions);
        Title = "T9Boost - " + WidgetController.NameOf(kind);
        (WindowStyle, ResizeMode, AllowsTransparency, Background) = (WindowStyle.None, ResizeMode.NoResize, true, Brushes.Transparent);
        (ShowInTaskbar, ShowActivated, SizeToContent, UseLayoutRounding) = (false, false, SizeToContent.WidthAndHeight, true);
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        Left = Top = -10000; // Evita um quadro no lugar errado antes de posicionar.
        // Os widgets são sempre escuros, também com o tema claro no aplicativo: ficam sobre o papel de parede.
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Themes/Dark.xaml") });
        _grip = new Border { Width = 18, Height = 18, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Cursor = Cursors.SizeNWSE, Visibility = Visibility.Collapsed, CornerRadius = new(9, 0, 9, 0), Opacity = 0.8 };
        _grip.SetResourceReference(Border.BackgroundProperty, "Accent");
        _grip.MouseLeftButtonDown += OnStretchStart;
        _grip.MouseMove += OnStretch;
        _grip.MouseLeftButtonUp += (_, _) => _grip.ReleaseMouseCapture();
        _grip.LostMouseCapture += (_, _) => OnStretchEnd();
        _glass.Child = _pane;
        _root.Children.Add(_glass);
        _root.Children.Add(_grip);
        _root.LayoutTransform = _zoom;
        Content = _root;
        BuildBody();
        _drag = new(this, Magnet.WidgetMargin, () => controller.Placement, OnLanded, Place, () => ShowGlass(ScreenHere()));
        SourceInitialized += OnSourceInitialized;
        SizeChanged += (_, _) =>
        {
            Place();
            // O Windows pode aplicar o tamanho novo depois deste aviso; sem repetir, o widget ficaria no lugar do tamanho antigo.
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, Place);
        };
        MouseEnter += (_, _) => _grip.Visibility = _look.Locked ? Visibility.Collapsed : Visibility.Visible;
        MouseLeave += (_, _) => HideGrip();
        MouseLeftButtonDown += (_, _) =>
        {
            if (!_look.Locked) _drag.Begin();
        };
        MouseMove += (_, _) => _drag.Move();
        MouseLeftButtonUp += (_, _) => ReleaseMouseCapture();
        LostMouseCapture += (_, _) => _drag.End();
        MouseRightButtonUp += (_, _) => OpenMenu();
        Closing += (_, _) =>
        {
            _drag.Stop();
            _body.Leave();
        };
    }

    public WidgetKind Kind { get; }
    internal WidgetBody Body => _body;
    internal nint Handle => _handle;
    internal bool IsRaised => _raised;
    internal NativeRect Bounds => GetWindowRect(_handle, out var r) ? r : default;
    internal long NativeStyle => GetWindowLongPtr(_handle, ExtendedStyle);
    internal bool HasGlass => _glass.Background is not null;

    public void Apply(WidgetSettings look)
    {
        if (look == _look) return;
        // Mover ou travar não muda o desenho.
        var redraw = look with { X = _look.X, Y = _look.Y, Monitor = _look.Monitor, Locked = _look.Locked } != _look;
        _look = look;
        if (redraw) BuildBody();
        else ApplyPane();
        if (_handle == 0) return;
        UpdateLayout();
        Place();
    }

    public void Update(WidgetFeed feed) => _body.Update(feed);

    /// <summary>Com "Mostrar área de trabalho", o Windows põe a área de trabalho à frente de tudo; os widgets acompanham até outra janela voltar.</summary>
    public void Raise()
    {
        _raised = true;
        SetWindowPos(_handle, TopMost, 0, 0, 0, 0, KeepSize | KeepPosition | WithoutActivating);
        SetWindowPos(_handle, NotTopMost, 0, 0, 0, 0, KeepSize | KeepPosition | WithoutActivating);
    }

    public void Lower()
    {
        _raised = false;
        SetWindowPos(_handle, Bottom, 0, 0, 0, 0, KeepSize | KeepPosition | WithoutActivating);
    }

    /// <summary>Volta ao lugar guardado e mostra o pedaço certo do papel de parede.</summary>
    public void Place()
    {
        if (_handle == 0 || _drag.IsActive || _placing || !GetWindowRect(_handle, out var r)) return;
        if (_stretch is not null)
        {
            ShowGlass(); // Esticando, o canto oposto fica parado; o lugar novo é calculado ao soltar.
            return;
        }

        _placing = true;
        var screen = OverlayPlacement.Choose(Screens.For(_controller.Placement), _look.Monitor);
        var (x, y) = WidgetPlacement.Resolve(_look, screen, r.Width, r.Height);
        SetWindowPos(_handle, 0, x, y, 0, 0, KeepSize | KeepOrder | WithoutActivating);
        _placing = false;
        ShowGlass(screen);
    }

    private void ShowGlass(ScreenArea? screen = null)
    {
        if (!_look.Glass)
        {
            _glass.Background = null;
            return;
        }

        if (GetWindowRect(_handle, out var r)) _glass.Background = _controller.Glass.Behind(screen ?? OverlayPlacement.Choose(Screens.All(), _look.Monitor), r);
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var source = (HwndSource)PresentationSource.FromVisual(this);
        _handle = source.Handle;
        source.CompositionTarget!.RenderMode = RenderMode.SoftwareOnly; // Área pequena e quase parada: a placa de vídeo fica livre.
        source.AddHook(Hook);
        // As anotações precisam do teclado; as outras nunca tiram o foco de ninguém.
        SetWindowLongPtr(_handle, ExtendedStyle, GetWindowLongPtr(_handle, ExtendedStyle) | (nint)(ToolWindow | (Kind == WidgetKind.Notes ? 0 : NoActivate)));
        Lower();
        Dispatcher.BeginInvoke(Place);
    }

    private void BuildBody()
    {
        _body?.Leave();
        _body = WidgetBody.Create(Kind, _look, _actions, Resources.MergedDictionaries[0]);
        // Sem o fundo, uma sombra leve separa o texto de qualquer papel de parede.
        if (!_look.Glass) _body.Effect = new DropShadowEffect { BlurRadius = 7, ShadowDepth = 1, Opacity = 0.55, RenderingBias = RenderingBias.Performance };
        _pane.Child = _body;
        ApplyPane();
        _body.Update(_controller.Feed);
    }

    private void ApplyPane()
    {
        _zoom.ScaleX = _zoom.ScaleY = _look.Scale / 100.0;
        _root.Opacity = _look.Opacity / 100.0;
        _pane.Padding = _look.Glass || _look.Border > 0 ? new(18, 16, 18, 16) : new(10, 2, 10, 2);
        _glass.CornerRadius = _pane.CornerRadius = new(_look.Radius);
        _pane.BorderThickness = new(_look.Border);
        _pane.BorderBrush = Theme("Text", EdgeStrength);
        // Quase invisível, mas suficiente para o Windows entregar o clique e permitir arrastar pelo espaço entre as letras.
        _pane.Background = _look.Glass ? Theme("Bg", GlassTint) : _look.Locked ? null : Theme("Bg", 0.01);
        if (_look.Locked) HideGrip();
        ShowGlass();

        SolidColorBrush Theme(string key, double opacity)
        {
            var brush = new SolidColorBrush(((SolidColorBrush)Resources.MergedDictionaries[0][key]).Color) { Opacity = opacity };
            brush.Freeze();
            return brush;
        }
    }

    private void HideGrip()
    {
        if (_stretch is null) _grip.Visibility = Visibility.Collapsed;
    }

    private void OnLanded(int x, int y)
    {
        if (!GetWindowRect(_handle, out var r)) return;
        var dropped = WidgetPlacement.Drop(_look, Screens.For(_controller.Placement), x, y, r.Width, r.Height);
        if (dropped != _look) _controller.Save(Kind, w => w with { Monitor = dropped.Monitor, X = dropped.X, Y = dropped.Y });
    }

    /// <summary>Desliza até uma posição pronta do monitor onde está.</summary>
    internal void GoTo(ScreenCorner corner)
    {
        var (column, row) = Magnet.LinesOf(corner);
        if (column == MagnetLine.None) return;
        var spot = Magnet.At(ScreenHere(), column, row, Bounds.Width, Bounds.Height, Magnet.WidgetMargin);
        _drag.Glide(spot.X, spot.Y);
    }

    /// <summary>A posição pronta em que o widget está, com folga de um pixel de arredondamento.</summary>
    internal ScreenCorner Corner
    {
        get
        {
            var r = Bounds;
            if (r.Width <= 0) return ScreenCorner.Free;
            var spot = Magnet.Land(ScreenHere(), r.Left, r.Top, r.Width, r.Height, Magnet.WidgetMargin);
            return Math.Abs(spot.X - r.Left) <= 1 && Math.Abs(spot.Y - r.Top) <= 1 ? spot.Corner : ScreenCorner.Free;
        }
    }

    internal MagneticDrag Drag => _drag;

    private ScreenArea ScreenHere() => Magnet.ScreenOf(Screens.For(_controller.Placement), Bounds.Left, Bounds.Top, Bounds.Width, Bounds.Height);

    private void OnStretchStart(object sender, MouseButtonEventArgs e)
    {
        if (!GetCursorPos(out var cursor)) return;
        e.Handled = true;
        _stretch = (cursor, _look, Bounds.Width);
        _grip.CaptureMouse();
    }

    private void OnStretch(object sender, MouseEventArgs e)
    {
        if (_stretch is not var (start, look, width) || !GetCursorPos(out var cursor)) return;
        e.Handled = true;
        var dpi = VisualTreeHelper.GetDpi(this).DpiScaleX * look.Scale / 100;
        var next = (Kind == WidgetKind.Notes ? look with { Width = look.Width + (int)((cursor.X - start.X) / dpi), Height = look.Height + (int)((cursor.Y - start.Y) / dpi) }
            : look with { Scale = (int)Math.Round(look.Scale * Math.Max(0.1, (width + cursor.X - start.X) / (double)Math.Max(1, width))) }).Normalize();
        _stretched = next;
        if (Kind == WidgetKind.Notes && _pane.Child is NotesBody { Content: FrameworkElement area }) (area.Width, area.Height) = (next.Width, next.Height);
        else _zoom.ScaleX = _zoom.ScaleY = next.Scale / 100.0;
    }

    /// <summary>O canto superior esquerdo fica onde estava; só o tamanho muda.</summary>
    private void OnStretchEnd()
    {
        if (_stretch is null) return;
        _stretch = null;
        HideGrip();
        if (_stretched is not { } next) return;
        _stretched = null;
        UpdateLayout();
        var r = Bounds;
        var placed = WidgetPlacement.Drop(next, Screens.For(_controller.Placement), r.Left, r.Top, r.Width, r.Height);
        _controller.Save(Kind, w => w with { Scale = next.Scale, Width = next.Width, Height = next.Height, Monitor = placed.Monitor, X = placed.X, Y = placed.Y });
    }

    private void OpenMenu()
    {
        // Sem ser a janela ativa, o menu não fecharia ao clicar em outro lugar.
        SetForegroundWindow(_handle);
        var menu = new ContextMenu { PlacementTarget = this };
        Add("Personalizar", () => _controller.OpenSettings(Kind));
        Add(_look.Locked ? "Desbloquear posição" : "Bloquear posição", () => _controller.Save(Kind, w => w with { Locked = !w.Locked }));
        Add("Ocultar este widget", () => _controller.Save(Kind, w => w with { Enabled = false }));
        menu.Items.Add(new Separator());
        Add("Desligar todos os widgets", () => _controller.SetEnabled(false));
        menu.IsOpen = true;

        void Add(string header, Action action)
        {
            var item = new MenuItem { Header = header };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
    }

    private unsafe nint Hook(nint window, int message, nint w, nint l, ref bool handled)
    {
        switch (message)
        {
            case MouseActivate when Kind != WidgetKind.Notes:
                handled = true;
                return NoActivateOnClick;
            case PositionChanging when !_raised:
                var position = (WindowPosition*)l;
                if ((position->Flags & KeepOrder) == 0) position->After = Bottom; // Nenhum clique ou programa traz o widget para a frente.
                break;
            case SettingChange when w == WorkArea: // Uma barra passou a ocupar, ou devolveu, parte da tela.
            case DisplayChange or ScaleChange:
                _controller.OnDisplayChanged();
                break;
        }

        return 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPosition
    {
        public nint Window, After;
        public int X, Y, Width, Height;
        public uint Flags;
    }
}
