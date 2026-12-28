using System.Windows.Threading;
using T9Boost.App.ViewModels;
using T9Boost.Core.Performance;
using T9Boost.Core.Persistence;

namespace T9Boost.App.Services;

/// <summary>Abre, posiciona e fecha o painel flutuante. A janela só existe enquanto o painel está visível.</summary>
public sealed class OverlayController : IDisposable
{
    private readonly AppServices _services;
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly GlobalHotkey _hotkey;
    private OverlayWindow? _window;
    private bool _openedByGame;

    public OverlayController(AppServices services)
    {
        _services = services;
        _hotkey = new(Toggle);
        services.Settings.Changed += OnSettings;
        services.Guard.Changed += OnGame;
        services.PanelGlass.Changed += OnGlass;
        Apply(services.Settings.Current.Overlay);
    }

    public event Action? Changed;

    public bool IsOpen => _window is not null;
    public bool IsHotkeyRegistered => _hotkey.IsRegistered;
    internal OverlayWindow? Window => _window;

    private OverlaySettings Options => _services.Settings.Current.Overlay;

    public void Toggle()
    {
        if (IsOpen) Close();
        else Open();
    }

    /// <summary>Aberto pelo usuário: continua aberto até ele fechar, inclusive na próxima vez que o T9Boost iniciar.</summary>
    public void Open()
    {
        if (!Options.Enabled) return;
        _openedByGame = false;
        Save(o => o with { IsOpen = true });
        Show();
    }

    public void Close()
    {
        Save(o => o with { IsOpen = false });
        Hide();
    }

    /// <summary>Leva o painel a uma posição pronta, deslizando quando ele está aberto.</summary>
    public void MoveTo(ScreenCorner corner)
    {
        if (_window is not null && corner != ScreenCorner.Free) _window.GoTo(corner);
        else Save(o => o with { Corner = corner });
    }

    /// <summary>Na abertura do T9Boost: volta ao estado anterior. Quando quem abriu foi o Windows, o painel aparece mesmo que tenha sido fechado.</summary>
    public void Restore(bool startedByWindows)
    {
        if (startedByWindows && Options is { Enabled: true, OpenWithWindows: true }) Open();
        else if (Options is { Enabled: true, IsOpen: true }) Show();
        else if (Options is { Enabled: true, OpenWithGames: true }) _services.Performance.EnsureCpuSensor(); // Autoriza agora para não interromper o jogo depois.
        if (_services.Guard.RunningGame is { } game) OnGameChanged(game);
    }

    public void Dispose()
    {
        _services.Settings.Changed -= OnSettings;
        _services.Guard.Changed -= OnGame;
        _services.PanelGlass.Changed -= OnGlass;
        _hotkey.Dispose();
        Hide();
    }

    private void Show()
    {
        if (_window is not null) return;
        var model = new OverlayViewModel(_services, this);
        _window = new OverlayWindow(model, _services.Settings, _services.PanelGlass.Fill);
        _window.Closed += (_, _) => model.Dispose();
        model.Start();
        _window.Show();
        _services.Performance.EnsureFrames();
        Changed?.Invoke();
    }

    private void Hide()
    {
        if (_window is not { } window) return;
        _window = null;
        window.Close();
        Changed?.Invoke();
    }

    private void OnGame(string? game) => _dispatcher.BeginInvoke(() => OnGameChanged(game));

    private void OnGameChanged(string? game)
    {
        if (game is not null && !IsOpen && Options is { Enabled: true, OpenWithGames: true })
        {
            _openedByGame = true;
            Show();
        }
        else if (game is null && _openedByGame && Options.CloseWithGames)
        {
            _openedByGame = false;
            Hide();
        }
    }

    private void OnGlass() => _window?.Apply(_services.PanelGlass.Fill);

    private void OnSettings(AppSettings settings) => _dispatcher.BeginInvoke(() => Apply(settings.Overlay));

    private void Apply(OverlaySettings options)
    {
        _hotkey.Set(options.Enabled ? options.Hotkey : "");
        if (!options.Enabled) Hide();
        else _window?.Apply(options);
        Changed?.Invoke();
    }

    internal void Save(Func<OverlaySettings, OverlaySettings> change)
    {
        var next = change(Options);
        if (next != Options) _services.Settings.Update(s => s with { Overlay = next });
    }
}
