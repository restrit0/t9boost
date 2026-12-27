using System.Windows.Threading;
using T9Boost.Core.Common;
using T9Boost.Core.Persistence;
using T9Boost.Core.StartMenu;
using T9Boost.Core.Widgets;
using T9Boost.Windows;
using T9Boost.Windows.Desktop;

namespace T9Boost.App.Services;

public enum CitySearch
{
    Idle,
    Looking,
    Found,
    Denied,
    Unavailable,
}

/// <summary>
/// Reconhece a cidade da previsão do tempo pela localização do Windows, sem o usuário escolher nada. Só pergunta quando algum lugar mostra a
/// previsão, nunca durante um jogo, e nunca troca uma cidade escolhida à mão. Use da linha da interface.
/// </summary>
public sealed class CityFinder(AppServices services) : IDisposable
{
    private static readonly TimeSpan Again = TimeSpan.FromHours(6), AfterFailure = TimeSpan.FromSeconds(15);
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly CancellationTokenSource _stop = new();
    private DateTime _nextUtc;
    private bool _started;

    public event Action? Changed;

    public CitySearch State { get; private set; }

    public static void OpenWindowsSettings() => _ = Shell.OpenTool("ms-settings:privacy-location");

    public void Start()
    {
        _started = true;
        services.Settings.Changed += OnSettings;
        services.Guard.Changed += OnGame;
        Follow();
    }

    /// <summary>Com a localização desligada na última vez, vê se o usuário já ligou. O Windows não pergunta de novo.</summary>
    public void Retry()
    {
        if (State is CitySearch.Denied or CitySearch.Unavailable) Follow();
    }

    public async Task FindAsync()
    {
        if (State == CitySearch.Looking) return;
        Show(CitySearch.Looking);
        try
        {
            var reading = await WindowsLocation.ReadAsync(_stop.Token);
            if (reading.State == LocationState.Found)
            {
                var city = await Task.Run(() => CityIndex.Nearest(reading.Latitude, reading.Longitude), _stop.Token);
                if (services.Settings.Current.Desktop.City != city) services.Widgets.Save(d => d.Recognize(city));
            }

            _nextUtc = DateTime.UtcNow + (reading.State == LocationState.Found ? Again : AfterFailure);
            Show(reading.State switch { LocationState.Found => CitySearch.Found, LocationState.Denied => CitySearch.Denied, _ => CitySearch.Unavailable });
        }
        catch (OperationCanceledException)
        {
            // Encerramento.
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        if (!_started) return;
        _started = false;
        services.Settings.Changed -= OnSettings;
        services.Guard.Changed -= OnGame;
    }

    private void Follow()
    {
        var settings = services.Settings.Current;
        var isShown = settings.StartMenu.Style != StartStyle.Original || (settings.Desktop.Enabled && settings.Desktop.Of(WidgetKind.Weather).Enabled);
        if (!_started || !isShown || !settings.Desktop.WantsCity || State == CitySearch.Looking || services.Guard.RunningGame is not null || DateTime.UtcNow < _nextUtc) return;
        _ = FindAsync();
    }

    /// <summary>Fora daqui, só o autoteste usa, para conferir cada aviso.</summary>
    internal void Show(CitySearch state)
    {
        State = state;
        Changed?.Invoke();
    }

    private void OnSettings(AppSettings settings) => _dispatcher.BeginInvoke(Follow);
    private void OnGame(string? game) => _dispatcher.BeginInvoke(Follow);
}
