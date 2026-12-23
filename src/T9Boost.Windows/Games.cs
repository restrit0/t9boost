using Microsoft.Win32;
using T9Boost.Core.Common;
using T9Boost.Core.Files;
using T9Boost.Core.Games;

namespace T9Boost.Windows;

public static class GameDetector
{
    public static IReadOnlyList<InstalledGame> Installed()
    {
        var games = new List<InstalledGame>();
        try
        {
            if (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) is string steam) games.AddRange(GameLibrary.Steam(Path.GetFullPath(steam)));
            games.AddRange(GameLibrary.Epic(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException)
        {
            LocalLog.Warn($"Detecção de jogos incompleta: {e.Message}");
        }

        return games;
    }
}

/// <summary>Percebe quando um jogo está aberto para suspender análises do próprio T9Boost e adiar atualizações.</summary>
public sealed class ActivityGuard(ProcessProbe processes) : IDisposable
{
    private readonly PauseGate _gate = new();
    private IReadOnlyList<InstalledGame> _games = [];
    private Timer? _timer;

    public PauseGate Gate => _gate;
    public string? RunningGame { get; private set; }
    public event Action<string?>? Changed;

    public void Start(IReadOnlyList<InstalledGame> games, TimeSpan interval)
    {
        _games = games;
        _timer ??= new Timer(_ => Check(), null, TimeSpan.Zero, interval);
    }

    internal void Check()
    {
        string? running;
        try
        {
            var paths = processes.RunningPaths();
            running = _games.FirstOrDefault(g => paths.Any(p => PathGuard.IsInside(p, g.Directory)))?.Name
                ?? (Native.SHQueryUserNotificationState(out var state) == 0 && state == 3 ? "Aplicativo 3D em tela cheia" : null);
        }
        catch (Exception e)
        {
            LocalLog.Error("Verificação de jogos em execução.", e);
            return;
        }

        if (running == RunningGame) return;
        RunningGame = running;
        if (running is null) _gate.Resume();
        else _gate.Pause();
        Changed?.Invoke(running);
    }

    public void Dispose()
    {
        _timer?.Dispose();
        _gate.Resume();
    }
}
