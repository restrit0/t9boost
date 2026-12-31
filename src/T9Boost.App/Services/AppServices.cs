using System.IO;
using System.Net.Http;
using System.Reflection;
using T9Boost.Core.Cleaning;
using T9Boost.Core.Common;
using T9Boost.Core.Files;
using T9Boost.Core.Games;
using T9Boost.Core.Performance;
using T9Boost.Core.Persistence;
using T9Boost.Core.Recovery;
using T9Boost.Core.Updates;
using T9Boost.Windows;

namespace T9Boost.App.Services;

/// <summary>Raiz de composição: cria e conecta os módulos. Itens pesados só são criados quando usados.</summary>
public sealed class AppServices : IDisposable
{
    private readonly Lazy<UpdateService> _updates;
    private readonly HttpClient _http;
    private readonly Lazy<Task<IReadOnlyList<InstalledGame>>> _games;

    public AppServices(AppPaths paths)
    {
        Paths = paths;
        Database = new Database(paths.DatabaseFile);
        Settings = new SettingsStore(Database);
        Exclusions = new ExclusionStore(Database);
        History = new HistoryStore(Database);
        Journal = new Journal(Database);
        Changes = new ChangeStore(Database);
        Platform = new WindowsFilePlatform();
        Locations = WindowsLocations.Discover(Platform);
        Files = new FileOperationService(Journal, new SafeFileMover(Platform), Platform);
        Elevated = new ElevatedRunner(AppContext.BaseDirectory);
        Cleaning = new CleaningCoordinator(new CleaningEngine(WindowsLocations.CleaningEnvironment(Locations), Platform, Shell.IsProcessRunning), Elevated, Journal);
        Hardware = new HardwareProbe();
        Monitor = new LiveMonitor();
        Processes = new ProcessProbe();
        Guard = new ActivityGuard(Processes);
        Feed = new LiveFeed(Monitor, Guard);
        Sessions = new GameSessionStore(Database);
        Capture = new FrameCapture(AppContext.BaseDirectory);
        FrameSession = new ElevatedFrameSession(Elevated);
        CpuSensor = new CpuSensorSession(Elevated);
        Monitor.CpuSensor = () => CpuSensor.Current;
        Performance = new PerformanceHub(Feed, Settings, Guard, Capture, FrameSession, Sessions, CpuSensor);
        CpuTemperature = new CpuTemperatureSetup(this);
        Performance.CpuSensorWanted = CpuTemperature.Ensure;
        CpuBoost = new CpuBoostService(Performance, Guard, Hardware, CpuSensor, Database, Changes);
        FanBoost = new FanBoostService(new Windows.Fans.FanSession(Elevated, CpuSensor), Performance, Guard, Settings, Changes, CpuBoost);
        Glass = new GlassService(paths, Settings, Changes, Journal, Guard, Elevated);
        Cs2Boost = new Cs2BoostService(paths, Performance, Guard, Settings, Database, Changes, Journal, CpuBoost, Processes);
        GpuBoost = new GpuBoostService(new NvidiaLimiter(), Performance, Guard, Settings, Changes, Journal, Cs2Boost);
        Cursors = CreateCursors(paths, Changes);
        Icons = CreateIcons(paths, Changes);
        IconSwitch = new(Icons, Glass, Settings, Guard);
        Guard.Added = () => Settings.Current.AddedGames;
        Guard.Ignored = () => Settings.Current.IgnoredGames;
        _http = UpdateService.CreateHttpClient(Version);
        _updates = new(() => new UpdateService(_http, new AttestationVerifier(TrustedRoot.LoadEmbedded()), paths.UpdatesDirectory, Version));
        UpdateMarker = new UpdateMarker(paths.UpdatesDirectory);
        _games = new(() => Task.Run(() =>
        {
            var games = GameDetector.Installed();
            Guard.Start(games, TimeSpan.FromSeconds(5));
            return games;
        }));
    }

    public static SemVersion Version { get; } = SemVersion.Parse(typeof(AppServices).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion);

    public AppPaths Paths { get; }
    public Database Database { get; }
    public SettingsStore Settings { get; }
    public ExclusionStore Exclusions { get; }
    public HistoryStore History { get; }
    public Journal Journal { get; }
    public ChangeStore Changes { get; }
    public IFilePlatform Platform { get; }
    public SystemLocations Locations { get; }
    public FileOperationService Files { get; }
    public CleaningCoordinator Cleaning { get; }
    public ElevatedRunner Elevated { get; }
    public HardwareProbe Hardware { get; }
    public LiveMonitor Monitor { get; }
    public ProcessProbe Processes { get; }
    public ActivityGuard Guard { get; }
    public LiveFeed Feed { get; }
    public GameSessionStore Sessions { get; }
    public FrameCapture Capture { get; }
    public ElevatedFrameSession FrameSession { get; }
    public CpuSensorSession CpuSensor { get; }
    public PerformanceHub Performance { get; }
    public CpuTemperatureSetup CpuTemperature { get; }
    public CpuBoostService CpuBoost { get; }
    public FanBoostService FanBoost { get; }
    public GlassService Glass { get; }
    public Cs2BoostService Cs2Boost { get; }
    public GpuBoostService GpuBoost { get; }
    public Core.Cursors.CursorManager Cursors { get; }

    public Core.Icons.IconManager Icons { get; }
    public IconService IconSwitch { get; }

    internal static Core.Icons.IconManager CreateIcons(AppPaths paths, ChangeStore changes) =>
        new(new Windows.Icons.WindowsIconSystem(), changes, Path.Combine(paths.DataDirectory, "Icones"), OpenIcon, Path.Combine(paths.DataDirectory, "Glass"));

    internal static Stream OpenIcon(string icon) => typeof(AppServices).Assembly.GetManifestResourceStream("Icones/" + icon) ?? throw new InvalidOperationException($"Falta o desenho {icon}.");

    /// <summary>Também usado pelo desinstalador, sem o restante do aplicativo.</summary>
    internal static Core.Cursors.CursorManager CreateCursors(AppPaths paths, ChangeStore changes) => new(new Windows.Cursors.WindowsCursorSystem(), changes, Path.Combine(paths.DataDirectory, "Cursores"));

    /// <summary>Abre a janela principal na instalação do leitor de temperatura. Definido junto com a interface.</summary>
    public Action? CpuTemperatureRequested { get; set; }

    /// <summary>Painel flutuante. Criado junto com a interface.</summary>
    public OverlayController Overlay { get; internal set; } = null!;

    /// <summary>Fundo do painel, vindo do Windows Glass. Criado junto com a interface.</summary>
    public PanelGlass PanelGlass { get; internal set; } = null!;

    /// <summary>Widgets da área de trabalho. Criados junto com a interface.</summary>
    public Widgets.WidgetController Widgets { get; internal set; } = null!;

    /// <summary>Menus Iniciar do T9Boost. Criados junto com a interface.</summary>
    public StartMenu.StartMenuController StartMenu { get; internal set; } = null!;

    /// <summary>Reconhece a cidade da previsão do tempo. Criado junto com a interface.</summary>
    public CityFinder City { get; internal set; } = null!;
    public UpdateService Updates => _updates.Value;
    public UpdateMarker UpdateMarker { get; }

    /// <summary>Localiza os jogos uma única vez e passa a perceber quando um deles é aberto.</summary>
    public Task<IReadOnlyList<InstalledGame>> DetectGamesAsync() => _games.Value;

    /// <summary>Política com as exceções atuais do usuário. Criada a cada operação para refletir a última configuração.</summary>
    public ProtectionPolicy CreatePolicy() => new(Locations, Exclusions.All());

    public IReadOnlyList<string> AuthorizedFolders => [.. Settings.Current.AuthorizedFolders.Where(Directory.Exists)];

    /// <summary>
    /// Sugere a unidade fixa com mais espaço livre fora do disco do Windows. Sem outro disco, usa a pasta de dados do T9Boost,
    /// deixando claro na interface que isso não libera espaço.
    /// </summary>
    public string SuggestedQuarantine()
    {
        var other = HardwareProbe.Volumes().Where(v => !v.IsSystem && (v.FileSystem is "NTFS" or "ReFS") && v.Free > 20L * 1024 * 1024 * 1024).MaxBy(v => v.Free);
        return other is null ? Paths.LocalQuarantine : Path.Combine(other.Root, "T9Boost Quarentena");
    }

    public string QuarantineRoot => Settings.Current.QuarantineRoot is { Length: > 0 } configured ? configured : Paths.LocalQuarantine;

    public void Dispose()
    {
        GpuBoost.Dispose();
        Cs2Boost.Dispose();
        Glass.Dispose();
        FanBoost.Dispose();
        CpuBoost.Dispose();
        Performance.Dispose();
        Feed.Dispose();
        Guard.Dispose();
        Monitor.Dispose();
        _http.Dispose();
    }
}
