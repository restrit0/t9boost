using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using T9Boost.App.Services;
using T9Boost.App.StartMenu;
using T9Boost.App.Widgets;
using T9Boost.Core.Common;
using T9Boost.Core.StartMenu;
using T9Boost.Windows;

namespace T9Boost.App.ViewModels;

public sealed partial class StartStyleCard(StartStyle style, string name, string note) : ObservableObject
{
    public StartStyle Style { get; } = style;
    public string Name { get; } = name;
    public string Note { get; } = note;
    public bool IsOriginal => Style == StartStyle.Original;
    [ObservableProperty] private bool _isOn;
    [ObservableProperty] private Brush? _picture;
}

/// <summary>Escolha do menu Iniciar. As amostras são os próprios menus, com os aplicativos deste computador sobre o papel de parede atual.</summary>
public sealed partial class StartMenuViewModel : PageViewModel
{
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private bool _shown, _drawing;

    public StartMenuViewModel(AppServices services, IUserInterface ui) : base(services, ui) => Refresh();

    public IReadOnlyList<StartStyleCard> Cards { get; } =
    [
        new(StartStyle.Glass, "Vidro", "Pesquisa e favoritos"), new(StartStyle.Columns, "Duas colunas", "Todos os apps à vista"), new(StartStyle.Panel, "Painel", "Hora, clima e música"),
        new(StartStyle.FullScreen, "Tela cheia", "Tudo grande"), new(StartStyle.Games, "Jogos", "Abriu, jogou"), new(StartStyle.Original, "Original do Windows", "O menu de sempre"),
    ];

    private StartStyle Style => Services.Settings.Current.StartMenu.Style;
    public bool IsOn => Style != StartStyle.Original;
    public string StatusText => !IsOn ? "Original do Windows" : Services.StartMenu.IsHeldByGame ? "Pausado durante o jogo" : NameOf(Style);
    public string StatusColor => !IsOn ? "Muted" : Services.StartMenu.IsHeldByGame ? "Accent" : "Good";

    /// <summary>Quem mostra o menu é o T9Boost: para valer desde que o PC liga, ele precisa iniciar com o Windows.</summary>
    public bool NeedsStartup => IsOn && !Shell.StartsWithWindows;

    /// <summary>As animações do Windows estão desligadas: o usuário decide se os menus se movem mesmo assim.</summary>
    public bool IsStill => IsOn && !System.Windows.SystemParameters.ClientAreaAnimation;
    public string MotionText => Services.Settings.Current.StartMenu.AlwaysAnimated ? "Os menus se movem mesmo com as animações do Windows desligadas." : "As animações do Windows estão desligadas, por isso o menu abre direto, sem movimento.";
    public string MotionAction => Services.Settings.Current.StartMenu.AlwaysAnimated ? "Abrir direto" : "Animar os menus";

    public override void OnShown()
    {
        if (_shown) return;
        _shown = true;
        Services.StartMenu.Changed += Refresh;
        Refresh();
        _ = DrawAsync();
    }

    public override void OnHidden()
    {
        if (!_shown) return;
        _shown = false;
        Services.StartMenu.Changed -= Refresh;
        foreach (var card in Cards) card.Picture = null;
    }

    public void Refresh()
    {
        foreach (var card in Cards) card.IsOn = card.Style == Style;
        foreach (var name in new[] { nameof(IsOn), nameof(StatusText), nameof(StatusColor), nameof(NeedsStartup), nameof(IsStill), nameof(MotionText), nameof(MotionAction) }) OnPropertyChanged(name);
    }

    [RelayCommand]
    private void Choose(StartStyleCard card)
    {
        if (card.Style == Style) return;
        Services.StartMenu.Choose(card.Style);
        Refresh();
        Ui.Notify(card.IsOriginal ? "Menu original do Windows de volta." : Services.StartMenu.IsHeldByGame ? $"Menu {card.Name} escolhido. Ele aparece quando o jogo fechar." : $"Menu {card.Name} ligado. Aperte a tecla Windows ou clique em Iniciar.", NoticeKind.Success);
    }

    public void Restore()
    {
        if (IsOn) Choose(Cards[^1]);
    }

    [RelayCommand] private void Try() => Services.StartMenu.Open();

    [RelayCommand]
    private async Task ImportPins()
    {
        await Services.StartMenu.Library.ImportAgainAsync();
        Ui.Notify("Fixados iguais aos do menu original.", NoticeKind.Success);
    }

    [RelayCommand]
    private void ToggleMotion()
    {
        Services.Settings.Update(s => s with { StartMenu = s.StartMenu with { AlwaysAnimated = !s.StartMenu.AlwaysAnimated } });
        Refresh();
    }

    [RelayCommand]
    private void StartWithWindows()
    {
        Shell.StartsWithWindows = true;
        OnPropertyChanged(nameof(NeedsStartup));
    }

    private static string NameOf(StartStyle style) => style switch { StartStyle.Glass => "Vidro", StartStyle.Columns => "Duas colunas", StartStyle.Panel => "Painel", StartStyle.FullScreen => "Tela cheia", _ => "Jogos" };

    /// <summary>Um menu por vez, com pausas, para a página não travar.</summary>
    private async Task DrawAsync()
    {
        if (_drawing) return;
        _drawing = true;
        var wallpaper = new WallpaperGlass();
        try
        {
            var library = Services.StartMenu.Library;
            await library.RefreshAsync();
            foreach (var card in Cards.Where(c => !c.IsOriginal))
            {
                if (!_shown) return;
                card.Picture = StartMenuModel.Fill(await DrawAsync(card.Style, library, wallpaper));
            }
        }
        catch (Exception e)
        {
            LocalLog.Error("Amostras do menu Iniciar.", e);
        }
        finally
        {
            _drawing = false;
        }
    }

    private async Task<ImageSource> DrawAsync(StartStyle style, StartLibrary library, WallpaperGlass wallpaper)
    {
        const double width = 1440, height = 810, shown = 480;
        using var model = new StartMenuModel(Services, library, style);
        var view = new StartMenuView(model, hasBlur: true);
        try
        {
            var full = style == StartStyle.FullScreen;
            var (scene, area) = (new Size(width, height), new Size(full ? width : double.PositiveInfinity, full ? height : double.PositiveInfinity));
            Arrange();
            await model.PrepareAsync();
            await _dispatcher.InvokeAsync(Arrange, DispatcherPriority.ApplicationIdle); // As ligações de dados já chegaram.
            await _dispatcher.InvokeAsync(Arrange, DispatcherPriority.ApplicationIdle);
            var screen = Screens.All().FirstOrDefault(s => s.IsPrimary) ?? Screens.All()[0];
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.PushTransform(new ScaleTransform(shown / width, shown / width));
                dc.DrawRectangle(wallpaper.Behind(screen, Screens.BoundsOf(screen.Id)), null, new Rect(scene));
                var size = view.RenderSize;
                var fit = full ? 1 : Math.Min(1, (height - 40) / size.Height);
                var place = new Rect((width - size.Width * fit) / 2, (height - size.Height * fit) / 2, size.Width * fit, size.Height * fit);
                dc.DrawRectangle(new VisualBrush(view) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(size), Stretch = Stretch.Fill }, null, place);
            }

            var image = new RenderTargetBitmap((int)(shown * 1.5), (int)(shown * 1.5 * height / width), 144, 144, PixelFormats.Pbgra32);
            image.Render(visual);
            image.Freeze();
            return image;

            void Arrange()
            {
                view.Measure(area);
                view.Arrange(new Rect(full ? scene : view.DesiredSize));
                view.UpdateLayout();
            }
        }
        finally
        {
            view.Release();
        }
    }
}
