using System.Globalization;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using T9Boost.App.Services;
using T9Boost.Core.Common;
using T9Boost.Core.Games;
using T9Boost.Core.StartMenu;
using T9Boost.Core.Widgets;
using T9Boost.Windows;
using T9Boost.Windows.Desktop;
using T9Boost.Windows.StartMenu;

namespace T9Boost.App.StartMenu;

public sealed record StartDay(string Text, bool IsToday);

/// <summary>Cartão do estilo Jogos. A capa e o ícone chegam depois, dos arquivos que já estão no computador.</summary>
public sealed partial class StartGameCard(StartGame game, bool first) : ObservableObject
{
    public StartGame Game { get; } = game;
    public string Name => Game.Name;

    /// <summary>O jogado por último recebe o botão em destaque.</summary>
    public bool IsFirst { get; } = first;

    [ObservableProperty] private ImageSource? _cover;
    [ObservableProperty] private ImageSource? _icon;
    [ObservableProperty] private Brush? _fill;
}

/// <summary>O que os menus mostram. As leituras de hora, clima, música e uso do computador só acontecem com o menu aberto.</summary>
public sealed partial class StartMenuModel : ObservableObject, IDisposable
{
    private static readonly TimeSpan WeatherValidity = TimeSpan.FromMinutes(30);
    private readonly AppServices _services;
    private readonly StartLibrary _library;
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly DispatcherTimer _clock = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
    private readonly CancellationTokenSource _stop = new();
    private MediaSession? _media;
    private byte[]? _cover;
    private DateOnly _day;
    private bool _open, _readingMedia, _readingWeather, _gamesRead;

    public StartMenuModel(AppServices services, StartLibrary library, StartStyle style)
    {
        (_services, _library, Style) = (services, library, style);
        UserName = StartActions.UserName();
        library.Changed += Fill;
        _clock.Tick += (_, _) => Tick();
        Fill();
        ShowTime();
    }

    public StartStyle Style { get; }

    /// <summary>Some da tela na hora, ainda com o foco: só quem está na frente pode dar a frente ao programa que vai abrir.</summary>
    public event Action? Leaving;

    public event Action? CloseRequested;

    /// <summary>Abre os ajustes da previsão do tempo.</summary>
    public event Action? CityRequested;

    public string UserName { get; }
    public string Initial => UserName.Length > 0 ? UserName[..1].ToUpper(Format.Culture) : "?";

    [ObservableProperty] private IReadOnlyList<StartItem> _pins = [];
    [ObservableProperty] private IReadOnlyList<StartItem> _suggestions = [];
    [ObservableProperty] private IReadOnlyList<StartEntry> _everyRow = [];
    [ObservableProperty] private IReadOnlyList<StartItem> _everything = [];
    [ObservableProperty] private IReadOnlyList<StartItem> _otherApps = [];
    [ObservableProperty] private IReadOnlyList<StartGameCard> _games = [];
    [ObservableProperty] private bool _hasNoGames;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(Rows)), NotifyPropertyChangedFor(nameof(IsHome)), NotifyPropertyChangedFor(nameof(IsSearching)), NotifyPropertyChangedFor(nameof(IsListing)), NotifyPropertyChangedFor(nameof(ListText))]
    private string _query = "";

    [ObservableProperty, NotifyPropertyChangedFor(nameof(Rows)), NotifyPropertyChangedFor(nameof(IsHome)), NotifyPropertyChangedFor(nameof(IsListing)), NotifyPropertyChangedFor(nameof(AllText))]
    private bool _showsAll;

    private IReadOnlyList<StartEntry> _results = [];
    private StartEntry? _selected;

    public bool IsSearching => Query.Trim().Length > 0;
    public bool IsHome => !IsSearching && !ShowsAll;
    public bool IsListing => !IsHome;
    public string ListText => IsSearching ? "Resultados" : "Todos os apps";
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
    [ObservableProperty] private WeatherSky _sky;
    [ObservableProperty] private bool _isDay = true;
    [ObservableProperty] private bool _hasWeather;
    [ObservableProperty] private string _song = "Nada tocando";
    [ObservableProperty] private string _artist = "Abra uma música para controlar aqui";
    [ObservableProperty] private Brush? _songCover;
    [ObservableProperty] private double _songProgress;
    [ObservableProperty] private bool _hasProgress;
    [ObservableProperty] private bool _hasSong;
    [ObservableProperty] private bool _isPlaying;
    [ObservableProperty] private double _cpu;
    [ObservableProperty] private double _memory;
    [ObservableProperty] private string _cpuText = "";
    [ObservableProperty] private string _memoryText = "";

    /// <summary>Volta ao começo e liga as leituras que o estilo mostra.</summary>
    public void Open()
    {
        _open = true;
        (Query, ShowsAll) = ("", false);
        ShowTime();
        _ = _library.RefreshAsync();
        _clock.Start();
        if (Style == StartStyle.Games) _ = ReadGamesAsync();
        if (Style != StartStyle.Panel) return;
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
        if (_media is { } media) _ = Task.Run(media.Dispose);
    }

    /// <summary>Lê uma vez tudo o que o estilo mostra, para a amostra da página.</summary>
    internal async Task PrepareAsync()
    {
        await Task.WhenAll(Pins.Concat(Suggestions).Concat(Style is StartStyle.FullScreen ? Everything.Take(35) : []).Concat(Style is StartStyle.Columns ? _library.All.Take(12) : []).Distinct().Select(i => i.LoadAsync()));
        if (Style == StartStyle.Games) await ReadGamesAsync();
        if (Style != StartStyle.Panel) return;
        ReadWeather();
        if (_services.Performance.Latest?.Sample is { } sample) ShowUse(sample);
        else (Cpu, Memory, CpuText, MemoryText) = (0, 0, "—", "—");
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
    public void Pin(StartItem item) => _library.Pin(item);
    public void Unpin(StartItem item) => _library.Unpin(item);
    public void PinFirst(StartItem item) => _library.PinFirst(item);

    [RelayCommand]
    private void Launch(StartEntry? entry)
    {
        if (entry is null or StartHeader) return;
        Leave(() => _ = entry switch
        {
            StartItem item => StartActions.Open(item.App), StartPage page => StartActions.OpenSettings(page.Address), StartFind find => StartActions.FindFiles(find.Text), _ => false,
        });
    }

    public void Leave(Action open)
    {
        Leaving?.Invoke();
        open();
        CloseRequested?.Invoke();
    }

    [RelayCommand] private void Play(StartGameCard card) => Leave(() => _ = card.Game is { Installed: { } game } ? StartActions.Open(game) : StartActions.Open(card.Game.App!));

    [RelayCommand] private void ToggleAll() => ShowsAll = !ShowsAll;

    [RelayCommand] private void OpenFolder(string name) => Leave(() => StartActions.OpenFolder(name));
    [RelayCommand] private void OpenSettings() => Leave(() => Shell.OpenTool("ms-settings:"));
    [RelayCommand] private void OpenAccount() => Leave(() => StartActions.OpenSettings("ms-settings:yourinfo"));
    public void Power(PowerChoice choice) => Leave(() => StartActions.Do(choice));

    [RelayCommand] private void ChooseCity() => Leave(() => CityRequested?.Invoke());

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

        _results = [.. _library.Items(StartCatalog.Search(_library.Apps, value)), .. StartCatalog.SearchPages(value).Select(p => new StartPage(p)), new StartFind(value.Trim())];
        Selected = _results[0];
        OnPropertyChanged(nameof(Rows));
    }

    partial void OnShowsAllChanged(bool value) => Selected = null;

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
        OnPropertyChanged(nameof(Rows));
        if (_gamesRead) _ = ReadGamesAsync();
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
        Month = Capital(now.ToString("MMMM yyyy", Format.Culture));
        Days = [.. StartCatalog.Month(now.Year, now.Month).Select(d => new StartDay(d == 0 ? "" : d.ToString(CultureInfo.InvariantCulture), d == now.Day))];

        static string Capital(string text) => char.ToUpper(text[0], Format.Culture) + text[1..];
    }

    private void OnPerformance(PerformanceState state) => _dispatcher.BeginInvoke(DispatcherPriority.Background, () => ShowUse(state.Sample));

    private void ShowUse(Core.Diagnostics.LiveSample sample)
    {
        (Cpu, CpuText) = (sample.CpuPercent ?? 0, Percent(sample.CpuPercent));
        (Memory, MemoryText) = (sample.Memory?.UsedPercent ?? 0, Percent(sample.Memory?.UsedPercent));

        static string Percent(double? value) => value is { } v ? $"{v:0}%" : "N/D";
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
            SongCover = _cover is not null && Decode(new MemoryStream(_cover), 240) is { } cover ? Fill(cover) : null;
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
        if (_readingWeather) return;
        _readingWeather = true;
        try
        {
            if (_services.Settings.Current.Desktop.City is not { } city)
            {
                (HasWeather, Weather, City) = (false, "Previsão do tempo", "Clique para escolher a cidade");
                return;
            }

            City = city.Name;
            if (await _services.Widgets.Weather.GetAsync(city, WeatherValidity, _stop.Token) is not { } report)
            {
                (HasWeather, Weather) = (false, "Sem previsão agora");
                return;
            }

            (HasWeather, Weather, Sky, IsDay) = (true, $"{report.Temperature:0}°", OpenMeteo.Describe(report.Code).Sky, report.IsDay);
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

    private async Task ReadGamesAsync()
    {
        _gamesRead = true;
        var installed = await _services.DetectGamesAsync();
        var launches = _library.Launches.GroupBy(l => l.Target, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Max(l => l.LastUtc), StringComparer.OrdinalIgnoreCase);
        var sessions = _services.Sessions.Recent(50).GroupBy(s => s.Game).ToDictionary(g => g.Key, g => g.Max(s => s.StartedUtc), StringComparer.OrdinalIgnoreCase);
        var games = StartGames.Build(installed, _library.Apps, LastPlayed);
        HasNoGames = games.Count == 0;
        if (games.SequenceEqual(Games.Select(g => g.Game))) return;
        var cards = games.Select((g, i) => new StartGameCard(g, i == 0)).ToList();
        Games = cards;
        await Task.WhenAll(cards.Select(DressAsync));

        DateTime? LastPlayed(StartGame game)
        {
            DateTime? at = sessions.TryGetValue(game.Name, out var played) ? played : null;
            if (game.App is not { } app) return at;
            foreach (var key in new[] { app.Id, app.Target ?? "" }) if (launches.TryGetValue(key, out var opened) && !(at > opened)) at = opened;
            return at;
        }
    }

    private async Task DressAsync(StartGameCard card)
    {
        var source = card.Game.App?.Id ?? await Task.Run(() => GameArt.Executable(card.Game.Installed!));
        var picture = source is null ? null : await _library.PictureAsync(source, 256);
        var (red, green, blue) = StartGames.ColorOf(picture is null ? [] : picture.Pixels);
        var fill = new LinearGradientBrush(Color.FromRgb(red, green, blue), Color.FromRgb((byte)(red * 0.45), (byte)(green * 0.45), (byte)(blue * 0.45)), 90);
        fill.Freeze();
        (card.Icon, card.Fill) = (StartLibrary.ToImage(picture), fill);
        if (card.Game.Installed is { } game && await Task.Run(() => GameArt.Cover(game)) is { } cover) card.Cover = await Task.Run(() => Open(cover));

        static BitmapImage? Open(string file)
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
    }

    /// <summary>Pincel pronto: cantos arredondados sem recortar a imagem a cada quadro.</summary>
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
