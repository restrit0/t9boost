using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using T9Boost.App.Services;
using T9Boost.App.ViewModels;
using T9Boost.Core.Common;
using T9Boost.Core.Persistence;
using T9Boost.Core.Updates;
using T9Boost.Windows;

namespace T9Boost.App;

public partial class App : Application
{
    private readonly AppServices _services;
    private readonly bool _startHidden;
    private readonly bool _startedByWindows;
    private readonly string? _selfTest;
    private readonly CancellationTokenSource _stop = new();
    private readonly RegisteredWaitHandle _showRequests;
    private readonly RegisteredWaitHandle _quitRequests;
    private FolderGlass? _folders;
    private TrayIcon? _tray;
    private MainViewModel? _main;
    private MainWindow? _window;
    private bool _light;

    public App(AppServices services, EventWaitHandle show, EventWaitHandle quit, bool startHidden, bool startedByWindows, string? selfTest)
    {
        (_services, _startHidden, _startedByWindows, _selfTest) = (services, startHidden, startedByWindows, selfTest);
        _showRequests = ThreadPool.RegisterWaitForSingleObject(show, (_, _) => Dispatcher.BeginInvoke(ShowWindow), null, Timeout.Infinite, executeOnlyOnce: false);
        _quitRequests = ThreadPool.RegisterWaitForSingleObject(quit, (_, _) => Dispatcher.BeginInvoke(() => _ = QuitAsync()), null, Timeout.Infinite, executeOnlyOnce: false);
        DispatcherUnhandledException += OnUnhandled;
        TaskScheduler.UnobservedTaskException += (_, e) => LocalLog.Error("Tarefa em segundo plano.", e.Exception);
    }

    /// <summary>O grupo do autoteste a rodar, ou nulo para todos.</summary>
    internal string? SelfTestGroup { get; init; }

    public MainViewModel Model => _main ??= CreateMain();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ApplyTheme(_services.Settings.Current.LightTheme);
        _services.Settings.Changed += s => ApplyTheme(s.LightTheme);
        _services.PanelGlass = new PanelGlass(_services.Glass, _services.Settings, _services.Guard);
        _services.Overlay = new OverlayController(_services);
        _services.Widgets = new Widgets.WidgetController(_services);
        _services.City = new CityFinder(_services);
        _services.StartMenu = new StartMenu.StartMenuController(_services);
        _services.Widgets.SettingsRequested += kind =>
        {
            ShowWindow();
            Model.Navigate("Glass");
            (Model.Page as PersonalizationViewModel)?.OpenWidget(kind);
        };
        _services.CpuTemperatureRequested = () =>
        {
            ShowWindow();
            _ = _services.CpuTemperature.ActivateAsync(Model);
        };
        if (_selfTest is not null)
        {
            _ = new SelfTest(this, _services, _selfTest).RunAsync(SelfTestGroup);
            return;
        }

        _tray = new TrayIcon(BuildMenu(), ShowWindow);
        _tray.NotificationClicked += ShowWindow;
        if (_startHidden)
        {
            _services.Feed.Visible = false;
            if (_services.UpdateMarker.ConfirmHealthy(AppServices.Version) is { } updated) _tray.Notify("T9Boost atualizado", $"Versão {updated.To} instalada.");
        }
        else
        {
            ShowWindow();
        }

        // Durante o jogo o alerta aparece só no próprio painel, para não cobrir a partida com um aviso do Windows.
        _services.Performance.Alerted += message => Dispatcher.BeginInvoke(() =>
        {
            if (_services.Guard.RunningGame is null) _tray.Notify("Temperatura alta", message);
        });
        _services.FanBoost.Alerted += message => Dispatcher.BeginInvoke(() =>
        {
            if (_services.Guard.RunningGame is null) _tray.Notify("Fan Boost", message);
            Model.Notify(message, NoticeKind.Warning);
        });
        _services.Cs2Boost.Announced += message => Dispatcher.BeginInvoke(() =>
        {
            if (_services.Guard.RunningGame is null && Window is not { IsActive: true }) _tray.Notify("CS2 Boost", message.Replace("CS2 Boost: ", "", StringComparison.Ordinal));
            Model.Notify(message);
        });
        _services.GpuBoost.Announced += message => Dispatcher.BeginInvoke(() =>
        {
            if (Window is not { IsActive: true }) _tray.Notify("GPU Boost", message.Replace("GPU Boost: ", "", StringComparison.Ordinal));
            Model.Notify(message);
        });
        _services.Sessions.Changed += () => Dispatcher.BeginInvoke(() =>
        {
            if (_services.Guard.RunningGame is null && _services.Sessions.Recent(1) is [var last]) Model.Notify(SessionRow.Summarize(last));
        });
        if (_services.Settings.Current.Overlay.Restored() != _services.Settings.Current.Overlay) _services.Settings.Update(s => s with { Overlay = s.Overlay.Restored() });
        _services.Overlay.Restore(_startedByWindows);
        _folders = new(() => FolderGlass.Wanted(_services.Glass.Manager, _services.Settings.Current.Glass));
        _services.Glass.Changed += () => Dispatcher.BeginInvoke(() => _ = _folders.RefreshAsync());
        _ = _folders.RefreshAsync();
        if (_services.Widgets.Start() is { } notice) Model.Notify(notice, NoticeKind.Warning);
        _services.StartMenu.Start();
        _services.City.Start();
        _ = MaintainAsync(ApplyStartupDefault());
    }

    /// <summary>Liga a inicialização com o Windows uma única vez para quem já usava o painel. Retorna se ligou.</summary>
    private bool ApplyStartupDefault()
    {
        var settings = _services.Settings.Current;
        if (settings.StartupRevision >= AppSettings.CurrentStartupRevision) return false;
        try
        {
            var enable = settings.ShouldStartWithWindows(Shell.IsStartupRegistered);
            if (enable) Shell.StartsWithWindows = true;
            _services.Settings.Update(s => s with { StartupRevision = AppSettings.CurrentStartupRevision });
            return enable;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            LocalLog.Error("Inicialização com o Windows.", e);
            return false;
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _stop.Cancel();
        _showRequests.Unregister(null);
        _quitRequests.Unregister(null);
        _folders?.Dispose();
        _services.City.Dispose();
        _services.StartMenu.Dispose();
        _services.Widgets.Dispose();
        _services.Overlay.Dispose();
        _services.PanelGlass.Dispose();
        _tray?.Dispose();
        LocalLog.Info("T9Boost encerrado.");
        base.OnExit(e);
    }

    /// <summary>Abre a janela, recriando-a quando ela foi descartada para a bandeja.</summary>
    public void ShowWindow()
    {
        if (_window is null)
        {
            _window = new MainWindow(Model);
            _window.Closing += (_, args) =>
            {
                if (_services.Settings.Current.MinimizeToTray || _stop.IsCancellationRequested) return;
                args.Cancel = true;
                _ = QuitAsync();
            };
            _window.Closed += (_, _) => OnWindowClosed();
            _window.StateChanged += (_, _) => _services.Feed.Visible = _window is { WindowState: not WindowState.Minimized };
            _window.ContentRendered += (_, _) =>
            {
                // A interface apareceu: a atualização é considerada saudável.
                if (_services.UpdateMarker.ConfirmHealthy(AppServices.Version) is { } updated) Model.Notify($"T9Boost atualizado para a versão {updated.To}.", NoticeKind.Success);
            };
            _services.Feed.Visible = true;
            _window.Show();
            Model.Start();
        }

        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    public MainWindow? Window => _window;

    /// <summary>Encerra por completo, sem deixar nada na bandeja.</summary>
    public void Quit()
    {
        _stop.Cancel();
        Shutdown();
    }

    /// <summary>O instalador da nova versão está aberto: quando ele pedir, o T9Boost fecha sem perguntar.</summary>
    internal bool IsUpdating { get; set; }

    private async Task QuitAsync()
    {
        if (!IsUpdating && _main is { IsAnyBusy: true })
        {
            ShowWindow();
            if (!await _main.ConfirmAsync(new("Encerrar o T9Boost?", "Há uma operação em andamento. Se você encerrar agora, o arquivo atual ficará no local original ou será recuperado na próxima abertura.", [], "Encerrar", Danger: true))) return;
        }

        Quit();
    }

    private MainViewModel CreateMain() => new(_services)
    {
        NotifyOutside = message =>
        {
            if (_window is not null && _window.WindowState != WindowState.Minimized) return false;
            _tray?.Notify("T9Boost", message);
            return _tray is not null;
        },
    };

    private void OnWindowClosed()
    {
        _services.Feed.Visible = false;
        _main?.Stop();
        _window = null;
        if (_stop.IsCancellationRequested) return;
        // A janela inteira foi descartada; devolve ao Windows a memória que ela ocupava.
        Dispatcher.BeginInvoke(() => OwnMemory.Release(), DispatcherPriority.ApplicationIdle);
    }

    private ContextMenu BuildMenu()
    {
        var menu = new ContextMenu();
        Add("Abrir T9Boost", ShowWindow);
        Add("Painel flutuante", _services.Overlay.Toggle);
        Add("Limpeza", () => Open("Cleaning"));
        Add("Arquivos antigos", () => Open("OldFiles"));
        Add("Encerrar", () => _ = QuitAsync());
        return menu;

        void Add(string header, Action action)
        {
            var item = new MenuItem { Header = header };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }

        void Open(string page)
        {
            ShowWindow();
            Model.Navigate(page);
        }
    }

    /// <summary>Tarefas de abertura: resolve operações interrompidas, verifica a quarentena e procura atualizações.</summary>
    private async Task MaintainAsync(bool startupEnabled)
    {
        try
        {
            if (_services.Journal.PendingItems().Count > 0)
            {
                Model.Recovering = "Uma operação foi interrompida na última sessão. O T9Boost está conferindo cada arquivo.";
                var recovered = await Task.Run(_services.Files.RecoverInterrupted);
                Model.Recovering = null;
                Model.Notify($"Operação interrompida resolvida: {Format.Plural(recovered, "arquivo conferido", "arquivos conferidos")}. Veja T9Recovery.", NoticeKind.Success);
            }
            else
            {
                _services.Journal.InterruptRunningSessions();
            }

            await CheckQuarantineAsync();
            await _services.DetectGamesAsync();
            var renewed = await RenewIconsAsync();
            await _services.Glass.StartAsync();
            if (renewed) await _services.IconSwitch.ShowRenewedAsync();
            await ExtendIconsAsync();
            foreach (var notice in await _services.CpuBoost.RecoverAsync()) Model.Notify(notice, NoticeKind.Warning);
            if (await _services.Cs2Boost.RecoverAsync() is { } cs2) Model.Notify(cs2, NoticeKind.Warning);
            if (await _services.GpuBoost.RecoverAsync() is { } gpu) Model.Notify(gpu, NoticeKind.Warning);
            if (_services.FanBoost.Recover(DateTime.UtcNow - TimeSpan.FromMilliseconds(Environment.TickCount64)) is { } fans) Model.Notify(fans, NoticeKind.Warning);
            await Task.Delay(TimeSpan.FromSeconds(20), _stop.Token);
            if (startupEnabled) Model.Notify("O painel flutuante agora abre junto com o Windows. Para mudar, use Configurações > Painel flutuante.");
            while (true)
            {
                await Model.Updates.CheckQuietlyAsync(_stop.Token);
                await Task.Delay(TimeSpan.FromHours(12), _stop.Token);
            }
        }
        catch (OperationCanceledException)
        {
            // Encerramento.
        }
        catch (Exception e)
        {
            LocalLog.Error("Tarefas de abertura.", e);
            if (_main is not null) _main.Recovering = null;
        }
    }

    private async Task<bool> RenewIconsAsync()
    {
        try
        {
            return await Task.Run(_services.IconSwitch.Renew);
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            LocalLog.Error("Desenho das pastas.", e);
            return false;
        }
    }

    /// <summary>Com os ícones trocados, um disco novo ou um tipo de arquivo novo do Windows recebe o seu, e uma atualização traz os desenhos novos.</summary>
    private async Task ExtendIconsAsync()
    {
        if (_services.Settings.Current.SimulationMode) return;
        try
        {
            await Task.Run(_services.Icons.Extend);
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            LocalLog.Error("Ícones do Windows.", e);
        }
    }

    private async Task CheckQuarantineAsync()
    {
        var settings = _services.Settings.Current;
        var expired = _services.Files.ExpiredQuarantine(DateTime.UtcNow);
        if (expired.Count > 0 && settings is { PurgeExpiredAutomatically: true, SimulationMode: false })
        {
            var report = await _services.Files.PurgeAsync(expired, simulate: false, null, _stop.Token);
            Model.Notify($"Quarentena: {Format.Plural(report.Completed, "item vencido excluído", "itens vencidos excluídos")}, {Format.Bytes(report.Bytes)}.");
            return;
        }

        if (expired.Count > 0)
        {
            Model.Notify($"Quarentena: {Format.Plural(expired.Count, "item passou", "itens passaram")} do prazo e aguarda(m) a sua decisão.", NoticeKind.Warning);
            return;
        }

        var soon = _services.Files.ExpiredQuarantine(DateTime.UtcNow.AddDays(5)).Count;
        if (soon > 0 && settings.PurgeExpiredAutomatically) Model.Notify($"Quarentena: {Format.Plural(soon, "item será excluído", "itens serão excluídos")} definitivamente em até cinco dias.", NoticeKind.Warning);
    }

    private void ApplyTheme(bool light)
    {
        if (_light == light) return;
        _light = light;
        Resources.MergedDictionaries[0] = new ResourceDictionary { Source = new Uri($"pack://application:,,,/Themes/{(light ? "Light" : "Dark")}.xaml") };
    }

    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        LocalLog.Error("Erro não tratado na interface.", e.Exception);
        if (_selfTest is not null || _window is not { IsLoaded: true }) return; // Sem janela não há como continuar: o processo termina com erro.
        e.Handled = true;
        Model.Notify("Ocorreu um erro inesperado. Os detalhes estão no registro local.", NoticeKind.Error);
    }
}
