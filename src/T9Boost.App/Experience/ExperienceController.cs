using System.IO;
using System.Net.NetworkInformation;
using System.Windows.Threading;
using Microsoft.Win32;
using T9Boost.App.Services;
using T9Boost.App.Widgets;
using T9Boost.Core.Common;
using T9Boost.Core.Experience;
using T9Boost.Core.Performance;
using T9Boost.Core.Persistence;
using T9Boost.Core.Widgets;
using T9Boost.Windows;
using T9Boost.Windows.Desktop;

namespace T9Boost.App.Experience;

/// <summary>
/// Liga e desliga a barra superior, a central de controle, a pesquisa e os cantos. Com um jogo aberto, tudo isso é fechado e os atalhos são
/// devolvidos; nada é instalado no Windows, então encerrar o T9Boost já desfaz tudo.
/// </summary>
public sealed class ExperienceController : IDisposable
{
    /// <summary>Páginas que a pesquisa encontra.</summary>
    public static readonly IReadOnlyList<(string Key, string Title, string Glyph)> Pages =
    [
        ("Home", "Início", "\uE80F"), ("Analysis", "Análise do PC", "\uE773"), ("Diagnostics", "Diagnóstico do PC", "\uE9D9"), ("Cleaning", "Limpeza", "\uEA99"), ("OldFiles", "Arquivos antigos", "\uE81C"),
        ("Storage", "Armazenamento", "\uEDA2"), ("Memory", "Memória RAM", "\uE964"), ("Performance", "Desempenho", "\uEC4A"), ("CpuBoost", "CPU Boost e Fan Boost", "\uE945"), ("Hardware", "Hardware", "\uE950"),
        ("Glass", "Aparência", "\uE771"), ("Quarantine", "Quarentena", "\uE7B8"), ("Recovery", "T9Recovery", "\uE7A7"), ("History", "Histórico", "\uE8A1"), ("Settings", "Configurações do T9Boost", "\uE713"), ("Updates", "Atualizações", "\uE895"),
    ];

    private static readonly TimeSpan AppsAge = TimeSpan.FromMinutes(10), SensorPace = TimeSpan.FromSeconds(3);
    private readonly AppServices _services;
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly WidgetStartGuard _guard;
    private readonly GlobalHotkey _spotlightKey, _centerKey;
    private readonly DispatcherTimer _minute = new(DispatcherPriority.Background), _pointer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(150) }, _settled = new() { Interval = TimeSpan.FromSeconds(10) }, _idle = new(DispatcherPriority.ApplicationIdle) { Interval = TimeSpan.FromSeconds(20) };
    private readonly HotCornerTracker _corners = new();
    private readonly Dictionary<string, MenuBarWindow> _bars = [];
    private ForegroundWatch? _foreground;
    private AudioVolume? _audio;
    private IReadOnlyList<Bounds> _screens = [];
    private GlassPopup? _popup;
    private string _popupKind = "";
    private DateTime _popupClosed, _appsRead;
    private Task<IReadOnlyList<InstalledApp>>? _loadingApps;
    private bool _started, _listening, _readingConnections;

    public ExperienceController(AppServices services)
    {
        _services = services;
        _guard = new(Path.Combine(services.Paths.DataDirectory, "experiencia.abrindo"));
        _spotlightKey = new(() => TogglePopup("Spotlight"));
        _centerKey = new(() => TogglePopup("Center"));
        Bar = new(this);
        Menus = new(this);
        _minute.Tick += (_, _) => Tick();
        _pointer.Tick += (_, _) => FollowPointer();
        _settled.Tick += (_, _) => Settle();
        _idle.Tick += (_, _) =>
        {
            _idle.Stop();
            // Com a janela principal ou outra pesquisa aberta, a memória ainda está em uso.
            if (_popup is null && (MainWindow?.Invoke() ?? 0) == 0) OwnMemory.Release();
        };
    }

    /// <summary>A preferência ou as janelas mudaram; a página aberta lê de novo.</summary>
    public event Action? Changed;

    /// <summary>Pedido para abrir uma página na janela principal.</summary>
    public event Action<string>? PageRequested;

    public ExperienceSettings Options => _services.Settings.Current.Experience;
    public MenuBarViewModel Bar { get; }
    public bool IsHeldByGame => Options.Enabled && _services.Guard.RunningGame is not null;
    public bool HasSpotlightKey => _spotlightKey.IsRegistered;
    public bool HasCenterKey => _centerKey.IsRegistered;
    public string? PopupError { get; private set; }

    /// <summary>A janela principal do T9Boost, que a barra mostra como a de qualquer programa. Zero quando está fechada.</summary>
    internal Func<nint>? MainWindow { get; set; }
    internal BarMenus Menus { get; }
    internal WallpaperGlass Glass { get; } = new();
    internal IReadOnlyDictionary<string, MenuBarWindow> Bars => _bars;
    internal GlassPopup? Popup => _popup;
    internal string PopupKind => _popup is null ? "" : _popupKind;
    internal object? PopupModel { get; private set; }
    internal IReadOnlyList<(InstalledApp App, string Name)> Apps { get; private set; } = [];
    internal bool IsWatchingPointer => _pointer.IsEnabled;

    /// <summary>A última janela de outro programa que esteve em uso.</summary>
    internal WindowInfo? Current { get; private set; }

    /// <summary>Na abertura do T9Boost. Devolve um aviso quando a experiência foi desligada por segurança.</summary>
    public string? Start()
    {
        _started = true;
        _services.Settings.Changed += OnSettings;
        _services.Guard.Changed += OnGame;
        SystemEvents.DisplaySettingsChanged += OnDisplay;
        if (!Options.Enabled) return null;
        if (!_guard.Begin())
        {
            Save(e => e with { Enabled = false });
            return "O macOS Experience foi desligado porque o T9Boost fechou duas vezes ao abri-lo. Ligue de novo em Aparência quando quiser.";
        }

        _settled.Start();
        Apply();
        return null;
    }

    public void SetEnabled(bool enabled)
    {
        if (Options.Enabled == enabled) return;
        if (enabled && _started && _services.Guard.RunningGame is null)
        {
            _guard.Begin();
            _settled.Start();
        }

        Save(e => e with { Enabled = enabled });
    }

    public void Save(Func<ExperienceSettings, ExperienceSettings> change)
    {
        var next = change(Options).Normalize();
        if (next != Options) _services.Settings.Update(s => s with { Experience = next });
    }

    public void OpenSpotlight() => TogglePopup("Spotlight");
    public void OpenControlCenter() => TogglePopup("Center");
    public void OpenPage(string key) => PageRequested?.Invoke(key);
    public void ClosePopup() => _popup?.Dismiss();

    public void Dispose()
    {
        if (_started)
        {
            _services.Settings.Changed -= OnSettings;
            _services.Guard.Changed -= OnGame;
            SystemEvents.DisplaySettingsChanged -= OnDisplay;
        }

        _idle.Stop();
        if (_settled.IsEnabled) Settle(); // Encerramento normal não conta como falha.
        CloseAll();
        _spotlightKey.Dispose();
        _centerKey.Dispose();
    }

    private void OnSettings(AppSettings settings) => _dispatcher.BeginInvoke(Apply);
    private void OnGame(string? game) => _dispatcher.BeginInvoke(Apply);
    private void OnDisplay(object? sender, EventArgs e) => Rebuild(); // Os cantos também dependem dos monitores, mesmo sem a barra.

    private void Settle()
    {
        _settled.Stop();
        _guard.Settle();
    }

    /// <summary>Deixa as janelas, os atalhos e as leituras de acordo com as preferências.</summary>
    internal void Apply()
    {
        if (!_started) return;
        var options = Options;
        if (!options.Enabled || _services.Guard.RunningGame is not null)
        {
            CloseAll();
            Changed?.Invoke();
            return;
        }

        _spotlightKey.Set(options.Spotlight.Enabled ? options.Spotlight.Hotkey : "");
        _centerKey.Set(options.ControlCenter ? options.ControlCenterHotkey : "");
        if (options.MenuBar.Enabled) OpenBars();
        else CloseBars();
        var pointer = options.Corners.Any || options is { MenuBar: { Enabled: true, AutoHide: true } };
        if (pointer) _screens = [.. Screens.All().Select(BoundsOf)];
        _pointer.IsEnabled = pointer;
        Changed?.Invoke();
    }

    /// <summary>Monitores mudaram, ou o Explorador reiniciou.</summary>
    internal void Rebuild() => _dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
    {
        Glass.Clear();
        Apply();
    });

    private void OpenBars()
    {
        var screens = Screens.All();
        var wanted = Options.MenuBar.AllMonitors ? screens : [OverlayPlacement.Choose(screens, "")];
        foreach (var id in _bars.Keys.Except(wanted.Select(s => s.Id)).ToList())
        {
            _bars[id].Close();
            _bars.Remove(id);
        }

        if (_foreground is null)
        {
            _foreground = new(OnForeground);
            _audio = new();
            _audio.Changed += OnVolume;
            NetworkChange.NetworkAddressChanged += OnNetwork;
            SystemEvents.UserPreferenceChanged += OnPreference;
            Bar.Show(_audio.Read());
        }

        OnForeground();
        Bar.Show(Options);
        foreach (var screen in wanted)
        {
            if (!_bars.TryGetValue(screen.Id, out var bar))
            {
                _bars[screen.Id] = bar = new(this, screen.Id);
                bar.Show();
            }

            bar.Apply();
        }

        Listen(Options.MenuBar.ShowSystem);
        Tick();
    }

    private void CloseBars()
    {
        _minute.Stop();
        Listen(false);
        foreach (var bar in _bars.Values) bar.Close();
        _bars.Clear();
        Glass.Clear();
        if (_foreground is null) return;
        _foreground.Dispose();
        _foreground = null;
        NetworkChange.NetworkAddressChanged -= OnNetwork;
        SystemEvents.UserPreferenceChanged -= OnPreference;
        _audio!.Changed -= OnVolume;
        _audio.Dispose();
        _audio = null;
    }

    private void CloseAll()
    {
        _pointer.Stop();
        _spotlightKey.Set("");
        _centerKey.Set("");
        _popup?.Close();
        Menus.Close();
        CloseBars();
        Apps = [];
        _loadingApps = null;
    }

    // ---- Janelas flutuantes

    private void TogglePopup(string kind)
    {
        // O clique que fechou a janela é o mesmo no botão que a abriria de novo.
        if (_popup is not null || (_popupKind == kind && DateTime.UtcNow - _popupClosed < TimeSpan.FromMilliseconds(250)))
        {
            var same = _popupKind == kind;
            _popup?.Dismiss();
            if (same) return;
        }

        var options = Options;
        if (!options.Enabled || _services.Guard.RunningGame is not null || !(kind == "Center" ? options.ControlCenter : options.Spotlight.Enabled)) return;
        try
        {
            PopupError = null;
            Open(kind, options.Surface);
        }
        catch (Exception e)
        {
            // Uma falha aqui não pode levar a barra junto.
            LocalLog.Error("Janela da experiência.", e);
            PopupError = e.ToString();
            _popup?.Close();
        }
    }

    private void Open(string kind, SurfaceSettings look)
    {
        GetCursor(out var x, out var y);
        var all = Screens.All();
        var screen = all.FirstOrDefault(s => BoundsOf(s) is var b && x >= b.Left && x < b.Right && y >= b.Top && y < b.Bottom) ?? OverlayPlacement.Choose(all, "");
        GlassPopup popup;
        IDisposable model;
        if (kind == "Center")
        {
            var center = new ControlCenterViewModel(_services, this);
            (model, popup) = (center, new("T9Boost - Central de controle", new ControlCenterView { DataContext = center }, 348, 720, look));
        }
        else
        {
            var search = new SpotlightViewModel(_services, this);
            (model, popup) = (search, new("T9Boost - Pesquisa", new SpotlightView { DataContext = search }, 660, 560, look));
        }

        (_popup, _popupKind, PopupModel) = (popup, kind, model);
        popup.Closed += (_, _) =>
        {
            model.Dispose();
            if (_popup != popup) return;
            (_popup, PopupModel, _popupClosed) = (null, null, DateTime.UtcNow);
            if (kind == "Center") ReadConnections();
            _idle.Stop();
            _idle.Start();
        };
        if (model is ControlCenterViewModel c) c.Start();
        else ((SpotlightViewModel)model).Start();
        popup.Open(screen, (s, width, height) => kind == "Center"
            ? (s.Right - width - (int)(10 * s.Scale), s.Top + (int)(8 * s.Scale))
            : (s.Left + ((s.Right - s.Left - width) / 2), s.Top + ((s.Bottom - s.Top) / 5)));
    }

    // ---- Aplicativos para a pesquisa

    internal async Task<IReadOnlyList<(InstalledApp App, string Name)>> LoadAppsAsync()
    {
        if (Apps.Count > 0 && DateTime.UtcNow - _appsRead < AppsAge) return Apps;
        try
        {
            _loadingApps ??= Task.Run(InstalledApps.Read);
            var read = await _loadingApps;
            (Apps, _appsRead) = ([.. read.Select(a => (a, Core.Search.SearchText.Fold(a.Name)))], DateTime.UtcNow);
        }
        catch (Exception e)
        {
            LocalLog.Error("Lista de aplicativos.", e);
        }
        finally
        {
            _loadingApps = null;
        }

        return Apps;
    }

    // ---- O que a barra acompanha

    private void OnForeground()
    {
        if (ActiveWindow.Read(MainWindow?.Invoke() ?? 0) is not { } window) return;
        Current = window;
        Bar.App = window.App;
        Bar.HasWindow = !window.IsDesktop;
        Bar.Menus = Options.MenuBar.AppMenus && !window.IsDesktop ? ClassicMenu.Bar(window.Handle) : [];
    }

    private void OnVolume() => _dispatcher.BeginInvoke(DispatcherPriority.Background, () => Bar.Show(_audio?.Read()));
    private void OnNetwork(object? sender, EventArgs e) => _dispatcher.BeginInvoke(DispatcherPriority.Background, ReadConnections);

    private void OnPreference(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Desktop) _dispatcher.BeginInvoke(DispatcherPriority.Background, Repaint);
    }

    private void Tick()
    {
        Bar.Tick(DateTime.Now);
        Bar.Show(SystemActions.Battery());
        ReadConnections();
        if (Glass.Refresh()) Repaint();
        _minute.Interval = WidgetPace.UntilNextMinute(DateTime.Now);
        _minute.Start();
    }

    private void Repaint()
    {
        foreach (var bar in _bars.Values) bar.Paint();
    }

    private async void ReadConnections()
    {
        if (_readingConnections || _bars.Count == 0) return;
        _readingConnections = true;
        try
        {
            var (kind, bluetooth) = await Task.Run(() => (ConnectionKind(), WirelessRadios.Read().GetValueOrDefault(RadioKind.Bluetooth) is { IsOn: true }));
            Bar.Bluetooth = bluetooth;
            (Bar.NetworkGlyph, Bar.NetworkTip) = kind switch
            {
                NetworkInterfaceType.Wireless80211 => ("\uE701", "Conectado por Wi-Fi"), null => ("\uF384", "Sem conexão"), _ => ("\uE839", "Conectado por cabo"),
            };
        }
        catch (Exception e)
        {
            LocalLog.Error("Conexões da barra superior.", e);
        }
        finally
        {
            _readingConnections = false;
        }
    }

    /// <summary>A conexão que tem saída para a rede; nulo sem nenhuma.</summary>
    private static NetworkInterfaceType? ConnectionKind()
    {
        try
        {
            var active = NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) && n.GetIPProperties().GatewayAddresses.Count > 0).ToList();
            return active.Count == 0 ? null : active.Any(n => n.NetworkInterfaceType != NetworkInterfaceType.Wireless80211) ? NetworkInterfaceType.Ethernet : NetworkInterfaceType.Wireless80211;
        }
        catch (NetworkInformationException)
        {
            return null;
        }
    }

    private void Listen(bool wanted)
    {
        _services.Performance.SetPace(this, wanted ? SensorPace : null);
        if (wanted == _listening) return;
        _listening = wanted;
        if (wanted) _services.Performance.Updated += OnPerformance;
        else _services.Performance.Updated -= OnPerformance;
    }

    private void OnPerformance(PerformanceState state) => _dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
    {
        if (_listening) Bar.Show(state);
    });

    // ---- Cantos e ocultação automática

    /// <summary>Só a posição do ponteiro é lida, sem gancho de mouse, e só enquanto há um canto escolhido ou a barra se esconde.</summary>
    private void FollowPointer()
    {
        GetCursor(out var x, out var y);
        if (Options.MenuBar is { Enabled: true, AutoHide: true }) foreach (var bar in _bars.Values) bar.Follow(x, y);
        var action = _corners.Update(x, y, WindowInterop.IsMouseDown, _screens, Options.Corners);
        if (action != CornerAction.None && !ActiveWindow.IsFullScreen) Do(action);
    }

    internal void Do(CornerAction action)
    {
        switch (action)
        {
            case CornerAction.MissionControl: SystemActions.ShowTaskView(); break;
            case CornerAction.ShowDesktop: SystemActions.ToggleDesktop(); break;
            case CornerAction.Spotlight: OpenSpotlight(); break;
            case CornerAction.ControlCenter: OpenControlCenter(); break;
            case CornerAction.Notifications: SystemActions.ShowNotifications(); break;
            case CornerAction.Widgets: _services.Widgets.SetEnabled(!_services.Widgets.Options.Enabled); break;
            case CornerAction.OpenT9Boost: OpenPage("Home"); break;
            case CornerAction.ScreenSaver: SystemActions.StartScreenSaver(); break;
            case CornerAction.Lock: SystemActions.Lock(); break;
        }
    }

    internal static Bounds BoundsOf(ScreenArea screen)
    {
        var b = Screens.BoundsOf(screen.Id);
        return b.Width > 0 ? new(b.Left, b.Top, b.Right, b.Bottom) : new(screen.Left, screen.Top, screen.Right, screen.Bottom);
    }

    private static void GetCursor(out int x, out int y)
    {
        WindowInterop.GetCursorPos(out var point);
        (x, y) = (point.X, point.Y);
    }
}
