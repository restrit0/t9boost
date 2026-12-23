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
    public GameActivity? Activity { get; private set; }
    public event Action<GameActivity?>? ActivityChanged;
    public event Action<string?>? Changed;

    public void Start(IReadOnlyList<InstalledGame> games, TimeSpan interval)
    {
        _games = games;
        _timer ??= new Timer(_ => Check(), null, TimeSpan.Zero, interval);
    }

    internal void Check()
    {
        GameActivity? activity;
        try
        {
            activity = Detect();
        }
        catch (Exception e)
        {
            LocalLog.Error("Verificação de jogos em execução.", e);
            return;
        }

        if (activity == Activity) return;
        Activity = activity;
        ActivityChanged?.Invoke(activity);
        if (activity?.Name == RunningGame) return;
        RunningGame = activity?.Name;
        if (RunningGame is null) _gate.Resume();
        else _gate.Pause();
        Changed?.Invoke(RunningGame);
    }

    private GameActivity? Detect()
    {
        var running = processes.RunningProcesses();
        var exclusive = Native.SHQueryUserNotificationState(out var state) == 0 && state == 3; // Direct3D em tela cheia exclusiva.
        foreach (var game in _games)
            if (running.Where(p => p.Path is not null && PathGuard.IsInside(p.Path, game.Directory)).ToList() is { Count: > 0 } own)
                return new(game.Name, Renderer(own), exclusive);

        // Exige janela: alguns jogos continuam na bandeja depois de fechados.
        var known = running.Where(p => KnownGames.Find(p.Image) is not null).ToList();
        if (known.Count > 0)
        {
            var windows = ProcessProbe.WindowOwners();
            if (known.Where(p => windows.Contains(p.Id)).ToList() is { Count: > 0 } visible) return new(KnownGames.Find(visible[0].Image)!, Renderer(visible), exclusive);
        }

        if (!exclusive) return null;
        return new("Aplicativo 3D em tela cheia", Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out var id) != 0 ? (int)id : null, true);
    }

    /// <summary>Entre os processos do jogo, o que tem janela e ocupa mais memória é o que desenha a imagem. O atual só perde a vez com folga.</summary>
    private int Renderer(IReadOnlyList<ProcessProbe.Running> own)
    {
        if (own.Count == 1) return (int)own[0].Id;
        var windows = ProcessProbe.WindowOwners();
        return (int)own.OrderByDescending(p => windows.Contains(p.Id)).ThenByDescending(p => p.Id == Activity?.ProcessId ? p.WorkingSet * 1.5 : p.WorkingSet).First().Id;
    }

    public void Dispose()
    {
        _timer?.Dispose();
        _gate.Resume();
    }
}
