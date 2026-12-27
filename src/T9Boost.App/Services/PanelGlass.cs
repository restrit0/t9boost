using System.Windows.Threading;
using T9Boost.Core.Games;
using T9Boost.Core.Glass;
using T9Boost.Core.Persistence;
using T9Boost.Windows;
using T9Boost.Windows.Cs2;
using T9Boost.Windows.Desktop;
using T9Boost.Windows.Glass;

namespace T9Boost.App.Services;

/// <summary>
/// Diz ao painel flutuante qual fundo usar. Lê as preferências do Windows Glass, sem guardar nada próprio, e só refaz a conta quando elas
/// mudam: ao aplicar, desativar, trocar o tema do Windows ou quando um jogo passa para a frente ou sai dela. Use da linha da interface.
/// </summary>
public sealed class PanelGlass : IDisposable
{
    private readonly GlassManager _manager;
    private readonly GlassService _glass;
    private readonly SettingsStore _settings;
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly ActivityGuard _guard;
    private ForegroundWatch? _front;
    private GlassSettings? _editing;
    private GlassSettings _saved;

    public PanelGlass(GlassService glass, SettingsStore settings, ActivityGuard guard)
    {
        (_glass, _manager, _settings, _guard) = (glass, glass.Manager, settings, guard);
        GameProcesses = () => _guard.Activity is null ? [] : _guard.Candidates;
        _saved = settings.Current.Glass;
        Fill = Read();
        FollowFront();
        glass.Changed += OnChanged;
        settings.Changed += OnSettings;
        guard.ActivityChanged += OnActivity;
    }

    /// <summary>Nulo quando o painel usa a aparência original.</summary>
    public PanelFill? Fill { get; private set; }

    /// <summary>O desfoque está parado porque há um jogo na frente. Com o jogo atrás de outra janela, o painel volta a ter o vidro inteiro.</summary>
    public bool IsHeldByGame { get; private set; }

    /// <summary>Processos do jogo aberto. Trocado no autoteste.</summary>
    internal Func<IReadOnlyList<int>> GameProcesses { get; set; }

    public event Action? Changed;

    /// <summary>Mostra no painel um ajuste que ainda está sendo escolhido ou aplicado na página. Nulo volta ao que está em vigor.</summary>
    public void Preview(GlassSettings? editing)
    {
        if (_editing == editing) return;
        _editing = editing;
        Refresh();
    }

    public void Dispose()
    {
        _glass.Changed -= OnChanged;
        _settings.Changed -= OnSettings;
        _guard.ActivityChanged -= OnActivity;
        _front?.Dispose();
        _front = null;
    }

    private void OnActivity(GameActivity? activity) => OnChanged();

    private void OnChanged() => _dispatcher.BeginInvoke(Refresh);

    private void OnSettings(AppSettings settings) => _dispatcher.BeginInvoke(() =>
    {
        if (_saved == settings.Glass) return; // Outra preferência mudou.
        _saved = settings.Glass;
        Refresh();
    });

    private void Refresh()
    {
        var held = IsHeldByGame;
        IsHeldByGame = false;
        var fill = Read();
        FollowFront();
        if (fill == Fill && held == IsHeldByGame) return;
        Fill = fill;
        Changed?.Invoke();
    }

    /// <summary>Só com os efeitos suspensos interessa saber qual janela está na frente. O aviso vem do Windows, sem consultas em intervalos.</summary>
    private void FollowFront()
    {
        if (_manager.State.Suspended) _front ??= new(OnChanged);
        else
        {
            _front?.Dispose();
            _front = null;
        }
    }

    /// <summary>Sem placa de vídeo, o Windows pinta preto no lugar do desfoque. A cor inteira é a troca que ele mesmo faz nas suas telas.</summary>
    internal static bool HasEffects => WindowsInterface.HasEffects && (GraphicsCard.Exists || WindowsInterface.ForcesEffects);

    private PanelFill? Read()
    {
        var wanted = _editing ?? _settings.Current.Glass;
        if (!wanted.Enabled) return null;
        var state = _manager.State;
        if (_editing is null && !state.Active) return null;
        // Uma barra que o usuário já personalizava no Windhawk dele não segue os ajustes do T9Boost, e o painel não teria o que copiar.
        if (state.Host == GlassHostKind.Installed && !state.Created.Contains(GlassCatalog.Taskbar.Id)) return null;
        IsHeldByGame = state.Suspended && GameProcesses().Any(GameProbe.IsForeground);
        return PanelFill.For(wanted, WindowsInterface.IsTaskbarDark, HasEffects, IsHeldByGame);
    }
}
