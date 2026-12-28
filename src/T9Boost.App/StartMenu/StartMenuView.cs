using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using T9Boost.App.Controls;
using T9Boost.App.Services;
using T9Boost.Core.StartMenu;
using T9Boost.Windows;
using T9Boost.Windows.StartMenu;

namespace T9Boost.App.StartMenu;

/// <summary>O desenho de um dos menus. Digitar sempre pesquisa, as setas andam, Enter abre e o botão direito fixa, desafixa e reordena.</summary>
public sealed partial class StartMenuView : ContentControl
{
    private const int GridColumns = 7;
    private readonly StartMenuModel _model;
    private StartEntry? _pressed;
    private ContextMenu? _menu;
    private ToolTip? _tip;
    private (int X, int Y) _still;

    /// <summary>O menu já terminou de abrir: daqui em diante, o que troca dentro dele também aparece aos poucos.</summary>
    internal bool IsCalm { get; set; }

    /// <summary>O aviso de que um nome vai aparecer não sobe até o menu: ele é recebido no próprio quadro.</summary>
    static StartMenuView() => EventManager.RegisterClassHandler(typeof(Button), ToolTipService.ToolTipOpeningEvent, new ToolTipEventHandler((sender, e) =>
    {
        if (sender is Button { ToolTip: ToolTip tip, DataContext: StartEntry or StartGameCard } tile && Above<StartMenuView>(tile) is { } view) view.OnTip(tile, tip, e);
    }));

    /// <param name="hasBlur">Sem o desfoque do Windows, o fundo fica quase opaco para o texto continuar legível.</param>
    public StartMenuView(StartMenuModel model, bool hasBlur)
    {
        _model = model;
        var moves = model.IsAnimated; // Lido pelos quadros ao serem montados.
        Application.Current.Resources["MenuIn"] = new Duration(TimeSpan.FromMilliseconds(moves ? 110 : 0));
        Application.Current.Resources["MenuOut"] = new Duration(TimeSpan.FromMilliseconds(moves ? 220 : 0));
        Resources.MergedDictionaries.Add(Load("Themes/Dark"));
        Resources.MergedDictionaries.Add(Load("StartMenu/Looks"));
        Neutral(Resources);
        if (!hasBlur) foreach (var key in new[] { "MenuGlass", "MenuDark", "MenuPanel" }) Resources[key] = Resources["MenuPlain"];
        (DataContext, Content, Focusable) = (model, model, false);
        (HorizontalContentAlignment, VerticalContentAlignment) = (HorizontalAlignment.Stretch, VerticalAlignment.Stretch);
        ContentTemplate = (DataTemplate)Resources[$"Style{model.Style}"];
        FontFamily = (FontFamily)Application.Current.Resources["UiFont"];
        AddHandler(Button.ClickEvent, new RoutedEventHandler(OnClick));
        model.PropertyChanged += OnModel;
    }

    /// <summary>Raio dos cantos do vidro. Zero nos estilos sem desfoque.</summary>
    public static double RadiusOf(StartStyle style) => style switch { StartStyle.Glass => 26, StartStyle.Columns => 20, StartStyle.Panel => 28, _ => 0 };

    /// <summary>A tinta do fundo de cada estilo, por cima do desfoque.</summary>
    public static string GlassOf(StartStyle style) => style switch { StartStyle.Glass => "MenuGlass", StartStyle.Panel => "MenuPanel", _ => "MenuDark" };

    internal TextBox? Search => Find<TextBox>(this, "Search");

    /// <summary>Volta ao começo de cada lista e deixa o cursor na pesquisa.</summary>
    public void Start()
    {
        foreach (var area in All<ScrollViewer>(this)) area.ScrollToHome();
        Find<ScrollViewer>(this, "Cards")?.ScrollToLeftEnd();
        Find<ScrollViewer>(this, "PlayedRow")?.ScrollToLeftEnd();
        HideTip();
        FocusSearch();
    }

    public void FocusSearch()
    {
        if (Search is not { } search) return;
        search.Focus();
        Keyboard.Focus(search);
        search.CaretIndex = search.Text.Length;
    }

    internal ContextMenu? OpenedMenu => _menu is { IsOpen: true } menu ? menu : null;

    public void CloseMenu()
    {
        if (_menu is { } menu) menu.IsOpen = false;
        _menu = null;
        CancelDrag();
    }

    public void Release() => _model.PropertyChanged -= OnModel;

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        var typing = Keyboard.FocusedElement is TextBox;
        var step = e.Key switch
        {
            Key.Down => _model.Style == StartStyle.FullScreen ? GridColumns : 1, Key.Up => _model.Style == StartStyle.FullScreen ? -GridColumns : -1,
            Key.Right when _model.Style == StartStyle.FullScreen && AtEnd() => 1, Key.Left when _model.Style == StartStyle.FullScreen && AtEnd() => -1, _ => 0,
        };
        if (step != 0 && typing)
        {
            if (_model.IsListing) _model.Move(step);
            else if (e.Key == Key.Down) FirstTile()?.Focus();
            else return;
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && typing && _model.Selected is { } selected)
        {
            e.Handled = true;
            _model.LaunchCommand.Execute(selected);
        }

        base.OnPreviewKeyDown(e);

        bool AtEnd() => Keyboard.FocusedElement is TextBox box && box.CaretIndex == box.Text.Length;
    }

    /// <summary>Digitar com o foco em um quadro continua na pesquisa.</summary>
    protected override void OnPreviewTextInput(TextCompositionEventArgs e)
    {
        base.OnPreviewTextInput(e);
        if (Keyboard.FocusedElement is TextBox || e.Text.Length == 0 || char.IsControl(e.Text[0]) || e.Text == " ") return;
        e.Handled = true;
        _model.Query += e.Text;
        FocusSearch();
    }

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonDown(e);
        _pressed = RowAt(e.OriginalSource);
        Grab(e);
    }

    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonUp(e);
        if (EndDrag(e))
        {
            e.Handled = true;
            return;
        }

        _grabbed = null;
        if (_pressed is not { } pressed || RowAt(e.OriginalSource) != pressed) return;
        _pressed = null;
        e.Handled = true;
        Mouse.Capture(null);
        _model.LaunchCommand.Execute(pressed);
    }

    /// <summary>Os cartões de jogos ficam lado a lado: a roda do mouse anda na horizontal.</summary>
    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
    {
        base.OnPreviewMouseWheel(e);
        if (new[] { "Cards", "PlayedRow" }.Select(n => Find<ScrollViewer>(this, n)).FirstOrDefault(s => s is { IsMouseOver: true, ScrollableWidth: > 0 }) is not { } cards) return;
        cards.ScrollToHorizontalOffset(cards.HorizontalOffset - e.Delta);
        e.Handled = true;
    }

    protected override void OnPreviewMouseRightButtonUp(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseRightButtonUp(e);
        if (_model.IsPicking || e.OriginalSource is not DependencyObject source) return;
        var menu = ThingAt(source) switch
        {
            StartItem item => MenuOf(item), StartGameCard card => MenuOf(card), _ when Within(source, "PlayedArea") => MenuOfGames(), _ when Within(source, "Forecast") => MenuOfForecast(), _ => null,
        };
        if (menu is null) return;
        e.Handled = true;
        menu.IsOpen = true;

        static bool Within(DependencyObject? at, string name)
        {
            for (; at is not null; at = at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at)) if (at is FrameworkElement e && e.Name == name) return true;
            return false;
        }
    }

    private ContextMenu MenuOf(StartItem item)
    {
        var menu = NewMenu();
        if (_model.IsPinned(item))
        {
            Add(menu, "Mover para o início", () => _model.PinFirst(item));
            Add(menu, "Desafixar", () => _model.Unpin(item));
        }
        else
        {
            Add(menu, "Fixar", () => _model.Pin(item));
        }

        if (_model.Style == StartStyle.Panel) Add(menu, "Colocar nos jogos", () => _model.AddGame(item));
        AddIcon(menu, _model.KeysOf(item), item.Name);
        AddFile(menu, item.App);
        return menu;
    }

    /// <summary>Os jogos do Painel são escolhidos à mão. No estilo Jogos, a lista é a de todos os encontrados.</summary>
    private ContextMenu? MenuOf(StartGameCard card)
    {
        if (_model.Style != StartStyle.Panel) return null;
        var menu = NewMenu();
        Add(menu, "Mover para o início", () => _model.MoveGameFirst(card));
        if (_model.ItemOf(card) is not null) Add(menu, "Passar para os fixados", () => _model.PinGame(card));
        Add(menu, "Remover dos jogos", () => _model.RemoveGame(card));
        AddIcon(menu, _model.KeysOf(card), card.Name);
        if (_model.ItemOf(card) is { } item) AddFile(menu, item.App);
        return menu;
    }

    /// <summary>Os jogos encontrados no computador e, por último, qualquer outro programa.</summary>
    private ContextMenu MenuOfGames()
    {
        const int most = 14;
        var menu = NewMenu();
        foreach (var game in _model.GamesToAdd().Take(most)) Add(menu, $"Adicionar {game.Name}", () => _model.AddGame(game));
        Add(menu, "Escolher outro programa…", _model.PickGame);
        return menu;
    }

    private ContextMenu MenuOfForecast()
    {
        var menu = NewMenu();
        Add(menu, _model.NeedsCity ? "Escolher cidade" : "Trocar cidade", () => _model.ChooseCityCommand.Execute(null));
        return menu;
    }

    private void AddIcon(ContextMenu menu, IReadOnlyList<string> keys, string name)
    {
        Add(menu, "Alterar ícone", () => _model.ChangeIcon(keys, name));
        Add(menu, "Restaurar ícone original", () => _model.RestoreIcon(keys));
        if (!_model.HasIcon(keys) && menu.Items[^1] is MenuItem restore) (restore.IsEnabled, restore.Opacity) = (false, 0.4);
    }

    private void AddFile(ContextMenu menu, StartApp app)
    {
        if (app.Target is { } target && System.IO.File.Exists(target)) Add(menu, "Abrir local do arquivo", () => _model.Leave(() => Shell.ShowInFolder(target)));
        if (StartActions.CanElevate(app)) Add(menu, "Executar como administrador", () => _model.Leave(() => StartActions.OpenAsAdministrator(app)));
    }

    private void OnClick(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is Button { Name: "AddGame" } add)
        {
            var games = MenuOfGames();
            (games.PlacementTarget, games.Placement) = (add, System.Windows.Controls.Primitives.PlacementMode.Bottom);
            games.IsOpen = true;
            return;
        }

        if (e.OriginalSource is not Button { Name: "Power" } power) return;
        var menu = NewMenu();
        (menu.PlacementTarget, menu.Placement) = (power, System.Windows.Controls.Primitives.PlacementMode.Top);
        Add(menu, "Bloquear", () => _model.Power(PowerChoice.Lock));
        Add(menu, "Suspender", () => _model.Power(PowerChoice.Sleep));
        Add(menu, "Reiniciar", () => _model.Power(PowerChoice.Restart));
        Add(menu, "Desligar", () => _model.Power(PowerChoice.ShutDown));
        Add(menu, "Sair da conta", () => _model.Power(PowerChoice.SignOut));
        menu.IsOpen = true;
    }

    private ContextMenu NewMenu()
    {
        var menu = new ContextMenu { PlacementTarget = this };
        menu.Resources.MergedDictionaries.Add(Load("Themes/Dark"));
        Neutral(menu.Resources);
        menu.Closed += (_, _) => FocusSearch();
        return _menu = menu;
    }

    /// <summary>Os menus do botão direito e os nomes seguem o preto e cinza do menu Iniciar, e não o grafite azulado da janela.</summary>
    private static void Neutral(ResourceDictionary resources) => (resources["CardTop"], resources["BorderStrong"]) = (resources["MenuPlain"], resources["MenuLine"]);

    private static void Add(ContextMenu menu, string text, Action action)
    {
        var item = new MenuItem { Header = text.Replace("_", "__", StringComparison.Ordinal) }; // O traço baixo viraria atalho de teclado.
        item.Click += (_, _) => action();
        menu.Items.Add(item);
    }

    /// <summary>O nome inteiro só aparece quando está cortado, e só depois que o mouse anda: o menu pode abrir ou mudar embaixo dele.</summary>
    private void OnTip(Button tile, ToolTip tip, ToolTipEventArgs e)
    {
        if (Pointer() != _still && All<TextBlock>(tile).Any(IsCut)) _tip = tip;
        else e.Handled = true;
    }

    private void HideTip()
    {
        if (_tip is { } tip) tip.IsOpen = false;
        (_tip, _still) = (null, Pointer());
    }

    /// <summary>Lugar na tela: em relação ao menu, ele mudaria sozinho enquanto a janela é posicionada.</summary>
    private static (int X, int Y) Pointer() => WindowInterop.GetCursorPos(out var at) ? (at.X, at.Y) : default;

    private static bool IsCut(TextBlock text)
    {
        var whole = new TextBlock { Text = text.Text, FontFamily = text.FontFamily, FontSize = text.FontSize, FontWeight = text.FontWeight };
        whole.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return whole.DesiredSize.Width > text.ActualWidth + 0.5;
    }

    private void OnModel(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(StartMenuModel.ShowsAll) or nameof(StartMenuModel.Query)) HideTip();
        if (e.PropertyName == nameof(StartMenuModel.ShowsAll)) FocusSearch();
        if (e.PropertyName is not nameof(StartMenuModel.Selected) || _model.Selected is not { } selected) return;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () =>
        {
            foreach (var list in All<ItemsControl>(this).Where(l => l.IsVisible && ReferenceEquals(l.ItemsSource, _model.Rows)))
            {
                if (list is ListBox box) box.ScrollIntoView(selected);
                else (list.ItemContainerGenerator.ContainerFromItem(selected) as FrameworkElement)?.BringIntoView();
            }
        });
    }

    /// <summary>Marca as áreas que se revezam no mesmo lugar, como os fixados e os resultados da pesquisa.</summary>
    public static readonly DependencyProperty AppearsProperty = DependencyProperty.RegisterAttached("Appears", typeof(bool), typeof(StartMenuView), new(false, (d, _) => ((FrameworkElement)d).IsVisibleChanged += OnAppear));

    public static bool GetAppears(DependencyObject d) => (bool)d.GetValue(AppearsProperty);
    public static void SetAppears(DependencyObject d, bool value) => d.SetValue(AppearsProperty, value);

    private static void OnAppear(object sender, DependencyPropertyChangedEventArgs e)
    {
        var area = (FrameworkElement)sender;
        if (!area.IsVisible || Above<StartMenuView>(area) is not { IsCalm: true, _model.IsAnimated: true }) return;
        var time = new Duration(TimeSpan.FromMilliseconds(200));
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var slide = new TranslateTransform();
        area.RenderTransform = slide;
        slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(10, 0, time) { EasingFunction = ease });
        area.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, time) { EasingFunction = ease });
    }

    private Button? FirstTile() => All<Button>(this).FirstOrDefault(b => b is { IsVisible: true, IsEnabled: true, DataContext: StartItem or StartGameCard });
    private static StartEntry? RowAt(object source) => source is DependencyObject o && Above<ListBoxItem>(o) is { DataContext: StartEntry entry and not StartHeader } ? entry : null;
    private static ResourceDictionary Load(string name) => new() { Source = new Uri($"pack://application:,,,/{name}.xaml") };

    private static T? Above<T>(DependencyObject? from) where T : DependencyObject
    {
        for (var at = from; at is not null; at = at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at)) if (at is T found) return found;
        return null;
    }

    private static T? Find<T>(DependencyObject root, string name) where T : FrameworkElement => All<T>(root).FirstOrDefault(e => e.Name == name);

    internal static IEnumerable<T> All<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found) yield return found;
            foreach (var inner in All<T>(child)) yield return inner;
        }
    }
}
