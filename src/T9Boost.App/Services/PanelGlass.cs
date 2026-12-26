using System.Windows.Media;
using System.Windows.Threading;
using T9Boost.Core.Glass;
using T9Boost.Core.Persistence;
using T9Boost.Windows.Glass;

namespace T9Boost.App.Services;

/// <summary>
/// Diz ao painel flutuante qual fundo usar. Lê as preferências do Windows Glass, sem guardar nada próprio, e só refaz a conta quando elas
/// mudam: ao aplicar, desativar, suspender em um jogo ou trocar o tema do Windows. Use da linha da interface.
/// </summary>
public sealed class PanelGlass : IDisposable
{
    private readonly GlassManager _manager;
    private readonly GlassService _glass;
    private readonly SettingsStore _settings;
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private GlassSettings? _editing;
    private GlassSettings _saved;

    public PanelGlass(GlassService glass, SettingsStore settings)
    {
        (_glass, _manager, _settings) = (glass, glass.Manager, settings);
        _saved = settings.Current.Glass;
        Fill = Read();
        glass.Changed += OnChanged;
        settings.Changed += OnSettings;
    }

    /// <summary>Nulo quando o painel usa a aparência original.</summary>
    public PanelFill? Fill { get; private set; }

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
    }

    private void OnChanged() => _dispatcher.BeginInvoke(Refresh);

    private void OnSettings(AppSettings settings) => _dispatcher.BeginInvoke(() =>
    {
        if (_saved == settings.Glass) return; // Outra preferência mudou.
        _saved = settings.Glass;
        Refresh();
    });

    private void Refresh()
    {
        var fill = Read();
        if (fill == Fill) return;
        Fill = fill;
        Changed?.Invoke();
    }

    /// <summary>Sem placa de vídeo, o Windows pinta preto no lugar do desfoque. A cor inteira é a troca que ele mesmo faz nas suas telas.</summary>
    private static bool HasEffects => WindowsInterface.HasEffects && (RenderCapability.Tier >> 16 > 0 || WindowsInterface.ForcesEffects);

    private PanelFill? Read()
    {
        var wanted = _editing ?? _settings.Current.Glass;
        if (!wanted.Enabled) return null;
        var state = _manager.State;
        if (_editing is null && !state.Active) return null;
        // Uma barra que o usuário já personalizava no Windhawk dele não segue os ajustes do T9Boost, e o painel não teria o que copiar.
        if (state.Host == GlassHostKind.Installed && !state.Created.Contains(GlassCatalog.Taskbar.Id)) return null;
        return PanelFill.For(wanted, WindowsInterface.IsTaskbarDark, HasEffects, state.Suspended);
    }
}
