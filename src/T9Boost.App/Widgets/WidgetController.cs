using System.IO;
using System.Windows.Threading;
using Microsoft.Win32;
using T9Boost.App.Services;
using T9Boost.Core.Common;
using T9Boost.Core.Performance;
using T9Boost.Core.Persistence;
using T9Boost.Core.Widgets;
using T9Boost.Windows;
using T9Boost.Windows.Desktop;

namespace T9Boost.App.Widgets;

/// <summary>
/// Abre, atualiza e fecha os widgets. Um único relógio de baixa frequência serve a todos, os sensores são os do monitoramento que já
/// existe, e nada é lido para um widget desligado, coberto por outra janela, com a tela bloqueada ou oculto durante um jogo.
/// </summary>
public sealed class WidgetController : IDisposable
{
    private static readonly TimeSpan FirstRecheck = TimeSpan.FromMilliseconds(300), LastRecheck = TimeSpan.FromMilliseconds(900);
    private readonly AppServices _services;
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly WidgetStartGuard _guard;
    private readonly WidgetActions _actions;
    private readonly Dictionary<WidgetKind, WidgetWindow> _windows = [];
    private readonly DispatcherTimer _beat = new(DispatcherPriority.Background), _minute = new(DispatcherPriority.Background), _settled = new() { Interval = TimeSpan.FromSeconds(10) }, _recheck = new(DispatcherPriority.Background);
    private readonly CancellationTokenSource _stop = new();
    private HashSet<WidgetKind> _visible = [];
    private ForegroundWatch? _foreground;
    private NetworkSpeed? _network;
    private MediaSession? _media;
    private DateTime _nextMedia, _nextStorage, _nextWallpaper, _nextWeather;
    private bool _readingMedia, _readingWeather, _locked, _started, _arrangePending;
    private int _rechecks;

    public WidgetController(AppServices services)
    {
        _services = services;
        _guard = new(Path.Combine(services.Paths.DataDirectory, "widgets.abrindo"));
        Weather = new(services.Paths);
        Notes = new(services.Paths);
        _actions = new(() => OpenSettings(WidgetKind.Weather), () => services.CpuTemperatureRequested?.Invoke(), Send, Notes.Read, Notes.Write);
        _beat.Tick += (_, _) => Beat();
        _minute.Tick += (_, _) => Tick();
        _settled.Tick += (_, _) => Settle();
        _recheck.Tick += (_, _) =>
        {
            if (_rechecks-- > 0) _recheck.Interval = LastRecheck;
            else _recheck.Stop();
            FollowDesktop();
        };
    }

    /// <summary>A preferência ou as janelas mudaram; a página aberta lê de novo.</summary>
    public event Action? Changed;

    /// <summary>Pedido, feito em um widget, para abrir os ajustes dele.</summary>
    public event Action<WidgetKind>? SettingsRequested;

    public WeatherService Weather { get; }
    public NotesStore Notes { get; }
    public DesktopSettings Options => _services.Settings.Current.Desktop;
    public bool IsOpen => _windows.Count > 0;
    internal PlacementSettings Placement => _services.Settings.Current.Placement;

    /// <summary>Ligados, mas ocultos porque há um jogo aberto.</summary>
    public bool IsHeldByGame => Options is { Enabled: true, HideInGames: true } && _services.Guard.RunningGame is not null;

    internal WidgetFeed Feed { get; } = new();

    /// <summary>Só o autoteste usa: segura as leituras para fotografar os widgets com dados de exemplo.</summary>
    internal bool IsFrozen { get; set; }
    internal WallpaperGlass Glass { get; } = new();
    internal IReadOnlyDictionary<WidgetKind, WidgetWindow> Windows => _windows;
    internal IReadOnlySet<WidgetKind> Visible => _visible;

    public static string NameOf(WidgetKind kind) => kind switch
    {
        WidgetKind.Clock => "Relógio", WidgetKind.Weekday => "Dia da semana", WidgetKind.Date => "Data", WidgetKind.Calendar => "Calendário", WidgetKind.Weather => "Previsão do tempo", WidgetKind.Notes => "Anotações",
        WidgetKind.Cpu => "Uso da CPU", WidgetKind.CpuTemperature => "Temperatura do processador", WidgetKind.Memory => "Memória RAM", WidgetKind.Gpu => "Placa de vídeo", WidgetKind.Storage => "Armazenamento",
        WidgetKind.Network => "Velocidade da internet", WidgetKind.Fans => "Ventoinhas", _ => "Música em reprodução",
    };

    /// <summary>Na abertura do T9Boost. Devolve um aviso quando os widgets foram desligados por segurança.</summary>
    public string? Start()
    {
        _started = true;
        _services.Settings.Changed += OnSettings;
        _services.Guard.Changed += OnGame;
        if (!Options.Enabled) return null;
        if (!_guard.Begin())
        {
            _services.Settings.Update(s => s with { Desktop = s.Desktop with { Enabled = false } });
            return "Os widgets foram desligados porque o T9Boost fechou duas vezes ao abri-los. Ligue de novo em Aparência quando quiser.";
        }

        _settled.Start();
        Apply();
        return null;
    }

    public void SetEnabled(bool enabled)
    {
        if (Options.Enabled == enabled) return;
        if (enabled && _started && !IsHeldByGame)
        {
            _guard.Begin();
            _settled.Start();
        }

        _services.Settings.Update(s => s with { Desktop = s.Desktop with { Enabled = enabled } });
    }

    public void Save(Func<DesktopSettings, DesktopSettings> change) => _services.Settings.Update(s => s with { Desktop = change(s.Desktop) });
    public void Save(WidgetKind kind, Func<WidgetSettings, WidgetSettings> change) => Save(d => d.With(kind, change));

    public void OpenSettings(WidgetKind kind) => SettingsRequested?.Invoke(kind);

    /// <summary>Distribui os widgets ligados no monitor principal, sem sobrepor.</summary>
    public void Arrange()
    {
        if (_windows.Count == 0) return;
        var screen = OverlayPlacement.Choose(Screens.All(), "");
        foreach (var window in _windows.Values) window.UpdateLayout();
        var sizes = _windows.Values.Select(w => new WidgetSize(w.Kind, w.Bounds.Width, w.Bounds.Height)).ToList();
        var spots = WidgetPlacement.Arrange(sizes, screen.Right - screen.Left, screen.Bottom - screen.Top, screen.Scale);
        Save(d => sizes.Aggregate(d, (now, s) => now.With(s.Kind, w => Pin(w with { Monitor = "" }, screen, spots[s.Kind], s.Width, s.Height))) with { Arranged = true });
    }

    /// <summary>O lugar é escolhido fora da barra de tarefas, mas guardado em proporção da área em uso.</summary>
    private WidgetSettings Pin(WidgetSettings look, ScreenArea work, WidgetSpot spot, int width, int height)
    {
        var area = OverlayPlacement.Choose(Screens.For(Placement), work.Id);
        return WidgetPlacement.Pin(look, area, spot.X + work.Left - area.Left, spot.Y + work.Top - area.Top, width, height);
    }

    public void Dispose()
    {
        _stop.Cancel();
        if (_started)
        {
            _services.Settings.Changed -= OnSettings;
            _services.Guard.Changed -= OnGame;
        }

        if (_settled.IsEnabled) Settle(); // Encerramento normal não conta como falha.
        CloseAll();
        Weather.Dispose();
    }

    internal void OnDisplayChanged() => _dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
    {
        Glass.Clear();
        foreach (var window in _windows.Values) window.Place();
    });

    private void OnSettings(AppSettings settings) => _dispatcher.BeginInvoke(Apply);
    private void OnGame(string? game) => _dispatcher.BeginInvoke(Apply);

    private void Settle()
    {
        _settled.Stop();
        _guard.Settle();
    }

    private bool IsLowPower => Options.LowPower || _services.Guard.RunningGame is not null;

    private void Apply()
    {
        if (_stop.IsCancellationRequested) return;
        var options = Options;
        var wanted = options.Enabled && !IsHeldByGame ? Enum.GetValues<WidgetKind>().Where(k => options.Of(k).Enabled).ToHashSet() : [];
        foreach (var kind in _windows.Keys.Where(k => !wanted.Contains(k)).ToList())
        {
            _windows.Remove(kind, out var window);
            window!.Close();
        }

        if (wanted.Count == 0)
        {
            CloseAll();
            Changed?.Invoke();
            return;
        }

        if (Feed.City != options.City) (Feed.City, Feed.Weather, Feed.WeatherFailed, _nextWeather) = (options.City, null, false, default);
        foreach (var (kind, window) in _windows) window.Apply(options.Of(kind));
        var added = wanted.Where(k => !_windows.ContainsKey(k)).ToList();
        foreach (var kind in added)
        {
            var window = new WidgetWindow(kind, options.Of(kind), this, _actions);
            _windows[kind] = window;
            window.Show();
        }

        if (_foreground is null)
        {
            _foreground = new(() => _dispatcher.BeginInvoke(DispatcherPriority.Background, OnForeground));
            SystemEvents.SessionSwitch += OnSession;
            Tick();
        }

        _beat.Interval = WidgetPace.Sensors(IsLowPower);
        _beat.Start();
        if (added.Count > 0) _dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => PlaceNew(added));
        Beat();
        Changed?.Invoke();
    }

    /// <summary>Na primeira vez, distribui todos. Depois, o recém-ligado que ainda não tem lugar vai para um espaço livre.</summary>
    private void PlaceNew(List<WidgetKind> added)
    {
        if (!Options.Arranged)
        {
            if (_arrangePending) return;
            _arrangePending = true;
            // Depois da primeira leitura, com o tamanho definitivo de cada um.
            _dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
            {
                _arrangePending = false;
                Arrange();
            });
            return;
        }

        foreach (var kind in added.Where(k => Options.Of(k) is { X: 0, Y: 0, Monitor: "" }))
        {
            if (!_windows.TryGetValue(kind, out var window)) continue;
            window.UpdateLayout();
            var screen = OverlayPlacement.Choose(Screens.All(), "");
            var size = window.Bounds;
            var taken = _windows.Values.Where(w => w != window).Select(w => w.Bounds).Select(b => (b.Left - screen.Left, b.Top - screen.Top, b.Width, b.Height)).ToList();
            var spot = WidgetPlacement.FindFree(taken, size.Width, size.Height, screen.Right - screen.Left, screen.Bottom - screen.Top, screen.Scale);
            Save(kind, w => Pin(w, screen, spot, size.Width, size.Height));
        }
    }

    private void CloseAll()
    {
        _beat.Stop();
        _minute.Stop();
        _recheck.Stop();
        foreach (var window in _windows.Values.ToList()) window.Close();
        _windows.Clear();
        _visible = [];
        Listen(false);
        if (_foreground is not null)
        {
            _foreground.Dispose();
            _foreground = null;
            SystemEvents.SessionSwitch -= OnSession;
        }

        _network?.Dispose();
        _network = null;
        var media = _media;
        _media = null;
        if (media is not null) _ = Task.Run(media.Dispose);
        Glass.Clear();
    }

    /// <summary>Confere o que está à vista e lê só o que esses widgets mostram, cada informação no próprio ritmo.</summary>
    private void Beat()
    {
        if (_windows.Count == 0 || IsFrozen) return;
        var before = _visible;
        _visible = FindVisible();
        Listen(_visible.Any(WidgetPace.UsesSensors));
        if (_visible.Count == 0) return;
        var now = DateTime.UtcNow;
        Feed.Now = DateTime.Now;
        Feed.NeedsCpuSensor = _services.CpuSensor.State is CpuSensorState.Off or CpuSensorState.Declined;
        if (_visible.Contains(WidgetKind.Network))
        {
            _network ??= new();
            (Feed.Network, Feed.HasNetwork) = (_network.Read(), _network.IsConnected);
        }

        if (_visible.Contains(WidgetKind.Storage) && now >= _nextStorage)
        {
            _nextStorage = now + WidgetPace.Storage;
            _ = ReadAsync(HardwareProbe.Volumes, volumes => Feed.Volumes = volumes, WidgetKind.Storage);
        }

        if (_visible.Contains(WidgetKind.Media) && now >= _nextMedia && !_readingMedia) ReadMedia(now);
        if (_visible.Contains(WidgetKind.Weather) && Feed.City is not null && now >= _nextWeather && !_readingWeather) ReadWeather(now);
        if (now >= _nextWallpaper)
        {
            _nextWallpaper = now + WidgetPace.Storage;
            if (Glass.Refresh()) foreach (var window in _windows.Values) window.Place();
        }

        // Os de sensores são atualizados quando a leitura chega; aqui, os demais e os que acabaram de aparecer.
        foreach (var kind in _visible.Where(k => !WidgetPace.UsesSensors(k) || !before.Contains(k))) _windows[kind].Update(Feed);
    }

    private void Tick()
    {
        Feed.Now = DateTime.Now;
        foreach (var window in _windows.Values.Where(w => w.Kind is WidgetKind.Clock or WidgetKind.Weekday or WidgetKind.Date or WidgetKind.Calendar)) window.Update(Feed);
        _minute.Interval = WidgetPace.UntilNextMinute(DateTime.Now);
        _minute.Start();
    }

    private HashSet<WidgetKind> FindVisible()
    {
        if (_locked) return [];
        var covered = DesktopProbe.Covered([.. _windows.Values.Select(w => (w.Handle, w.Bounds.Left, w.Bounds.Top, w.Bounds.Right, w.Bounds.Bottom))]);
        return [.. _windows.Values.Where(w => !covered.Contains(w.Handle)).Select(w => w.Kind)];
    }

    private bool _listening;

    private void Listen(bool wanted)
    {
        _services.Performance.SetPace(this, wanted ? WidgetPace.Sensors(IsLowPower) : null);
        if (wanted == _listening) return;
        _listening = wanted;
        if (wanted) _services.Performance.Updated += OnPerformance;
        else _services.Performance.Updated -= OnPerformance;
    }

    private void OnPerformance(PerformanceState state) => _dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
    {
        if (IsFrozen) return;
        (Feed.Performance, Feed.Cooling) = (state, _services.FanBoost.Status);
        foreach (var kind in _visible.Where(WidgetPace.UsesSensors))
            if (_windows.TryGetValue(kind, out var window)) window.Update(Feed);
    });

    private void ReadMedia(DateTime now)
    {
        _nextMedia = now + WidgetPace.Media(IsLowPower);
        _readingMedia = true;
        var media = _media ??= new();
        _ = ReadAsync(media.Read, reading => Feed.Media = reading, WidgetKind.Media, () => _readingMedia = false);
    }

    private void Send(MediaCommand command)
    {
        if (_media is not { } media) return;
        _ = Task.Run(async () =>
        {
            media.Send(command);
            await Task.Delay(400); // Tempo para o aplicativo trocar de faixa.
            await _dispatcher.BeginInvoke(() =>
            {
                _nextMedia = default;
                Beat();
            });
        });
    }

    private async void ReadWeather(DateTime now)
    {
        _readingWeather = true;
        try
        {
            var city = Feed.City!;
            var report = await Weather.GetAsync(city, WidgetPace.Weather(IsLowPower), _stop.Token);
            if (Feed.City != city) return;
            // Sem resposta, o próprio serviço limita as novas tentativas.
            _nextWeather = now + TimeSpan.FromMinutes(1);
            (Feed.Weather, Feed.WeatherFailed) = (report, Weather.HasFailed);
            if (_windows.TryGetValue(WidgetKind.Weather, out var window)) window.Update(Feed);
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

    private async Task ReadAsync<T>(Func<T> read, Action<T> store, WidgetKind kind, Action? finished = null)
    {
        try
        {
            store(await Task.Run(read));
            if (_windows.TryGetValue(kind, out var window)) window.Update(Feed);
        }
        catch (Exception e)
        {
            LocalLog.Error($"Leitura do widget {kind}.", e);
        }
        finally
        {
            finished?.Invoke();
        }
    }

    /// <summary>O aviso do Windows chega antes de ele terminar de trocar as janelas de lugar; por isso a conferência se repete duas vezes.</summary>
    private void OnForeground()
    {
        FollowDesktop();
        if (_windows.Count == 0) return;
        _recheck.Stop();
        (_rechecks, _recheck.Interval) = (1, FirstRecheck);
        _recheck.Start();
    }

    private void FollowDesktop()
    {
        if (_windows.Count == 0) return;
        var above = _windows.Values.Any(w => !w.IsRaised && DesktopProbe.IsDesktopAbove(w.Handle));
        if (above) foreach (var window in _windows.Values) window.Raise();
        else if (_windows.Values.Any(w => w.IsRaised) && !DesktopProbe.IsDesktopShown([.. _windows.Values.Select(w => w.Handle)])) foreach (var window in _windows.Values) window.Lower();
        Beat(); // Uma janela pode ter coberto ou revelado os widgets.
    }

    private void OnSession(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is not (SessionSwitchReason.SessionLock or SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect or SessionSwitchReason.RemoteConnect)) return;
        _dispatcher.BeginInvoke(() =>
        {
            _locked = e.Reason == SessionSwitchReason.SessionLock;
            Beat();
        });
    }
}
