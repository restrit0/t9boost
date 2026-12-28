using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using T9Boost.App.Services;
using T9Boost.Core.Common;
using T9Boost.Core.Files;
using T9Boost.Core.Games;
using T9Boost.Core.StartMenu;
using T9Boost.Core.Widgets;
using T9Boost.Windows;
using T9Boost.Windows.Desktop;
using T9Boost.Windows.StartMenu;

namespace T9Boost.App.StartMenu;

/// <param name="Name">O dia da semana em três letras, só para hoje.</param>
public sealed record StartDay(string Text, bool IsToday, string Name);

/// <summary>Uma das próximas horas da previsão.</summary>
public sealed record StartHour(string Time, WeatherSky Sky, bool IsDay, string Temperature, string Rain);

/// <summary>Cartão do estilo Jogos e da coluna de jogos do Painel. A capa e o ícone chegam depois, dos arquivos que já estão no computador.</summary>
public sealed partial class StartGameCard(StartGame game, bool first) : ObservableObject
{
    public StartGame Game { get; } = game;
    public string Name => Game.Name;

    /// <summary>O jogado por último recebe o botão em destaque.</summary>
    public bool IsFirst { get; } = first;

    [ObservableProperty] private ImageSource? _cover;
    [ObservableProperty] private ImageSource? _icon;
    [ObservableProperty] private Brush? _fill;

    /// <summary>A luz atrás do ícone, na cor dele. Só no Painel.</summary>
    [ObservableProperty] private ImageSource? _glow;
}

/// <summary>O que os menus mostram. As leituras de hora, clima, música e uso do computador só acontecem com o menu aberto.</summary>
public sealed partial class StartMenuModel : ObservableObject, IDisposable
{
    private const int HoursShown = 5;
    private const double WidestCover = 198, TallestCover = WidestCover * 9 / 16; // A largura do texto e a altura de um vídeo nela.
    private static readonly TimeSpan WeatherValidity = TimeSpan.FromMinutes(30), WeatherPace = TimeSpan.FromSeconds(20);
    private readonly AppServices _services;
    private readonly StartLibrary _library;
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly DispatcherTimer _clock = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
    private readonly CancellationTokenSource _stop = new();
    private MediaSession? _media;
    private byte[]? _cover, _coverShown;
    private DateOnly _day, _shownMonth;
    private DateTime _weatherAt;
    private IReadOnlyList<InstalledGame> _installed = [];
    private bool _open, _readingMedia, _readingWeather, _gamesRead, _gamesListed, _fromWindows;

    public StartMenuModel(AppServices services, StartLibrary library, StartStyle style)
    {
        (_services, _library, Style) = (services, library, style);
        UserName = StartActions.UserName();
        _ = ShowUserAsync();
        library.Changed += Fill;
        library.IconChanged += OnIcon;
        services.City.Changed += OnCity;
        _clock.Tick += (_, _) => Tick();
        Fill();
        ShowTime();
    }

    public StartStyle Style { get; }

    /// <summary>Segue a opção "Efeitos de animação" do Windows, a menos que o usuário peça o movimento só nos menus.</summary>
    public bool IsAnimated => _services.Settings.Current.StartMenu.AlwaysAnimated || SystemParameters.ClientAreaAnimation;

    /// <summary>Some da tela, ainda com o foco: só quem está na frente pode dar a frente ao programa que vai abrir.</summary>
    public event Action? Leaving;

    public event Action? CloseRequested;

    /// <summary>Abre os ajustes da previsão do tempo.</summary>
    public event Action? CityRequested;

    /// <summary>Pede a imagem que vai no lugar do ícone destes itens.</summary>
    public event Action<IReadOnlyList<string>, string>? IconRequested;

    /// <summary>Abre a janela do T9Boost.</summary>
    public event Action? AppRequested;

    public string UserName { get; }
    public string Initial => UserName.Length > 0 ? UserName[..1].ToUpper(Format.Culture) : "?";

    [ObservableProperty] private IReadOnlyList<StartItem> _pins = [];
    [ObservableProperty] private IReadOnlyList<StartItem> _suggestions = [];
    [ObservableProperty] private IReadOnlyList<StartEntry> _everyRow = [];
    [ObservableProperty] private IReadOnlyList<StartItem> _everything = [];
    [ObservableProperty] private IReadOnlyList<StartItem> _otherApps = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(GameWidth))] private IReadOnlyList<StartGameCard> _games = [];
    [ObservableProperty] private bool _hasNoGames;

    /// <summary>O menu terminou de abrir: o céu pode se mover. Escondido, nada se move.</summary>
    [ObservableProperty] private bool _isLive;

    /// <summary>Os fixados do Painel, sem o que já tem lugar próprio nele: o T9Boost e os jogos da coluna ao lado.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(PinColumns))] private IReadOnlyList<StartItem> _panelPins = [];

    /// <summary>Três linhas cabem no Painel: a quinta coluna só entra quando elas não bastam.</summary>
    public int PinColumns => PanelPins.Count > 12 ? 5 : 4;

    /// <summary>Cinco jogos ocupam a linha. Com mais, um pedaço do sexto aparece, para mostrar que a linha anda com a roda do mouse.</summary>
    public double GameWidth => Games.Count > 5 ? 93 : 102.4;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(Rows)), NotifyPropertyChangedFor(nameof(IsHome)), NotifyPropertyChangedFor(nameof(IsSearching)), NotifyPropertyChangedFor(nameof(IsListing)), NotifyPropertyChangedFor(nameof(ListText))]
    private string _query = "";

    [ObservableProperty, NotifyPropertyChangedFor(nameof(Rows)), NotifyPropertyChangedFor(nameof(IsHome)), NotifyPropertyChangedFor(nameof(IsListing)), NotifyPropertyChangedFor(nameof(AllText))]
    private bool _showsAll;

    /// <summary>A lista está aberta para escolher um jogo da coluna: o clique adiciona em vez de abrir.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ListText))] private bool _isPicking;

    private IReadOnlyList<StartEntry> _results = [];
    private StartEntry? _selected;

    public bool IsSearching => Query.Trim().Length > 0;
    public bool IsHome => !IsSearching && !ShowsAll;
    public bool IsListing => !IsHome;
    public string ListText => IsPicking ? "Escolha o jogo" : IsSearching ? "Resultados" : "Todos os apps";
    public string AllText => ShowsAll ? "‹  Voltar" : "Todos  ›";

    /// <summary>A lista no lugar dos fixados: os resultados da pesquisa ou todos os aplicativos.</summary>
    public IReadOnlyList<StartEntry> Rows => IsSearching ? _results : ShowsAll ? EveryRow : [];

    public StartEntry? Selected
    {
        get => _selected;
        set
        {
            if (value is StartHeader || value == _selected) return;
            if (_selected is not null) _selected.IsSelected = false;
            _selected = value;
            if (value is not null) value.IsSelected = true;
            OnPropertyChanged();
        }
    }

    [ObservableProperty] private string _greeting = "";
    [ObservableProperty] private string _time = "";
    [ObservableProperty] private string _date = "";
    [ObservableProperty] private string _month = "";
    [ObservableProperty] private IReadOnlyList<StartDay> _days = [];
    [ObservableProperty] private string _weather = "";
    [ObservableProperty] private string _city = "";
    [ObservableProperty] private string _condition = "";
    [ObservableProperty] private string _range = "";
    [ObservableProperty] private string _notice = "";
    [ObservableProperty] private bool _isAlert;
    [ObservableProperty] private IReadOnlyList<StartHour> _hours = [];
    [ObservableProperty] private bool _needsCity;

    /// <summary>Por que ainda não há cidade, e o botão que resolve.</summary>
    [ObservableProperty] private string _cityHint = "", _cityAction = "";
    [ObservableProperty] private WeatherSky _sky;
    [ObservableProperty] private bool _isDay = true;
    [ObservableProperty] private bool _hasWeather;
    [ObservableProperty] private bool _hasSky;
    [ObservableProperty] private string _song = "Nada tocando";
    [ObservableProperty] private string _artist = "Abra uma música para controlar aqui";
    [ObservableProperty] private Brush? _songCover;
    [ObservableProperty] private Size _coverSize = new(111, 111);
    [ObservableProperty] private Brush? _userPicture;
    [ObservableProperty] private double _songProgress;
    [ObservableProperty] private bool _hasProgress;
    [ObservableProperty] private bool _hasSong;
    [ObservableProperty] private bool _isPlaying;
    [ObservableProperty] private double _cpu;
    [ObservableProperty] private double _memory;
    [ObservableProperty] private double _gpu;
    [ObservableProperty] private string _cpuText = "";
    [ObservableProperty] private string _memoryText = "";
    [ObservableProperty] private string _gpuText = "";
    [ObservableProperty] private string _cpuHeat = "";
    [ObservableProperty] private string _gpuHeat = "";
    [ObservableProperty] private string _memoryUse = "";

    /// <summary>Volta ao começo e liga as leituras que o estilo mostra.</summary>
    public void Open()
    {
        _open = true;
        (Query, ShowsAll) = ("", false);
        ShowTime();
        if (_shownMonth.Month != _day.Month || _shownMonth.Year != _day.Year) ShowMonth(_day);
        _ = _library.RefreshAsync();
        _clock.Start();
        if (Style is StartStyle.Games or StartStyle.Panel) _ = ReadGamesAsync();
        if (Style != StartStyle.Panel) return;
        _weatherAt = default;
        _services.Performance.Updated += OnPerformance;
        _services.Performance.SetPace(this, TimeSpan.FromSeconds(1));
        ReadMedia();
        ReadWeather();
    }

    public void Close()
    {
        if (!_open) return;
        _open = false;
        _clock.Stop();
        if (Style != StartStyle.Panel) return;
        _services.Performance.SetPace(this, null);
        _services.Performance.Updated -= OnPerformance;
    }

    public void Dispose()
    {
        Close();
        _stop.Cancel();
        _library.Changed -= Fill;
        _library.IconChanged -= OnIcon;
        _services.City.Changed -= OnCity;
        if (_media is { } media) _ = Task.Run(media.Dispose);
    }

    /// <summary>Adianta o que o Painel leva um instante para ler, para a primeira abertura já vir completa.</summary>
    internal void Warm()
    {
        if (Style != StartStyle.Panel) return;
        ReadWeather();
        _ = ReadGamesAsync();
    }

    /// <summary>Lê uma vez tudo o que o estilo mostra, para a amostra da página.</summary>
    internal async Task PrepareAsync()
    {
        await Task.WhenAll(Pins.Concat(Suggestions).Concat(Style is StartStyle.FullScreen ? Everything.Take(35) : []).Concat(Style is StartStyle.Columns ? _library.All.Take(12) : []).Distinct().Select(i => i.LoadAsync()));
        if (Style is StartStyle.Games or StartStyle.Panel) await ReadGamesAsync();
        if (Style != StartStyle.Panel) return;
        await ReadWeatherAsync();
        if (_services.Performance.Latest?.Sample is { } sample) ShowUse(sample);
        else (CpuText, MemoryText, GpuText) = ("—", "—", "—");
    }

    /// <summary>Anda pela lista com as setas, pulando as letras.</summary>
    public void Move(int step)
    {
        var rows = Rows;
        if (rows.Count == 0) return;
        var at = Selected is null ? -1 : rows.IndexOf(Selected);
        var next = at + step;
        if (Math.Abs(step) > 1 && (next >= rows.Count || next < 0)) next = at + Math.Sign(step);
        while (next >= 0 && next < rows.Count && rows[next] is StartHeader) next += Math.Sign(step);
        if (next >= 0 && next < rows.Count) Selected = rows[next];
    }

    public bool IsPinned(StartItem item) => _library.IsPinned(item);
    public void Unpin(StartItem item) => _library.Unpin(item.App);
    public void PinFirst(StartItem item) => _library.PinFirst(item);

    /// <summary>Fixa ou muda de lugar. Um jogo que estava na coluna do Painel sai dela.</summary>
    public void Pin(StartItem item, StartItem? before = null) => _library.Pin(item.App, before);

    // Coluna de jogos do Painel: só entra e sai o que o usuário quer, na ordem dele.
    private IReadOnlyList<string> GameKeys => _services.Settings.Current.StartMenu.Games ?? StartGames.First(_installed, [.. _library.Pinned.Select(p => p.App)]);

    public void AddGame(StartItem item, StartGameCard? before = null) => _library.SaveGames(StartOrder.Place(GameKeys, StartGames.KeyOf(item.App, _installed), Key(before)));
    public void AddGame(StartGame game) => _library.SaveGames(StartOrder.Place(GameKeys, StartGames.KeyOf(game), null));
    public void MoveGame(StartGameCard card, StartGameCard? before) => _library.SaveGames(StartOrder.Place(GameKeys, Key(card)!, Key(before)));
    public void MoveGameFirst(StartGameCard card) => MoveGame(card, Games.Count > 0 ? Games[0] : null);

    /// <summary>Tira o jogo do Painel. O atalho dele também sai dos fixados, para não reaparecer do outro lado.</summary>
    public void RemoveGame(StartGameCard card)
    {
        var app = ItemOf(card);
        _library.SaveGames(StartOrder.Without(GameKeys, Key(card)!));
        if (app is not null && _library.IsPinned(app)) _library.Unpin(app.App);
    }

    /// <summary>Passa um jogo para os fixados. Só os que têm atalho no Windows podem ir.</summary>
    public void PinGame(StartGameCard card, StartItem? before = null)
    {
        if (ItemOf(card) is not { } app) return;
        _library.SaveGames(StartOrder.Without(GameKeys, Key(card)!));
        _library.Pin(app.App, before);
    }

    public StartItem? ItemOf(StartGameCard card)
    {
        var name = StartCatalog.Normalize(card.Name);
        return _library.All.FirstOrDefault(i => card.Game.App is { } app ? i.App.Id == app.Id : StartCatalog.Normalize(i.Name) == name);
    }

    // O mesmo programa pode estar nos fixados e nos jogos: o ícone escolhido vale para os dois.
    public IReadOnlyList<string> KeysOf(StartItem item) => [.. new[] { item.App.Id, StartGames.KeyOf(item.App, _installed) }.Distinct(StringComparer.OrdinalIgnoreCase)];
    public IReadOnlyList<string> KeysOf(StartGameCard card) => ItemOf(card) is { } item ? KeysOf(item) : [Key(card)!];
    public bool HasIcon(IReadOnlyList<string> keys) => _library.HasIcon(keys);
    public void RestoreIcon(IReadOnlyList<string> keys) => _library.ClearIcon(keys);

    /// <summary>O menu sai da frente para o Windows mostrar a escolha do arquivo.</summary>
    public void ChangeIcon(IReadOnlyList<string> keys, string name)
    {
        Leave(() => { }, here: true);
        _dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => IconRequested?.Invoke(keys, name));
    }

    private void OnIcon(IReadOnlyList<string> keys)
    {
        foreach (var card in Games.Where(c => KeysOf(c).Intersect(keys, StringComparer.OrdinalIgnoreCase).Any())) _ = DressAsync(card);
    }

    /// <summary>Jogos encontrados no computador que ainda não estão na coluna.</summary>
    public IReadOnlyList<StartGame> GamesToAdd()
    {
        var keys = GameKeys;
        return [.. StartGames.Build(_installed, _library.Apps, _ => null).Where(g => !StartGames.IsStore(g) && !StartOrder.Has(keys, StartGames.KeyOf(g))).OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>Abre a lista de todos os aplicativos para escolher um que o T9Boost não reconhece como jogo.</summary>
    public void PickGame() => (Query, IsPicking, ShowsAll) = ("", true, true);

    /// <summary>Volta aos fixados e aos jogos.</summary>
    public void GoHome() => (Query, ShowsAll) = ("", false);

    private static string? Key(StartGameCard? card) => card is null ? null : StartGames.KeyOf(card.Game);

    [RelayCommand]
    private void Launch(StartEntry? entry)
    {
        if (entry is null or StartHeader) return;
        if (IsPicking)
        {
            if (entry is not StartItem chosen) return;
            GoHome();
            AddGame(chosen);
            return;
        }

        Leave(() => _ = entry switch
        {
            StartItem item => StartActions.Open(item.App), StartPage page => StartActions.OpenSettings(page.Address), StartFind find => StartActions.FindFiles(find.Text), _ => false,
        });
    }

    /// <summary>O menu vai sumindo enquanto o Windows abre o programa, e só passa a frente depois do pedido entregue.</summary>
    /// <param name="here">Abre uma janela do próprio T9Boost, que precisa da linha da interface.</param>
    public async void Leave(Action open, bool here = false)
    {
        Leaving?.Invoke();
        try
        {
            if (here) open();
            else await Task.Run(open);
        }
        catch (Exception e)
        {
            LocalLog.Error("Pedido do menu Iniciar.", e);
        }

        CloseRequested?.Invoke();
    }

    [RelayCommand] private void Play(StartGameCard card) => Leave(() => _ = card.Game is { Installed: { } game } ? StartActions.Open(game) : StartActions.Open(card.Game.App!));

    [RelayCommand] private void ToggleAll() => ShowsAll = !ShowsAll;

    [RelayCommand] private void OpenFolder(string name) => Leave(() => StartActions.OpenFolder(name));
    [RelayCommand] private void OpenSettings() => Leave(() => Shell.OpenTool("ms-settings:"));
    [RelayCommand] private void OpenAccount() => Leave(() => StartActions.OpenSettings("ms-settings:yourinfo"));
    public void Power(PowerChoice choice) => Leave(() => StartActions.Do(choice));

    [RelayCommand] private void OpenApp() => Leave(() => AppRequested?.Invoke(), here: true);

    /// <summary>Com a previsão do Windows, abre os widgets dele; sem ela, a escolha da cidade.</summary>
    [RelayCommand]
    private void OpenWeather()
    {
        if (_fromWindows) Leave(() => WindowsWeather.Open());
        else Leave(() => CityRequested?.Invoke(), here: true);
    }

    [RelayCommand]
    private void SolveCity()
    {
        if (_services.City.State == CitySearch.Denied) Leave(CityFinder.OpenWindowsSettings);
        else ChooseCity();
    }

    [RelayCommand] private void ChooseCity() => Leave(() => CityRequested?.Invoke(), here: true);

    [RelayCommand]
    private void Media(string command)
    {
        if (_media is not { } media || !Enum.TryParse<MediaCommand>(command, out var action)) return;
        _ = Task.Run(async () =>
        {
            media.Send(action);
            await Task.Delay(350); // Tempo para o aplicativo trocar de faixa.
            await _dispatcher.BeginInvoke(ReadMedia);
        });
    }

    partial void OnQueryChanged(string value)
    {
        if (!IsSearching)
        {
            _results = [];
            Selected = null;
            OnPropertyChanged(nameof(Rows));
            return;
        }

        _results = [.. _library.Items(StartCatalog.Search(_library.Apps, value))];
        if (!IsPicking) _results = [.. _results, .. StartCatalog.SearchPages(value).Select(p => new StartPage(p)), new StartFind(value.Trim())];
        Selected = _results.Count > 0 ? _results[0] : null;
        OnPropertyChanged(nameof(Rows));
    }

    partial void OnShowsAllChanged(bool value)
    {
        Selected = null;
        if (!value) IsPicking = false;
    }

    private void Fill()
    {
        var pins = _library.Pinned;
        var except = pins.Select(p => p.App.Id).ToList();
        var suggested = _library.Items(StartCatalog.Suggest(_library.Apps, _library.Launches, except, 4));
        // Trocar a lista por outra igual refaria todos os quadros na tela.
        if (!pins.SequenceEqual(Pins)) Pins = pins;
        if (!suggested.SequenceEqual(Suggestions)) Suggestions = suggested;
        EveryRow = [.. StartCatalog.Group(_library.Apps).SelectMany(g => _library.Items(g.Apps).Prepend<StartEntry>(new StartHeader(g.Letter)))];
        var everything = pins.Concat(suggested).Concat(_library.All).Distinct().ToList();
        if (!everything.SequenceEqual(Everything)) Everything = everything;
        var others = pins.Where(p => !StartGames.IsGame(p.App)).Take(9).ToList();
        if (!others.SequenceEqual(OtherApps)) OtherApps = others;
        FillPanel();
        OnPropertyChanged(nameof(Rows));
        if (_gamesRead) _ = ReadGamesAsync();
    }

    private void FillPanel()
    {
        if (Style != StartStyle.Panel) return;
        var games = Games.Select(g => StartCatalog.Normalize(g.Name)).ToHashSet();
        var keys = _services.Settings.Current.StartMenu.Games ?? [];
        var pins = Pins.Where(p => StartCatalog.Normalize(p.Name) is var name && name != "t9boost" && !games.Contains(name) && (_gamesListed || !(StartGames.IsGame(p.App) || StartOrder.Has(keys, p.App.Id)))).ToList();
        if (!pins.SequenceEqual(PanelPins)) PanelPins = pins;
    }

    private void Tick()
    {
        ShowTime();
        if (Style != StartStyle.Panel) return;
        ReadMedia();
        ReadWeather();
    }

    private void ShowTime()
    {
        var now = DateTime.Now;
        (Greeting, Time) = ($"{StartCatalog.Greeting(now)}, {UserName}", now.ToString("HH:mm", CultureInfo.InvariantCulture));
        var today = DateOnly.FromDateTime(now);
        if (today == _day) return;
        _day = today;
        Date = Capital(now.ToString("dddd, d 'de' MMMM", Format.Culture));
        ShowMonth(today);
    }

    private void ShowMonth(DateOnly day)
    {
        var first = new DateOnly(day.Year, day.Month, 1);
        _shownMonth = first;
        Month = Capital(first.ToString("MMMM yyyy", Format.Culture));
        var today = _day.Year == day.Year && _day.Month == day.Month ? _day.Day : -1;
        var name = Format.Culture.DateTimeFormat.GetAbbreviatedDayName(_day.DayOfWeek).TrimEnd('.').ToUpper(Format.Culture);
        Days = [.. StartCatalog.Month(first.Year, first.Month).Select(d => new StartDay(d == 0 ? "" : d.ToString(CultureInfo.InvariantCulture), d == today, d == today ? name : ""))];
    }

    /// <summary>As setas do calendário. Ao abrir de novo, ele volta ao mês de hoje.</summary>
    [RelayCommand]
    private void TurnMonth(string months)
    {
        if (_shownMonth.Year is > 1900 and < 2200) ShowMonth(_shownMonth.AddMonths(int.Parse(months, CultureInfo.InvariantCulture)));
    }

    private static string Capital(string text) => char.ToUpper(text[0], Format.Culture) + text[1..];

    private void OnPerformance(PerformanceState state) => _dispatcher.BeginInvoke(DispatcherPriority.Background, () => ShowUse(state.Sample));

    private void ShowUse(Core.Diagnostics.LiveSample sample)
    {
        (Cpu, CpuText) = (sample.CpuPercent ?? 0, Percent(sample.CpuPercent));
        (Memory, MemoryText) = (sample.Memory?.UsedPercent ?? 0, Percent(sample.Memory?.UsedPercent));
        (Gpu, GpuText) = (sample.GpuPercent ?? 0, Percent(sample.GpuPercent));
        (CpuHeat, GpuHeat) = (Heat(sample.CpuTemperature), Heat(sample.GpuTemperature));
        MemoryUse = sample.Memory is { } memory ? string.Create(Format.Culture, $"{memory.Used / 1073741824.0:0.0} GB") : "N/D";

        static string Percent(double? value) => value is { } v ? $"{v:0}%" : "N/D";
        static string Heat(double? value) => value is { } v ? $"{v:0} °C" : "N/D";
    }

    private async void ReadMedia()
    {
        if (_readingMedia) return;
        _readingMedia = true;
        try
        {
            var media = _media ??= new();
            var reading = await Task.Run(media.Read);
            HasSong = reading is not null;
            (Song, Artist) = reading is null ? ("Nada tocando", "Abra uma música para controlar aqui") : (reading.Title.Length > 0 ? reading.Title : "Sem título", reading.Artist);
            IsPlaying = reading?.IsPlaying == true;
            HasProgress = reading is { Position: not null, Duration.Ticks: > 0 };
            SongProgress = HasProgress ? 100.0 * reading!.Position!.Value.Ticks / reading.Duration!.Value.Ticks : 0;
            if (ReferenceEquals(_cover, reading?.Cover)) return;
            _cover = reading?.Cover;
            await ShowCoverAsync(_cover);
        }
        catch (Exception e)
        {
            LocalLog.Error("Música no menu Iniciar.", e);
        }
        finally
        {
            _readingMedia = false;
        }
    }

    private async void ReadWeather()
    {
        if (DateTime.UtcNow - _weatherAt < WeatherPace) return;
        await ReadWeatherAsync();
    }

    /// <summary>
    /// A temperatura é a mesma da barra do Windows; sem ela, a da cidade. As próximas horas a barra não informa: vêm da cidade reconhecida pelo
    /// Windows ou escolhida pelo usuário.
    /// </summary>
    private async Task ReadWeatherAsync()
    {
        if (_readingWeather || HoldsWeather) return;
        (_readingWeather, _weatherAt) = (true, DateTime.UtcNow);
        try
        {
            var (shown, alert) = await Task.Run(WindowsWeather.Read);
            _fromWindows = shown is not null;
            _services.City.Retry();
            var city = _services.Settings.Current.Desktop.City;
            if (shown is not null) Show(shown, null, city, alert); // A consulta da cidade pode demorar.
            Show(shown, city is null ? null : await _services.Widgets.Weather.GetAsync(city, WeatherValidity, _stop.Token), city, alert);
        }
        catch (OperationCanceledException)
        {
            // Encerramento.
        }
        finally
        {
            _readingWeather = false;
        }
    }

    /// <summary>A cidade apareceu com o menu aberto: as horas entram na hora.</summary>
    private void OnCity()
    {
        if (_open) _ = ReadWeatherAsync();
        else _weatherAt = default;
    }

    /// <summary>Usado só pelo autoteste, para fotografar um céu que a máquina de testes não tem.</summary>
    internal bool HoldsWeather { get; set; }

    internal void Show(TaskbarWeather? shown, WeatherReport? report, WeatherCity? city, string? alert)
    {
        (CityHint, CityAction) = _services.City.State switch
        {
            CitySearch.Looking => ("Reconhecendo a sua cidade...", ""),
            CitySearch.Denied => ("Ligue a localização do Windows e a sua cidade aparece sozinha.", "Ligar localização"),
            _ => ("Diga qual é a sua cidade para ver as próximas horas.", "Escolher cidade"),
        };
        (HasWeather, NeedsCity, City) = (shown is not null || report is not null, city is null, city?.Name ?? (shown is null ? "Previsão do tempo" : "Agora"));
        var now = report is null ? default : OpenMeteo.Describe(report.Code);
        Weather = shown?.Temperature ?? (report is null ? "" : $"{report.Temperature:0}°");
        Condition = shown is { Condition.Length: > 0 } ? shown.Condition : report is null ? city is null || shown is not null ? "" : "Sem previsão agora" : now.Text;
        HasSky = shown?.Sky is not null || report is not null;
        (Sky, IsDay) = (shown?.Sky ?? now.Sky, shown?.IsDay ?? report?.IsDay ?? DateTime.Now.Hour is >= 6 and < 18);
        if (report is null && city is not null && shown is not null && Hours.Count > 0) return; // As horas lidas antes continuam até a resposta nova.
        var utc = DateTime.UtcNow;
        Range = report is { Days: [var today, ..] } ? $"Máx. {today.Maximum:0}°  Mín. {today.Minimum:0}°" : "";
        var notice = alert is not null ? new(alert, true) : report is null ? null : WeatherOutlook.Notice(report, utc);
        (Notice, IsAlert) = (notice?.Text ?? "", notice?.IsAlert == true);
        IReadOnlyList<StartHour> hours = report is null ? [] : [.. WeatherOutlook.Next(report, utc, HoursShown).Select(h => new StartHour($"{h.Hour}h", OpenMeteo.Describe(h.Code).Sky, h.IsDay, $"{h.Temperature:0}°", h.RainChance is { } rain ? $"{rain}%" : ""))];
        if (!hours.SequenceEqual(Hours)) Hours = hours;
    }

    /// <summary>A coluna do Painel, só com o que o usuário escolheu.</summary>
    private async Task ReadPanelGamesAsync()
    {
        _gamesRead = true;
        _installed = await _services.DetectGamesAsync();
        var games = GameKeys.Select(k => StartGames.Find(k, _installed, _library.Apps)).OfType<StartGame>().DistinctBy(g => StartCatalog.Normalize(g.Name)).ToList();
        (_gamesListed, HasNoGames) = (true, games.Count == 0);
        if (!games.SequenceEqual(Games.Select(g => g.Game)))
        {
            var known = Games;
            var cards = games.Select(g => known.FirstOrDefault(c => c.Game == g) ?? new StartGameCard(g, false)).ToList();
            Games = cards;
            FillPanel();
            await Task.WhenAll(cards.Except(known).Select(DressAsync));
            return;
        }

        FillPanel();
    }

    private async Task ReadGamesAsync()
    {
        if (Style == StartStyle.Panel)
        {
            await ReadPanelGamesAsync();
            return;
        }

        _gamesRead = true;
        var installed = await _services.DetectGamesAsync();
        var (apps, opened) = (_library.Apps, _library.Launches);
        var games = await Task.Run(() =>
        {
            var launches = opened.GroupBy(l => l.Target, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Max(l => l.LastUtc), StringComparer.OrdinalIgnoreCase);
            var sessions = _services.Sessions.Recent(50).GroupBy(s => s.Game).ToDictionary(g => g.Key, g => g.Max(s => s.StartedUtc), StringComparer.OrdinalIgnoreCase);
            return StartGames.Build(installed, apps, g => new[] { sessions.TryGetValue(g.Name, out var played) ? played : (DateTime?)null, Opened(g, launches) }.Max());
        });
        HasNoGames = games.Count == 0;
        if (games.SequenceEqual(Games.Select(g => g.Game))) return;
        var cards = games.Select((g, i) => new StartGameCard(g, i == 0)).ToList();
        Games = cards;
        await Task.WhenAll(cards.Select(DressAsync));

        // O registro da Steam vale para jogos abertos por ela; o do Windows, para os abertos por atalho ou pelo próprio executável.
        static DateTime? Opened(StartGame game, Dictionary<string, DateTime> launches) => game switch
        {
            { Installed: { } installed } => launches.Where(l => PathGuard.IsInside(l.Key, installed.Directory)).Select(l => (DateTime?)l.Value).Append(GameLibrary.LastPlayed(installed)).Max(),
            { App: { } app } => new[] { app.Id, app.Target ?? "" }.Select(k => launches.TryGetValue(k, out var at) ? at : (DateTime?)null).Max(),
            _ => null,
        };
    }

    private static BitmapSource GlowOf(BitmapSource icon)
    {
        var plain = new FormatConvertedBitmap(icon, PixelFormats.Pbgra32, null, 0);
        var pixels = new byte[plain.PixelWidth * plain.PixelHeight * 4];
        plain.CopyPixels(pixels, plain.PixelWidth * 4, 0);
        var glow = BitmapSource.Create(IconPixels.GlowSize, IconPixels.GlowSize, 96, 96, PixelFormats.Pbgra32, null, IconPixels.Glow(pixels, plain.PixelWidth, plain.PixelHeight), IconPixels.GlowSize * 4);
        glow.Freeze();
        return glow;
    }

    private async Task DressAsync(StartGameCard card)
    {
        var chosen = _library.IconOf(KeysOf(card));
        var picture = card.Game.App is { } app ? await _library.PictureAsync(app, 256) : await Task.Run(() => GameArt.IconSource(card.Game.Installed!)) is { } source ? await _library.PictureAsync(source, 256) : null;
        var (red, green, blue) = StartGames.ColorOf(picture is null ? [] : picture.Pixels);
        var fill = new LinearGradientBrush(Color.FromRgb(red, green, blue), Color.FromRgb((byte)(red * 0.45), (byte)(green * 0.45), (byte)(blue * 0.45)), 90);
        fill.Freeze();
        (card.Icon, card.Fill) = (chosen ?? StartLibrary.ToImage(picture), fill);
        if (Style == StartStyle.Panel) card.Glow = card.Icon is BitmapSource { IsFrozen: true } icon ? await Task.Run(() => GlowOf(icon)) : null;
        if (card.Game.Installed is { } game && await Task.Run(() => GameArt.Cover(game)) is { } cover) card.Cover = await Task.Run(() => Open(cover));
    }

    private static BitmapImage? Open(string file)
    {
        try
        {
            using var stream = File.OpenRead(file);
            return Decode(stream, 420);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Pincel pronto: cantos arredondados sem recortar a imagem a cada quadro.</summary>
    /// <summary>No formato em que o programa entregou: a miniatura de um vídeo fica na horizontal, com a largura do texto.</summary>
    internal async Task ShowCoverAsync(byte[]? bytes)
    {
        _coverShown = bytes;
        var picture = bytes is null ? null : await Task.Run(() => Decode(new MemoryStream(bytes), 480) is { } whole ? WithoutBars(whole) : null);
        if (!ReferenceEquals(bytes, _coverShown)) return; // Outra música começou enquanto esta abria.
        var (width, height) = CoverShape.Fit(picture?.PixelWidth ?? 0, picture?.PixelHeight ?? 0, WidestCover, TallestCover);
        (CoverSize, SongCover) = (new(width, height), picture is null ? null : Fill(picture));
    }

    private static BitmapSource WithoutBars(BitmapSource image)
    {
        var plain = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        var pixels = new byte[plain.PixelWidth * plain.PixelHeight * 4];
        plain.CopyPixels(pixels, plain.PixelWidth * 4, 0);
        var (top, height) = CoverShape.Visible(pixels, plain.PixelWidth, plain.PixelHeight);
        if (height == plain.PixelHeight) return image;
        var cut = new CroppedBitmap(image, new Int32Rect(0, top, image.PixelWidth, height));
        cut.Freeze();
        return cut;
    }

    private async Task ShowUserAsync()
    {
        if (await Task.Run(() => StartActions.UserPicture() is { } file ? Open(file) : null) is { } picture) UserPicture = Fill(picture);
    }

    internal static ImageBrush Fill(ImageSource image)
    {
        var brush = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
        brush.Freeze();
        return brush;
    }

    private static BitmapImage? Decode(Stream stream, int width)
    {
        try
        {
            var picture = new BitmapImage();
            picture.BeginInit();
            (picture.CacheOption, picture.DecodePixelWidth, picture.StreamSource) = (BitmapCacheOption.OnLoad, width, stream);
            picture.EndInit();
            picture.Freeze();
            return picture;
        }
        catch (Exception e) when (e is NotSupportedException or FileFormatException or IOException or System.Runtime.InteropServices.COMException or ArgumentException or OverflowException)
        {
            return null; // Formato que o Windows não abre: fica o ícone.
        }
    }
}

internal static class ListPosition
{
    public static int IndexOf(this IReadOnlyList<StartEntry> list, StartEntry entry)
    {
        for (var i = 0; i < list.Count; i++) if (ReferenceEquals(list[i], entry)) return i;
        return -1;
    }
}
