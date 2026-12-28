using System.Windows.Automation;
using System.Windows.Threading;
using T9Boost.App.Services;
using T9Boost.Core.Common;
using T9Boost.Core.Performance;
using T9Boost.Core.Persistence;
using T9Boost.Core.StartMenu;
using T9Boost.Core.Widgets;
using T9Boost.Windows.StartMenu;

namespace T9Boost.App.StartMenu;

/// <summary>
/// Liga a escolha do usuário à tecla Windows e ao botão Iniciar. Nada é gravado no Windows: com o original escolhido, com um jogo aberto
/// ou com o T9Boost fechado, quem responde é o menu do Windows. Use da linha da interface.
/// </summary>
public sealed class StartMenuController : IDisposable
{
    private readonly AppServices _services;
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private StartLibrary? _library;
    private StartTrigger? _trigger;
    private StartMenuWindow? _window;
    private StartStyle _style;
    private bool _held, _disposed, _animated, _choosing;

    public StartMenuController(AppServices services)
    {
        _services = services;
        HasGame = () => services.Guard.RunningGame is not null;
        services.Settings.Changed += OnSettings;
        services.Guard.Changed += OnGuard;
    }

    /// <summary>A escolha ou a pausa por jogo mudou.</summary>
    public event Action? Changed;

    /// <summary>Substituído só pelo autoteste, que não abre jogos.</summary>
    internal Func<bool> HasGame { get; set; }

    public StartStyle Style => _services.Settings.Current.StartMenu.Style;
    public bool IsHeldByGame => _held && _style != StartStyle.Original;
    internal StartMenuWindow? Window => _window;
    internal bool IsListening => _trigger is { IsActive: true };

    /// <summary>Tempo entre o pedido e o menu na tela, na última abertura.</summary>
    internal TimeSpan LastOpening { get; private set; }

    /// <summary>Aplicativos e fixados. Também usados pelas amostras da página, mesmo com o menu original escolhido.</summary>
    public StartLibrary Library => _library ??= new(_services);

    public void Start() => Follow();

    public void Choose(StartStyle style) => _services.Settings.Update(s => s with { StartMenu = s.StartMenu with { Style = style } });

    public void Toggle()
    {
        if (_window is { IsOpen: true }) _window.Dismiss();
        else Open();
    }

    public void Open()
    {
        if (_style == StartStyle.Original || _disposed) return;
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        if (!Library.IsReady) // Nos primeiros segundos depois de ligar o PC, o do Windows não faz ninguém esperar.
        {
            _ = Library.RefreshAsync();
            StartTrigger.OpenOriginal();
            return;
        }

        Prepare();
        var screen = OverlayPlacement.Choose(Screens.All(), ScreenUnderCursor() ?? "");
        _window!.Open(screen, ButtonIn(screen));
        LastOpening = System.Diagnostics.Stopwatch.GetElapsedTime(started);
        _trigger?.ReadPlaces(); // Lido depois: a abertura não espera, e a próxima já sai do lugar novo.
    }

    public void Close() => _window?.Dismiss();

    /// <summary>Meio do botão Iniciar deste monitor, de onde o menu sai. Nulo enquanto ele não foi localizado.</summary>
    private int? ButtonIn(ScreenArea screen)
    {
        var b = Screens.BoundsOf(screen.Id);
        foreach (var place in _trigger?.Places ?? [])
        {
            var middle = (place.Left + place.Right) / 2;
            if (middle >= b.Left && middle < b.Right && place.Top >= b.Top && place.Top < b.Bottom) return middle;
        }

        return null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _services.Settings.Changed -= OnSettings;
        _services.Guard.Changed -= OnGuard;
        Release();
        _library?.Dispose();
        _library = null;
    }

    internal void Follow()
    {
        if (_disposed) return;
        var (style, held, animated) = (Style, HasGame(), _services.Settings.Current.StartMenu.AlwaysAnimated);
        if (style == _style && held == _held && animated == _animated) return;
        if (style != _style || animated != _animated) Discard();
        (_style, _held, _animated) = (style, held, animated);
        if (style == StartStyle.Original)
        {
            Release();
        }
        else
        {
            if (held) _window?.Dismiss();
            _trigger ??= new(OnRequested, Buttons);
            _trigger.IsPaused = held;
            if (!held) _ = GetReadyAsync();
        }

        Changed?.Invoke();
    }

    /// <summary>Deixa a lista lida, as imagens dos fixados carregadas e a janela pronta antes do primeiro pedido.</summary>
    private async Task GetReadyAsync()
    {
        try
        {
            await Library.RefreshAsync();
            if (_disposed || _style == StartStyle.Original || !Library.IsReady) return;
            await Task.WhenAll(Library.Pinned.Select(p => p.LoadAsync()));
            await _dispatcher.InvokeAsync(() =>
            {
                if (_disposed || _style == StartStyle.Original || _held || _window is not null) return;
                Prepare();
                _window!.Warm();
                _trigger?.ReadPlaces();
            }, DispatcherPriority.ApplicationIdle);
        }
        catch (Exception e)
        {
            LocalLog.Error("Preparação do menu Iniciar.", e); // No próximo pedido ele é montado de novo ou o original abre.
        }
    }

    private void Prepare()
    {
        if (_window is not null) return;
        var model = new StartMenuModel(_services, Library, _style);
        model.CityRequested += () => _services.Widgets.OpenSettings(WidgetKind.Weather);
        model.AppRequested += () => (System.Windows.Application.Current as App)?.ShowWindow();
        model.IconRequested += (keys, name) => _ = ChangeIconAsync(keys, name);
        _window = new(model, PanelGlass.HasEffects);
    }

    /// <summary>Escolhida ou não a imagem, o menu volta: é nele que o usuário estava e vê o resultado.</summary>
    private async Task ChangeIconAsync(IReadOnlyList<string> keys, string name)
    {
        if (_choosing) return;
        _choosing = true;
        try
        {
            if (PickIcon($"Ícone de {name}") is { } file && !await Library.SetIconAsync(keys, file))
                System.Windows.MessageBox.Show("Não foi possível abrir este arquivo como imagem. Escolha um PNG, ICO, SVG, WebP, JPG ou um programa.", "T9Boost", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
            if (!_disposed && !_held && _window is not { IsOpen: true }) Open();
        }
        catch (Exception e)
        {
            LocalLog.Error("Troca de ícone no menu Iniciar.", e);
        }
        finally
        {
            _choosing = false;
        }
    }

    /// <summary>Substituído só pelo autoteste, que não tem quem escolha o arquivo.</summary>
    internal Func<string, string?> PickIcon { get; set; } = title =>
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = title, Filter = CustomIcons.Filter, CheckFileExists = true, DereferenceLinks = false };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    };

    private void OnRequested(bool byMouse) => _dispatcher.BeginInvoke(DispatcherPriority.Send, () =>
    {
        try
        {
            if (_trigger is not { HasGivenUp: true }) Toggle();
        }
        catch (Exception e) // O menu do Windows sempre fica no lugar de um que falhou.
        {
            LocalLog.Error("Abertura do menu Iniciar.", e);
            Discard();
            StartTrigger.OpenOriginal();
        }
        finally
        {
            _trigger?.Answered();
        }
    });

    private void Release()
    {
        _trigger?.Dispose();
        _trigger = null;
        Discard();
    }

    private void Discard()
    {
        if (_window is not { } window) return;
        _window = null;
        window.Dismiss();
        window.Close();
    }

    private static string? ScreenUnderCursor()
    {
        if (!WindowInterop.GetCursorPos(out var at)) return null;
        foreach (var screen in Screens.All())
        {
            var b = Screens.BoundsOf(screen.Id);
            if (at.X >= b.Left && at.X < b.Right && at.Y >= b.Top && at.Y < b.Bottom) return screen.Id;
        }

        return null;
    }

    /// <summary>O botão Iniciar de cada barra, pela acessibilidade do Windows, que acompanha a barra centralizada, a Dock e outros monitores.</summary>
    internal static IReadOnlyList<(int Left, int Top, int Right, int Bottom)> Buttons()
    {
        var found = new List<(int, int, int, int)>();
        try
        {
            foreach (var handle in new[] { "Shell_TrayWnd", "Shell_SecondaryTrayWnd" }.SelectMany(WindowInterop.WindowsOf))
            {
                var bar = AutomationElement.FromHandle(handle);
                if (bar.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "StartButton")) is not { } button) continue;
                var r = button.Current.BoundingRectangle;
                if (!r.IsEmpty) found.Add(((int)r.Left, (int)r.Top, (int)r.Right, (int)r.Bottom));
            }
        }
        catch (Exception e) when (e is ElementNotAvailableException or System.Runtime.InteropServices.COMException or InvalidOperationException or TimeoutException)
        {
            // A barra está sendo refeita: o próximo pedido encontra o botão.
        }

        return found;
    }

    private void OnSettings(AppSettings settings) => _dispatcher.BeginInvoke(Follow);
    private void OnGuard(string? game) => _dispatcher.BeginInvoke(Follow);
}
