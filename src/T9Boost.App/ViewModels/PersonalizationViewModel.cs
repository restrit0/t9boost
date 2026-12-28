using System.ComponentModel;
using System.Net.Http;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using T9Boost.App.Services;
using T9Boost.App.Widgets;
using T9Boost.Core.Common;
using T9Boost.Core.Performance;
using T9Boost.Core.Persistence;
using T9Boost.Core.Widgets;
using T9Boost.Windows;

namespace T9Boost.App.ViewModels;

/// <summary>Página de personalização: a barra e o vidro, o menu Iniciar, os ícones, os widgets e o cursor em abas, e um botão para ligar ou desligar tudo.</summary>
public sealed partial class PersonalizationViewModel : PageViewModel
{
    private bool _shown;

    public PersonalizationViewModel(AppServices services, IUserInterface ui) : base(services, ui)
    {
        Glass = new(services, ui);
        Widgets = new(services, ui);
        Cursor = new(services, ui);
        Icons = new(services, ui);
        StartMenu = new(services, ui);
        Glass.PropertyChanged += OnPart;
        Widgets.PropertyChanged += OnPart;
        Cursor.PropertyChanged += OnPart;
        Icons.PropertyChanged += OnPart;
        StartMenu.PropertyChanged += OnPart;
    }

    public GlassViewModel Glass { get; }
    public WidgetsViewModel Widgets { get; }
    public CursorViewModel Cursor { get; }
    public IconsViewModel Icons { get; }
    public StartMenuViewModel StartMenu { get; }

    [ObservableProperty] private string _tab = "Glass";

    public bool IsAnyOn => Glass.IsOn || Widgets.IsOn || Cursor.IsOn || Icons.IsOn || StartMenu.IsOn;
    public bool CanSwitch => Glass.IsIdle && Cursor.IsIdle && Icons.IsIdle && IsIdle;

    public string Summary
    {
        get
        {
            string[] on = [.. Glass.IsOn ? ["barra e vidro"] : Array.Empty<string>(), .. StartMenu.IsOn ? ["menu Iniciar"] : Array.Empty<string>(), .. Icons.IsOn ? ["ícones"] : Array.Empty<string>(), .. Widgets.IsOn ? ["widgets"] : Array.Empty<string>(), .. Cursor.IsOn ? ["cursor"] : Array.Empty<string>()];
            return on.Length == 0 ? "Aparência original do Windows" : $"Ligados: {string.Join(", ", on)}";
        }
    }

    public override void OnShown()
    {
        _shown = true;
        Current.OnShown();
        if (Tab != "Glass") Glass.OnShown(); // O botão geral depende da situação real de cada parte.
        if (Tab != "Widgets") Widgets.Refresh();
        if (Tab != "Cursor") Cursor.RefreshCondition();
        if (Tab != "Icons") Icons.Refresh();
        if (Tab != "StartMenu") StartMenu.Refresh();
    }

    public override void OnHidden()
    {
        _shown = false;
        Glass.OnHidden();
        Widgets.OnHidden();
        Icons.OnHidden();
        StartMenu.OnHidden();
    }

    [RelayCommand] private void SetTab(string tab) => Tab = tab;

    /// <summary>Liga o vidro e os widgets ou devolve a aparência original do Windows de uma vez.</summary>
    [RelayCommand]
    private async Task ToggleAll()
    {
        if (IsAnyOn)
        {
            if (Widgets.IsOn) Services.Widgets.SetEnabled(false);
            StartMenu.Restore();
            if (Cursor.IsOn) await Cursor.Restore();
            if (Icons.IsOn) await Icons.RestoreAsync();
            if (Glass.IsOn) await Glass.TurnOffAsync();
            else Ui.Notify("Aparência original restaurada.", NoticeKind.Success);
        }
        else
        {
            await Glass.TurnOnAsync();
            // Recusar o download do vidro é recusar o conjunto: os widgets têm o próprio botão.
            if (Glass.IsOn) Widgets.TurnOn();
        }

        Widgets.Refresh();
    }

    /// <summary>Abre os ajustes de um widget, a pedido do menu dele na área de trabalho.</summary>
    public void OpenWidget(WidgetKind kind)
    {
        Tab = "Widgets";
        Widgets.Select(kind);
    }

    private PageViewModel Current => Tab switch { "Glass" => Glass, "Cursor" => Cursor, "Icons" => Icons, "StartMenu" => StartMenu, _ => Widgets };

    partial void OnTabChanged(string value)
    {
        if (!_shown) return;
        if (value == "Widgets") Widgets.OnShown();
        else Widgets.OnHidden();
        if (value == "Cursor") Cursor.OnShown();
        if (value == "Icons") Icons.OnShown();
        else Icons.OnHidden();
        if (value == "StartMenu") StartMenu.OnShown();
        else StartMenu.OnHidden();
    }

    private void OnPart(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not ((null or "") or nameof(GlassViewModel.IsOn) or nameof(IsIdle))) return;
        OnPropertyChanged(nameof(IsAnyOn));
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(CanSwitch));
    }
}

public sealed partial class WidgetRow(WidgetKind kind) : ObservableObject
{
    public WidgetKind Kind { get; } = kind;
    public string Name => WidgetController.NameOf(Kind);

    public string Note { get; } = kind switch
    {
        WidgetKind.Weather => "Da sua cidade, reconhecida pelo Windows, com dados do Open-Meteo.",
        WidgetKind.Notes => "Escreva direto na área de trabalho. Fica guardado só neste computador.",
        WidgetKind.CpuTemperature or WidgetKind.Fans => "Usa a mesma leitura do painel flutuante.",
        WidgetKind.Gpu => "Uso e temperatura.",
        WidgetKind.Media => "Do Spotify, navegador ou outro programa que informe ao Windows.",
        _ => "",
    };

    [ObservableProperty] private bool _isOn;
    [ObservableProperty] private bool _isSelected;
}

public sealed record WidgetColor(string Name, string Hex, Brush Swatch);

public sealed partial class WidgetsViewModel : PageViewModel
{
    private static readonly WidgetColor[] Palette = [.. new[]
    {
        ("Branco", "#F4F7FB"), ("Preto", "#0B0C10"), ("Azul T9Boost", "#2B8CFF"), ("Ciano", "#35D0E6"), ("Verde", "#34D17B"), ("Amarelo", "#FFC53D"), ("Laranja", "#FF8A3D"), ("Vermelho", "#FF6262"), ("Rosa", "#FF7AC6"), ("Roxo", "#A67CFF"),
    }.Select(c => new WidgetColor(c.Item1, c.Item2, Swatch(c.Item2)))];

    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private bool _shown;
    private CancellationTokenSource? _search;

    public WidgetsViewModel(AppServices services, IUserInterface ui) : base(services, ui)
    {
        Rows = [.. Enum.GetValues<WidgetKind>().Select(k => new WidgetRow(k))];
        Refresh();
    }

    public IReadOnlyList<WidgetRow> Rows { get; }
    public IReadOnlyList<WidgetColor> Colors => Palette;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasSelection)), NotifyPropertyChangedFor(nameof(IsWeather)), NotifyPropertyChangedFor(nameof(SelectedName))]
    private WidgetRow? _selected;

    [ObservableProperty] private IReadOnlyList<Choice<string>> _monitors = [];
    [ObservableProperty] private IReadOnlyList<Choice<string>> _fonts = [];
    [ObservableProperty] private string _cityText = "";
    [ObservableProperty] private string _cityNote = "";
    [ObservableProperty] private IReadOnlyList<WeatherCity> _cities = [];

    private DesktopSettings Options => Services.Settings.Current.Desktop;
    private WidgetSettings Look => Selected is { } row ? Options.Of(row.Kind) : new();

    public bool IsOn => Options.Enabled;
    public bool HasSelection => Selected is not null;
    public bool IsWeather => Selected?.Kind == WidgetKind.Weather;
    public string SelectedName => Selected?.Name ?? "";
    public string StatusText => !IsOn ? "Desativados" : Services.Widgets?.IsHeldByGame == true ? "Ocultos durante o jogo" : "Ativados";
    public string StatusColor => !IsOn ? "Muted" : Services.Widgets?.IsHeldByGame == true ? "Accent" : "Good";

    public bool LowPower { get => Options.LowPower; set => Services.Widgets.Save(d => d with { LowPower = value }); }
    public bool HideInGames { get => Options.HideInGames; set => Services.Widgets.Save(d => d with { HideInGames = value }); }

    public bool Magnetic { get => Services.Settings.Current.Placement.Magnetic; set => Placement.SetMagnetic(Services, value); }
    public bool WholeScreen { get => Services.Settings.Current.Placement.WholeScreen; set => Placement.SetWholeScreen(Services, value); }

    /// <summary>Só existe com o widget na tela: as posições prontas dependem do tamanho dele.</summary>
    public bool CanPlace => Selected is { } row && Services.Widgets?.Windows.ContainsKey(row.Kind) == true;
    public IReadOnlyList<Choice<ScreenCorner>> Corners => Placement.Corners;
    public Choice<ScreenCorner> Corner
    {
        get => Corners.First(c => c.Value == (Selected is { } row && Services.Widgets?.Windows.GetValueOrDefault(row.Kind) is { } window ? window.Corner : ScreenCorner.Free));
        set
        {
            if (value is not null && Selected is { } row) Services.Widgets.Windows.GetValueOrDefault(row.Kind)?.GoTo(value.Value);
        }
    }

    /// <summary>Os widgets são janelas do T9Boost: para aparecerem ao ligar o PC, ele precisa iniciar com o Windows.</summary>
    public bool StartsWithWindows
    {
        get => Shell.StartsWithWindows;
        set
        {
            Shell.StartsWithWindows = value;
            OnPropertyChanged();
        }
    }

    public Choice<string>? Monitor
    {
        get => Monitors.FirstOrDefault(m => m.Value == Look.Monitor) ?? Monitors.FirstOrDefault();
        set
        {
            if (value is not null) Set(w => w with { Monitor = value.Value });
        }
    }

    public Choice<string>? Font
    {
        get => Fonts.FirstOrDefault(f => f.Value == Look.Font) ?? Fonts.FirstOrDefault();
        set
        {
            if (value is not null) Set(w => w with { Font = value.Value });
        }
    }

    public double Scale { get => Look.Scale; set => Set(w => w with { Scale = (int)value }); }
    public double TextSize { get => Look.TextSize; set => Set(w => w with { TextSize = (int)value }); }
    public double Opacity { get => Look.Opacity; set => Set(w => w with { Opacity = (int)value }); }
    public double Border { get => Look.Border; set => Set(w => w with { Border = (int)value }); }
    public double Radius { get => Look.Radius; set => Set(w => w with { Radius = (int)value }); }
    public bool HasGlass { get => Look.Glass; set => Set(w => w with { Glass = value }); }
    public bool IsLocked { get => Look.Locked; set => Set(w => w with { Locked = value }); }

    /// <summary>Aceita o código completo; enquanto está incompleto, nada muda.</summary>
    public string Color
    {
        get => Look.Color.Length > 0 ? Look.Color : Palette[0].Hex;
        set
        {
            if (WidgetSettings.IsColor(value)) Set(w => w with { Color = value });
        }
    }

    public string Accent
    {
        get => Look.Accent.Length > 0 ? Look.Accent : Palette[2].Hex;
        set
        {
            if (WidgetSettings.IsColor(value)) Set(w => w with { Accent = value });
        }
    }

    public override void OnShown()
    {
        if (_shown) return;
        _shown = true;
        var number = 1;
        Monitors = [new("Principal", ""), .. Screens.All().Select(s => new Choice<string>($"Monitor {number++} ({s.Right - s.Left}×{s.Bottom - s.Top}){(s.IsPrimary ? ", principal" : "")}", s.Id))];
        if (Fonts.Count == 0) Fonts = [new("Padrão do T9Boost", ""), .. System.Windows.Media.Fonts.SystemFontFamilies.Select(f => f.Source).Distinct().Order(StringComparer.CurrentCultureIgnoreCase).Select(n => new Choice<string>(n, n))];
        Services.Widgets.Changed += OnChanged;
        Services.Settings.Changed += OnSettings;
        Refresh();
    }

    public override void OnHidden()
    {
        if (!_shown) return;
        _shown = false;
        _search?.Cancel();
        Services.Widgets.Changed -= OnChanged;
        Services.Settings.Changed -= OnSettings;
    }

    [RelayCommand]
    private void Toggle()
    {
        if (IsOn) Services.Widgets.SetEnabled(false);
        else TurnOn();
        Refresh();
    }

    internal void TurnOn()
    {
        if (IsOn) return;
        Services.Widgets.SetEnabled(true);
        Ui.Notify(Services.Widgets.IsHeldByGame ? "Os widgets aparecem quando o jogo fechar." : "Widgets na área de trabalho. Arraste para mudar de lugar e use o botão direito para mais opções.", NoticeKind.Success);
    }

    [RelayCommand]
    private void ToggleWidget(WidgetRow row)
    {
        Services.Widgets.Save(row.Kind, w => w with { Enabled = !w.Enabled });
        if (Options.Of(row.Kind).Enabled) Select(row.Kind);
        Refresh();
    }

    [RelayCommand]
    private void Customize(WidgetRow row)
    {
        if (Selected == row) Select(null);
        else Select(row.Kind);
    }

    [RelayCommand] private void PickColor(WidgetColor color) => Color = color.Hex;
    [RelayCommand] private void PickAccent(WidgetColor color) => Accent = color.Hex;

    /// <summary>Volta à aparência de fábrica sem tirar o widget de onde está.</summary>
    [RelayCommand]
    private void ResetWidget() => Set(w => DesktopSettings.Default(Selected!.Kind) with { Enabled = w.Enabled, Monitor = w.Monitor, X = w.X, Y = w.Y });

    [RelayCommand]
    private void Arrange()
    {
        if (Services.Widgets.IsOpen) Services.Widgets.Arrange();
        else Ui.Notify("Ligue os widgets para organizá-los na tela.");
    }

    [RelayCommand]
    private async Task ResetAll()
    {
        if (!await Ui.ConfirmAsync(new("Restaurar todos os widgets?", "Quais estão ligados, o lugar e a aparência voltam ao padrão. As anotações e a cidade são mantidas.", [], "Restaurar"))) return;
        Services.Widgets.Save(d => new DesktopSettings { Enabled = d.Enabled, City = d.City, FindsCity = d.FindsCity, IsCityFound = d.IsCityFound });
        // As janelas mudam de tamanho antes de ganharem o novo lugar.
        await _dispatcher.InvokeAsync(Services.Widgets.Arrange, DispatcherPriority.ApplicationIdle);
        Refresh();
    }

    [RelayCommand]
    private async Task SearchCity()
    {
        if (CityText.Trim().Length < 2) return;
        _search?.Cancel();
        _search = new();
        var cancellation = _search.Token;
        CityNote = "Procurando...";
        try
        {
            var found = await Services.Widgets.Weather.SearchAsync(CityText, cancellation);
            Cities = found;
            CityNote = found.Count == 0 ? "Nenhuma cidade encontrada com esse nome." : "Escolha a sua:";
        }
        catch (Exception e) when (e is HttpRequestException or System.Text.Json.JsonException or TaskCanceledException)
        {
            if (cancellation.IsCancellationRequested) return;
            LocalLog.Info($"Busca de cidade indisponível: {e.GetType().Name}.");
            CityNote = "Não foi possível consultar agora. Confira a internet e tente de novo.";
        }
    }

    [RelayCommand]
    private void ChooseCity(WeatherCity city)
    {
        Services.Widgets.Save(d => d.Choose(city));
        (Cities, CityText) = ([], "");
        ShowCity();
    }

    [RelayCommand]
    private void ForgetCity()
    {
        Services.Widgets.Save(d => d.Choose(null));
        ShowCity();
    }

    /// <summary>Volta a reconhecer a cidade sozinho, no lugar da que foi escolhida.</summary>
    [RelayCommand]
    private async Task FindCity()
    {
        var before = Options.City;
        Services.Widgets.Save(d => d with { FindsCity = true, IsCityFound = true });
        (Cities, CityText, CityNote) = ([], "", "Perguntando ao Windows...");
        await Services.City.FindAsync();
        if (Services.City.State != CitySearch.Found && before is not null) Services.Widgets.Save(d => d.Choose(before));
        ShowCity();
        if (Services.City.State == CitySearch.Denied) CityNote = "A localização do Windows está desligada. Ligue-a na janela que abriu, junto com a permissão para aplicativos da área de trabalho.";
        if (Services.City.State == CitySearch.Denied) CityFinder.OpenWindowsSettings();
        if (Services.City.State == CitySearch.Unavailable) CityNote = "O Windows não informou onde este computador está. Busque a cidade pelo nome.";
    }

    [RelayCommand] private void OpenWeatherSource() => _ = Shell.OpenTool("https://open-meteo.com/");

    public void Select(WidgetKind? kind)
    {
        Selected = Rows.FirstOrDefault(r => r.Kind == kind);
        foreach (var row in Rows) row.IsSelected = row == Selected;
        ShowCity();
        Refresh();
    }

    public void Refresh()
    {
        foreach (var row in Rows) row.IsOn = Options.Of(row.Kind).Enabled;
        foreach (var name in new[] { nameof(IsOn), nameof(StatusText), nameof(StatusColor), nameof(LowPower), nameof(HideInGames), nameof(StartsWithWindows), nameof(Monitor), nameof(Font), nameof(Scale), nameof(TextSize), nameof(Opacity), nameof(Border), nameof(Radius), nameof(HasGlass), nameof(IsLocked), nameof(Magnetic), nameof(WholeScreen), nameof(CanPlace), nameof(Corner), nameof(Color), nameof(Accent) })
            OnPropertyChanged(name);
    }

    private void Set(Func<WidgetSettings, WidgetSettings> change)
    {
        if (Selected is not { } row || change(Look).Normalize() == Look) return;
        Services.Widgets.Save(row.Kind, change);
    }

    private void ShowCity() => CityNote = Options.City is { } city ? $"Cidade atual: {city.Name}{(city.Region.Length > 0 ? $", {city.Region}" : "")}{(Options.IsCityFound ? " (reconhecida pelo Windows)" : "")}" : "Nenhuma cidade escolhida.";
    private void OnChanged() => _dispatcher.BeginInvoke(Refresh);
    private void OnSettings(AppSettings settings) => _dispatcher.BeginInvoke(Refresh);

    private static SolidColorBrush Swatch(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }
}
