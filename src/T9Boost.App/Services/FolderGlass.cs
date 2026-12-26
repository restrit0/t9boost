using System.Windows.Threading;
using T9Boost.Core.Glass;
using T9Boost.Windows.Desktop;
using T9Boost.Windows.Glass;

namespace T9Boost.App.Services;

/// <summary>
/// Mantém as janelas de pastas com o mesmo fundo da barra de tarefas. Sem consulta em intervalos: age quando o vidro muda e quando uma
/// janela passa para a frente, que é o que acontece ao abrir uma pasta. Use sempre da linha da interface.
/// </summary>
public sealed class FolderGlass : IDisposable
{
    /// <summary>O Explorador ainda prepara a janela depois de mostrá-la, e o módulo repinta todas quando a configuração muda.</summary>
    private static readonly TimeSpan[] Rechecks = [TimeSpan.FromMilliseconds(250), TimeSpan.FromMilliseconds(750), TimeSpan.FromSeconds(2)];
    private readonly Func<FolderFill?> _read;
    private readonly DispatcherTimer _recheck = new(DispatcherPriority.Background);
    private ForegroundWatch? _foreground;
    private FolderFill? _fill;
    private int _next, _reading;
    private bool _disposed;

    /// <param name="read">Lê o fundo desejado, fora da linha da interface; nulo quando as pastas não devem ser tocadas.</param>
    public FolderGlass(Func<FolderFill?> read)
    {
        _read = read;
        _recheck.Tick += (_, _) => Paint();
    }

    /// <summary>O fundo que vale para um T9Boost em uso: só com o vidro confirmado pelo Windows e os módulos sendo do T9Boost.</summary>
    public static FolderFill? Wanted(GlassManager manager, GlassSettings settings)
    {
        if (!settings.Enabled || FolderFill.For(settings, WindowsInterface.IsDark) is not { } fill || manager.State is not { Active: true, Suspended: false, Changing: false }) return null;
        var reading = manager.Read(settings);
        // No Windhawk instalado, uma barra já personalizada pelo usuário deixa as pastas com o material do nível.
        var separate = reading.Host == GlassHostKind.Installed && reading.Parts.GetValueOrDefault(GlassPart.Taskbar) == GlassPartStatus.UserOwned;
        return reading.Parts.GetValueOrDefault(GlassPart.Explorer) == GlassPartStatus.Applied && !separate ? fill : null;
    }

    /// <summary>O vidro foi ligado, mudado, suspenso ou desligado.</summary>
    public async Task RefreshAsync()
    {
        var turn = ++_reading;
        var fill = await Task.Run(_read);
        if (_disposed || turn != _reading) return; // Uma leitura mais nova já está a caminho.
        _fill = fill;
        if (fill is null)
        {
            Stop();
            return;
        }

        _foreground ??= new(Begin);
        Begin();
    }

    public void Dispose()
    {
        _disposed = true;
        Stop();
    }

    private void Stop()
    {
        _recheck.Stop();
        _foreground?.Dispose();
        _foreground = null;
    }

    private void Begin()
    {
        _next = 0;
        Paint();
    }

    private void Paint()
    {
        _recheck.Stop();
        if (_fill is not { } fill || !FolderWindows.IsAnyOpen) return;
        FolderWindows.Paint(fill);
        if (_next >= Rechecks.Length) return;
        _recheck.Interval = Rechecks[_next++];
        _recheck.Start();
    }
}
