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
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _checks;
    private readonly GameSignals _signals = new();
    private readonly HashSet<string> _recognized = new(PathGuard.Comparer);
    private static readonly string WindowsDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

    /// <summary>Executáveis que o usuário marcou como jogo ou como "não é um jogo".</summary>
    public Func<IReadOnlyList<string>> Added { get; set; } = () => [];
    public Func<IReadOnlyList<string>> Ignored { get; set; } = () => [];

    /// <summary>Processos do jogo atual, do mais ao menos provável de desenhar a imagem.</summary>
    public IReadOnlyList<int> Candidates { get; private set; } = [];

    public PauseGate Gate => _gate;
    public string? RunningGame { get; private set; }

    /// <summary>
    /// Conclui quando já se sabe se há um jogo aberto. São duas verificações, porque o uso da placa de vídeo só existe a partir da segunda.
    /// </summary>
    public Task Ready => _ready.Task;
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
        Update();
        if (++_checks == 2) _ready.TrySetResult();
    }

    private void Update()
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

    /// <summary>
    /// Do sinal mais forte ao mais fraco: escolha do usuário, launchers, nomes conhecidos, lista do Windows e, por fim, o comportamento
    /// do programa em primeiro plano. Assim, um jogo de qualquer origem é reconhecido.
    /// </summary>
    private GameActivity? Detect()
    {
        var ignored = Ignored();
        var running = processes.RunningProcesses().Where(p => p.Path is null || !ignored.Contains(p.Path, PathGuard.Comparer)).ToList();
        var exclusive = Native.SHQueryUserNotificationState(out var state) == 0 && state == 3; // Direct3D em tela cheia exclusiva.
        var windows = ProcessProbe.WindowOwners();
        var foreground = GameSignals.ForegroundProcess();

        var added = Added();
        if (added.Count > 0 && Visible(p => p.Path is not null && added.Contains(p.Path, PathGuard.Comparer)) is { } chosen) return Found(GameSignals.NameOf(chosen[0].Path!), chosen);

        foreach (var game in _games)
            if (running.Where(p => p.Path is not null && PathGuard.IsInside(p.Path, game.Directory)).ToList() is { Count: > 0 } own) return Found(game.Name, own);

        // Daqui em diante exige janela: alguns jogos continuam na bandeja depois de fechados.
        if (Visible(p => KnownGames.Find(p.Image) is not null) is { } known) return Found(KnownGames.Find(known[0].Image)!, known);
        var registered = _signals.Registered();
        if (Visible(p => p.Path is not null && (registered.Contains(p.Path) || _recognized.Contains(p.Path)) && GameHeuristics.CanBeGame(p.Path, WindowsDirectory)) is { } listed)
            return Found(GameSignals.NameOf(listed[0].Path!), listed);

        if (running.FirstOrDefault(p => p.Id == foreground) is { Path: { } path } front && GameHeuristics.CanBeGame(path, WindowsDirectory) && (exclusive || GameSignals.ForegroundCoversMonitor()))
        {
            if (!exclusive && !GameHeuristics.IsLikelyGame(new(path, true, _signals.GpuPercent(front.Id)), WindowsDirectory)) return null;
            _recognized.Add(path); // Continua reconhecido ao alternar para outra janela.
            return Found(GameSignals.NameOf(path), [front]);
        }

        return null;

        List<ProcessProbe.Running>? Visible(Func<ProcessProbe.Running, bool> match) =>
            running.Where(match).ToList() is { Count: > 0 } all && all.Exists(p => windows.Contains(p.Id)) ? [.. all.OrderByDescending(p => p.Id == foreground).ThenByDescending(p => windows.Contains(p.Id))] : null;

        // O que tem janela e ocupa mais memória é o que desenha a imagem. O atual só perde a vez com folga.
        GameActivity Found(string name, IReadOnlyList<ProcessProbe.Running> own)
        {
            var ordered = own.OrderByDescending(p => windows.Contains(p.Id)).ThenByDescending(p => p.Id == Activity?.ProcessId ? p.WorkingSet * 1.5 : p.WorkingSet).ToList();
            Candidates = [.. ordered.Take(4).Select(p => (int)p.Id)];
            return new(name, Candidates[0], exclusive, ordered[0].Path);
        }
    }

    public void Dispose()
    {
        _signals.Dispose();
        _timer?.Dispose();
        _gate.Resume();
    }
}
