using System.Diagnostics;
using System.IO;
using T9Boost.Core.Common;
using T9Boost.Core.CpuBoost;
using T9Boost.Core.Cs2;
using T9Boost.Core.Diagnostics;
using T9Boost.Core.GpuBoost;
using T9Boost.Core.Persistence;
using T9Boost.Core.Recovery;
using T9Boost.Windows;
using T9Boost.Windows.Cs2;

namespace T9Boost.App.Services;

/// <summary>O que a página mostra. Um número que não foi medido fica nulo.</summary>
/// <param name="Limit">Limite que vale para o jogo agora, relido do driver; zero quando não há.</param>
/// <param name="Prepared">Limite gravado que só vale na próxima abertura do jogo.</param>
public sealed record GpuBoostState(string Status, string Tint, string Detail, int Limit = 0, int Prepared = 0)
{
    public bool IsPlaying { get; init; }

    /// <summary>Médias de quando o jogo estava à frente, para mostrar enquanto ele está em segundo plano, onde o jogo reduz o próprio ritmo.</summary>
    public (double Gpu, double Fps)? Away { get; init; }

    /// <summary>Limite que o jogo aberto não está usando e que o usuário pode fazer valer; zero quando não há o que fazer.</summary>
    public int Advice { get; init; }

    /// <summary>Reabrir o jogo resolve? Falso quando já se mediu que nem assim o driver segura o FPS.</summary>
    public bool ReopeningHelps { get; init; } = true;
    public StabilityReport? Stability { get; init; }
}

public sealed record GpuCheck(string Name, bool? Passed, string Detail);

/// <summary>
/// GPU Boost: segura o FPS do CS2 no maior valor que mantém a placa na meta, só pelo limitador oficial do driver da NVIDIA e só no perfil do
/// jogo. Não lê sensores nem quadros por conta própria: usa os do <see cref="PerformanceHub"/>. Sem o jogo aberto, nada é executado.
/// </summary>
public sealed class GpuBoostService : IDisposable
{
    private const int MaximumFailures = 3;
    private static readonly TimeSpan Pace = TimeSpan.FromSeconds(2);

    private readonly PerformanceHub _hub;
    private readonly ActivityGuard _guard;
    private readonly SettingsStore _settings;
    private readonly ChangeStore _changes;
    private readonly Journal _journal;
    private readonly Cs2BoostService _cs2;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly List<string> _held = [];
    private IFrameLimiter _limiter;
    private string? _machine;

    /// <summary>Jogo aberto agora, e o limite que já estava gravado quando ele abriu. Só vale se a abertura foi vista daqui.</summary>
    private (int Process, int Limit, bool Seen)? _opening;
    private bool _closed;
    private volatile Match? _match;
    private volatile bool _calibrating, _started, _yielding, _disposed;

    public GpuBoostService(IFrameLimiter limiter, PerformanceHub hub, ActivityGuard guard, SettingsStore settings, ChangeStore changes, Journal journal, Cs2BoostService cs2)
    {
        (_limiter, _hub, _guard, _settings, _changes, _journal, _cs2) = (limiter, hub, guard, settings, changes, journal, cs2);
        Manager = new(limiter, changes);
        guard.ActivityChanged += OnActivity;
        hub.Updated += OnUpdated;
        cs2.Changed += OnCs2;
    }

    /// <summary>Uma partida em andamento.</summary>
    private sealed class Match(ControlOptions options, int ceiling, int opened)
    {
        public FrameLimitController Controller { get; } = new(options) { Ceiling = ceiling };
        public SustainableEstimator Estimator { get; } = new(options);
        public MatchStability Stability { get; } = new();
        public CancellationTokenSource Stop { get; } = new();
        public Task Network { get; set; } = Task.CompletedTask;
        public int Ceiling { get; } = ceiling;

        /// <summary>Limite com que o jogo foi aberto.</summary>
        public int Opened { get; set; } = opened;
        public OpeningVerifier? Opening { get; } = opened > 0 ? new(opened) : null;
        public (double Gpu, double Fps)? Known { get; set; }
        public double? FocusedAt { get; set; }

        /// <summary>Limite sugerido ao usuário, e se ele ainda precisa fazer algo.</summary>
        public int Suggested { get; set; }
        public bool NeedsAction { get; set; }

        public LimitVerifier? Verifier { get; set; }

        /// <summary>Por que o controle parou até o fim da partida.</summary>
        public string? Paused { get; set; }
        public double LastTick { get; set; } = double.NegativeInfinity;
        public double RetryAt { get; set; } = double.NegativeInfinity;
        /// <summary>Último limite gravado e confirmado pelo driver.</summary>
        public int Written { get; set; } = opened;
        public int Failures { get; set; }
        public int Ignored { get; set; }

        /// <summary>Última resposta da rede ainda não usada: cada uma conta uma vez só.</summary>
        public MatchTick? Reply;
    }

    public GpuLimitManager Manager { get; private set; }
    public GpuBoostSettings Settings => _settings.Current.Gpu.Clamped();
    public GpuBoostState State { get; private set; } = new("Desligado", "Muted", "");

    /// <summary>A situação mudou; pode chegar em qualquer linha de execução.</summary>
    public event Action? Changed;
    public event Action<string>? Announced;

    // Trocados no autoteste, que não tem uma placa NVIDIA.
    internal Func<PerformanceState, double?> Usage { get; set; } = s => s.Sample.GpuPercent;
    internal ControlOptions Options { get; set; } = new();

    internal void Use(IFrameLimiter limiter)
    {
        _limiter = limiter;
        Manager = new(limiter, _changes);
        _machine = null;
    }

    private static double Now => Environment.TickCount64 / 1000.0;

    private ControlOptions Tuned(int target) => Options with { Target = target };

    /// <summary>Por que o GPU Boost não pode funcionar aqui; nulo quando pode.</summary>
    public string? Problem => _limiter.Unavailable ?? (_cs2.Installation is null ? "O Counter-Strike 2 não foi encontrado. Aponte o cs2.exe em CS2 Boost > Analisar computador." : null);

    // ---- Abertura, início e fim do jogo

    /// <summary>Na abertura do T9Boost: devolve o que ficou aplicado depois de uma queda ou de o PC desligar.</summary>
    public async Task<string?> RecoverAsync()
    {
        var leftover = Manager.Active() is not null && !_cs2.IsRunning();
        _started = true;
        await ReactAsync().ConfigureAwait(false);
        return leftover && Manager.Active() is null ? "GPU Boost: o limite de FPS que tinha ficado aplicado foi devolvido ao original." : null;
    }

    private void OnActivity(Core.Games.GameActivity? activity)
    {
        if (_started) _ = ReactAsync();
    }

    private void OnCs2()
    {
        // Um teste do CS2 Boost começou ou terminou: os dois não mexem no ritmo do jogo ao mesmo tempo.
        if (_started && Settings.Enabled && IsTesting != _yielding) _ = ReactAsync();
    }

    private bool IsTesting => _cs2.Test?.Status == ExperimentStatus.Running;

    /// <summary>Leva o limite ao estado que a situação atual pede. Pode ser chamado a qualquer momento, quantas vezes for.</summary>
    public async Task ReactAsync()
    {
        if (_disposed) return;
        // Desligado, nada é procurado: nem a placa, nem o driver.
        if (Settings.Enabled) await IdentifyAsync().ConfigureAwait(false);
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!_calibrating && !_disposed) await Task.Run(React).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            LocalLog.Error("GPU Boost.", e);
            Announce(e is LimiterException ? $"GPU Boost: {e.Message}" : "GPU Boost: uma etapa falhou. Os detalhes estão no registro local.");
            State = new("Falhou", "Bad", e is LimiterException ? e.Message : "Os detalhes estão no registro local.");
        }
        finally
        {
            _gate.Release();
        }

        Changed?.Invoke();
    }

    /// <summary>O que foi aprendido vale só para esta placa com este driver.</summary>
    private async Task IdentifyAsync()
    {
        if (_machine is null)
        {
            var gpus = (await _cs2.HardwareAsync().ConfigureAwait(false)).Gpus;
            var gpu = gpus.FirstOrDefault(Cs2Advisor.IsNvidia) ?? gpus.FirstOrDefault();
            _machine = $"{gpu?.Name}, {gpu?.DriverVersion}".Replace('|', ' ');
        }

        if (_settings.Current.Gpu.For(_machine) != _settings.Current.Gpu) Save(g => g.For(_machine));
    }

    private void React()
    {
        var (settings, playing) = (Settings, _cs2.IsRunning());
        _yielding = IsTesting;
        var wanted = settings.Enabled && !_yielding && Problem is null;
        if (_match is { } match && (!playing || !wanted)) End(match);
        if (!playing)
        {
            Release();
            (_opening, _closed) = (null, true);
        }
        else if (GameProbe.ProcessId is { } process && _opening?.Process != process)
        {
            _opening = (process, Manager.Active() is null ? 0 : Manager.Current() ?? 0, _closed);
        }

        if (!wanted) TurnOff(settings);
        else if (playing)
        {
            if (_match is null) Begin();
        }
        else Prepare();
    }

    private void TurnOff(GpuBoostSettings settings)
    {
        RestoreOriginal();
        State = !settings.Enabled ? new("Desligado", "Muted", "Nenhum limite é aplicado pelo T9Boost.")
            : _yielding ? new("Em pausa", "Muted", "O CS2 Boost está comparando configurações. O limite volta quando o teste terminar.") : new("Indisponível", "Warn", Problem ?? "");
    }

    /// <summary>Sem o jogo: original de volta. Só o driver que lê o limite na abertura precisa dele gravado antes.</summary>
    private void Prepare()
    {
        var settings = Settings;
        if (settings is { Follows: false, Opens: not false, Limit: > 0 })
        {
            var game = _cs2.Installation!.Executable;
            var ceiling = Manager.Ceiling(game);
            var limit = ceiling > 0 ? Math.Min(settings.Limit, ceiling) : settings.Limit;
            if (Manager.Set(game, limit) == LimitOutcome.ChangedOutside) TellOutside();
            State = new("Pronto", "Good", $"O CS2 vai abrir com o limite de {Manager.Current() ?? 0} FPS.", Prepared: Manager.Current() ?? 0);
            return;
        }

        RestoreOriginal();
        State = new("Esperando o CS2", "Muted", settings.Opens == false ? "O driver não segura o FPS do CS2 neste PC. Com o jogo aberto, a página mostra o limite para você usar nele." : "O controle começa sozinho quando o jogo abrir.");
    }

    private void RestoreOriginal()
    {
        if (Manager.Active() is null) return;
        if (Manager.Restore() == LimitOutcome.ChangedOutside) TellOutside();
        else LocalLog.Info("GPU Boost: limite de FPS devolvido ao original.");
    }

    private void TellOutside() => Announce("GPU Boost: o limite de FPS foi mudado fora do T9Boost, e a sua escolha ficou.");

    private void Begin()
    {
        var (settings, game) = (Settings, _cs2.Installation!.Executable);
        var current = Manager.Current() ?? 0;
        // Com o driver que só lê na abertura, o que está gravado agora pode ser mais novo que o jogo.
        var match = new Match(Tuned(settings.Target), Manager.Ceiling(game), settings.Follows == false ? _opening?.Limit ?? 0 : current) { Written = current };
        match.Controller.Applied(match.Opened, Now);
        _match = match;
        _hub.SetPace(this, Pace);
        _hub.Follow(true);
        match.Network = Task.Run(() => WatchNetworkAsync(match));
        // Começa do último ponto bom, em vez de deixar a placa saturar para descobrir de novo.
        if (settings is { Follows: true, Limit: > 0 } && current == 0) Apply(match, match.Ceiling > 0 ? Math.Min(settings.Limit, match.Ceiling) : settings.Limit);
        State = new("Medindo", "Muted", "Conhecendo a partida.", match.Controller.Limit) { IsPlaying = true };
    }

    private void End(Match match)
    {
        Leave(match);
        if (match.Paused is not null) return;
        var settings = Settings;
        var next = settings.Follows switch { true => match.Controller.Limit, false => match.Estimator.Next(match.Opened, match.Ceiling) ?? settings.Limit, _ => settings.Limit };
        if (next != settings.Limit) Save(g => g with { Limit = next });
    }

    private void Leave(Match match)
    {
        _match = null;
        match.Stop.Cancel();
        _hub.Follow(false);
        _hub.SetPace(this, null);
    }

    // ---- Durante a partida

    private void OnUpdated(PerformanceState state)
    {
        if (_match is null || _calibrating || !_gate.Wait(0)) return;
        _ = Task.Run(() =>
        {
            try
            {
                if (_match is { } match && !_calibrating) Tick(match, state);
            }
            catch (Exception e)
            {
                LocalLog.Error("GPU Boost, durante a partida.", e);
            }
            finally
            {
                _gate.Release();
            }

            Changed?.Invoke();
        });
    }

    private void Tick(Match match, PerformanceState state)
    {
        var now = Now;
        if (now - match.LastTick < 0.9) return;
        match.LastTick = now;
        // Fora do jogo, ou com o CS2 Boost medindo, as leituras não descrevem a partida.
        var playing = !_cs2.IsMeasuring && state.Activity?.ProcessId is { } process && _cs2.IsForeground(process);
        // Ao voltar para o jogo, as primeiras leituras ainda são do ritmo reduzido de segundo plano.
        match.FocusedAt = playing ? match.FocusedAt ?? now : null;
        if (now - match.FocusedAt < Options.SettleSeconds) playing = false;
        var (gpu, fps) = playing ? (Usage(state), state.Frames.Current) : (null, null);
        if (playing) match.Stability.Add((Interlocked.Exchange(ref match.Reply, null) ?? new(now)) with { Seconds = now, Gpu = gpu, Fps = fps });

        if (match.Verifier is { IsDone: false } verifier)
        {
            verifier.Add(now, fps);
            if (verifier.Follows is { } follows) Conclude(match, follows);
        }

        match.Estimator.Add(gpu, fps);
        var decision = match.Controller.Add(now, gpu, fps);
        if (decision is not null && match.Paused is null && Settings.Follows != false && match.Verifier is null or { IsDone: true } && now >= match.RetryAt) Apply(match, decision!.Limit);
        if (match.Controller is { Gpu: { } usage, Fps: { } rate }) match.Known = (usage, rate);
        CheckOpening(match, fps);
        Advise(match, decision);
        Describe(match, gpu, fps, state);
    }

    /// <summary>O jogo abriu com o limite gravado: o FPS medido diz se ele vale mesmo.</summary>
    private void CheckOpening(Match match, double? fps)
    {
        if (match.Opening is not { Obeys: null } opening || Settings.Follows != false) return;
        opening.Add(fps);
        if (opening.Obeys is not { } obeys) return;
        LocalLog.Info($"GPU Boost: aberto com o limite de {match.Opened} FPS, o jogo {(obeys ? "obedece" : "não obedece")}.");
        if (obeys)
        {
            if (Settings.Opens != true) Save(g => g with { Opens = true });
            return;
        }

        (match.Suggested, match.NeedsAction, match.Opened) = (match.Opened, true, 0);
        match.Controller.Applied(0, Now);
        if (_opening is not { Seen: true }) return; // O T9Boost abriu depois do jogo: o limite pode ter sido gravado com ele já aberto.
        Save(g => g with { Opens = false });
        RestoreOriginal();
        match.Written = 0;
    }

    /// <summary>Quando o driver não muda o jogo aberto, o T9Boost diz o que falta, com o limite calculado para esta cena.</summary>
    private void Advise(Match match, LimitDecision? decision)
    {
        if (Settings.Follows != false || match.Paused is not null) return;
        if (decision is { Reason: LimitReason.Saturated })
        {
            var sustainable = decision.Sustainable(Tuned(Settings.Target), match.Ceiling);
            if (match.Suggested == 0 || sustainable < match.Suggested * 0.97) match.Suggested = sustainable;
            match.NeedsAction = true;
        }
        else if (match.Suggested > 0 && match.Controller.Fps <= match.Suggested * 1.03 && match.Controller.Gpu <= Settings.Target + Options.Tolerance) match.NeedsAction = false;
    }

    /// <summary>Um sim basta. Um não precisa se repetir, porque uma cena que muda na hora errada parece um não.</summary>
    private void Conclude(Match match, bool follows)
    {
        match.Ignored = follows ? 0 : match.Ignored + 1;
        if (follows ? Settings.Follows == true : match.Ignored < 2) return;
        // Sem obediência, o último limite gravado já serve para a próxima abertura.
        Save(g => g with { Follows = follows, Limit = follows ? g.Limit : match.Written });
        LocalLog.Info($"GPU Boost: o jogo aberto {(follows ? "obedece" : "não obedece")} a uma mudança de limite neste driver.");
        if (follows) return;
        (match.Suggested, match.NeedsAction) = (match.Written, true);
        match.Controller.Applied(match.Opened, Now);
        Announce("GPU Boost: este driver só lê o limite quando o jogo abre. A partir da próxima abertura, o CS2 já começa com ele.");
    }

    private void Apply(Match match, int limit)
    {
        var previous = match.Controller.Limit;
        try
        {
            if (Manager.Set(_cs2.Installation!.Executable, limit) == LimitOutcome.ChangedOutside)
            {
                match.Paused = "O limite foi mudado fora do T9Boost. A sua escolha vale até o fim desta partida.";
                match.Controller.Applied(0, Now);
                TellOutside();
                return;
            }

            (match.Failures, match.Written) = (0, limit);
            match.Controller.Applied(limit, Now);
            match.Verifier = new(previous, limit, Now);
            LocalLog.Info($"GPU Boost: limite de {(previous == 0 ? "nenhum" : previous)} para {limit} FPS.");
        }
        catch (LimiterException e)
        {
            LocalLog.Error("GPU Boost: limite não aplicado.", e);
            match.RetryAt = Now + Options.DriverRetrySeconds;
            if (++match.Failures < MaximumFailures) return;
            match.Paused = $"{e.Message} O controle parou nesta partida.";
            Announce($"GPU Boost: {match.Paused}");
            match.Controller.Applied(0, Now);
            try
            {
                RestoreOriginal();
            }
            catch (LimiterException again)
            {
                LocalLog.Error("GPU Boost: a volta ao original será tentada de novo ao fechar o jogo.", again);
            }
        }
    }

    private void Describe(Match match, double? gpu, double? fps, PerformanceState state)
    {
        var (settings, control) = (Settings, match.Controller);
        var (follows, average) = (settings.Follows, control.Gpu ?? gpu);
        var limit = follows == false ? match.Opened : control.Limit;
        var full = average > settings.Target + Options.Tolerance;
        var held = limit > 0 && (control.Fps ?? fps) is { } rate && rate >= limit * 0.97 && rate <= limit * 1.06;
        var byHand = follows == false && !match.NeedsAction && match.Suggested > 0 && (control.Fps ?? fps) >= match.Suggested * 0.97;
        var advice = follows == false && match.NeedsAction ? match.Suggested : 0;
        var prepared = follows == false && settings.Opens != false && match.Written != limit ? match.Written : 0;
        var report = match.Stability.Report(settings.Target);
        if (match.Paused is null && state.Access == FpsAccess.Ready && !_cs2.IsMeasuring && gpu is null && match.Known is { } known)
        {
            State = State with { Limit = limit, Prepared = prepared, IsPlaying = true, Away = known, Advice = advice, ReopeningHelps = settings.Opens != false, Stability = report, Detail = "O jogo está em segundo plano. Os números são de quando ele estava à frente." };
            return;
        }

        var (status, tint, detail) =
            match.Paused is { } paused ? ("Parado", "Warn", paused)
            : state.Access != FpsAccess.Ready ? ("Sem FPS", "Warn", "Permita a medição de FPS para o controle funcionar.")
            : _cs2.IsMeasuring ? ("Em pausa", "Muted", "O CS2 Boost está medindo.")
            : gpu is null || fps is null ? ("Medindo", "Muted", state.Activity?.ProcessId is not { } process || !_cs2.IsForeground(process) ? "O controle espera você voltar para o jogo." : gpu is null ? "A placa de vídeo ainda não informou o uso." : "Esperando os quadros do jogo.")
            : control.IsAtMinimum ? ("Saturada", "Bad", "A placa fica cheia mesmo com pouco FPS. Reduza os gráficos em CS2 Boost.")
            : full && follows == false ? ("Saturada", "Warn", $"Placa em {average:0}%, acima da meta de {settings.Target}%.")
            : full || match.Verifier is { IsDone: false } || limit > 0 && (control.Fps ?? fps) > limit * 1.06 ? ("Ajustando", "Accent", full ? $"Placa em {average:0}%, acima da meta de {settings.Target}%." : "Conferindo se o jogo obedeceu ao limite.")
            : byHand ? ("Estável", "Good", $"O jogo está no limite sugerido, com a placa em {average:0}%.")
            : held ? ("Estável", "Good", $"O limite mantém a placa em {average:0}%.")
            : ("Com folga", "Good", $"Placa em {average:0}%. {(limit > 0 ? "O FPS está abaixo do limite por outro motivo." : "Nenhum limite é preciso agora.")}");
        State = new(status, tint, detail, limit, prepared) { IsPlaying = true, Advice = advice, ReopeningHelps = settings.Opens != false, Stability = report };
    }

    private static async Task WatchNetworkAsync(Match match)
    {
        try
        {
            using var router = new RouterProbe();
            using var drivers = new DriverLoadProbe();
            using var timer = new PeriodicTimer(Pace);
            while (await timer.WaitForNextTickAsync(match.Stop.Token).ConfigureAwait(false))
            {
                var reply = await router.ReadAsync(match.Stop.Token).ConfigureAwait(false);
                match.Reply = new(0) { RouterMs = reply.RouterMs, RouterLost = reply.RouterLost, ProviderMs = reply.ProviderMs, DriverPercent = drivers.Read() };
            }
        }
        catch (OperationCanceledException)
        {
            // Fim da partida.
        }
        catch (Exception e)
        {
            LocalLog.Error("GPU Boost: leitura da rede encerrada.", e); // O controle da placa não depende dela.
        }
    }

    // ---- Pedidos do usuário

    public async Task SetEnabledAsync(bool enabled)
    {
        Save(g => g with { Enabled = enabled });
        _journal.RecordAdjustment(enabled ? "GPU Boost ligado" : "GPU Boost desligado", enabled ? $"Meta de {Settings.Target}% de uso da placa." : "O limite de FPS original foi devolvido.");
        await ReactAsync().ConfigureAwait(false);
    }

    public async Task SetTargetAsync(int target)
    {
        if (target == Settings.Target) return;
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            // A partida recomeça com a meta nova, a partir do limite que já está em vigor.
            if (_match is { } match) End(match);
            Save(g => (g with { Target = target }).Clamped());
        }
        finally
        {
            _gate.Release();
        }

        await ReactAsync().ConfigureAwait(false);
    }

    /// <summary>Tudo como antes do GPU Boost, inclusive o que ele aprendeu.</summary>
    public async Task<LimitOutcome> RestoreAsync()
    {
        var outcome = LimitOutcome.Done;
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_match is { } match) End(match);
            Save(g => g with { Enabled = false, Limit = 0, Follows = null, Opens = null, Before = null, Comparison = null });
            outcome = await Task.Run(Manager.Restore).ConfigureAwait(false);
            _journal.RecordAdjustment("GPU Boost: configurações originais", outcome == LimitOutcome.Done ? "O limite de FPS do CS2 voltou ao que era." : "O limite havia sido mudado fora do T9Boost e ficou como está.");
        }
        finally
        {
            _gate.Release();
        }

        await ReactAsync().ConfigureAwait(false);
        return outcome;
    }

    /// <summary>
    /// Mede a cena sem limite, procura o maior FPS que cabe na meta, mede de novo com ele e só o mantém se a fluidez não piorar.
    /// </summary>
    /// <returns>O resultado, pronto para o usuário.</returns>
    public async Task<string> CalibrateAsync(IProgress<TestProgress> progress, CancellationToken cancellation)
    {
        if (Problem is { } problem) throw new InvalidOperationException(problem);
        if (!Settings.Enabled) throw new InvalidOperationException("Ligue o GPU Boost primeiro.");
        if (IsTesting) throw new InvalidOperationException("Termine ou cancele antes o teste do CS2 Boost.");
        if (_match is null) await ReactAsync().ConfigureAwait(false);
        if (_match is not { } match) throw new InvalidOperationException("Abra o Counter-Strike 2 e entre em uma cena pesada, sempre a mesma.");
        await _gate.WaitAsync(cancellation).ConfigureAwait(false);
        _calibrating = true;
        _gate.Release();
        _hub.SetPace(this, TimeSpan.FromSeconds(1));
        var finished = false;
        try
        {
            State = State with { Status = "Calibrando", Tint = "Accent", Detail = "Fique no jogo, na mesma cena, até o segundo som." };
            Changed?.Invoke();
            var result = await Task.Run(() => Settings.Follows == false ? CalibrateReopeningAsync(match, progress, cancellation) : CalibrateLiveAsync(match, progress, cancellation), cancellation).ConfigureAwait(false);
            _journal.RecordAdjustment("GPU Boost: calibração", result);
            finished = true;
            return result;
        }
        finally
        {
            // Cancelada ou com falha, a procura não deixa um limite pela metade.
            if (!finished) await Task.Run(TryRestore, CancellationToken.None).ConfigureAwait(false);
            Leave(match);
            _calibrating = false;
            await ReactAsync().ConfigureAwait(false);
        }
    }

    private void TryRestore()
    {
        try
        {
            RestoreOriginal();
        }
        catch (LimiterException e)
        {
            LocalLog.Error("GPU Boost: a volta ao original será tentada de novo.", e);
        }
    }

    private async Task<string> CalibrateLiveAsync(Match match, IProgress<TestProgress> progress, CancellationToken cancellation)
    {
        var (settings, game) = (Settings, _cs2.Installation!.Executable);
        var options = Tuned(settings.Target);
        RestoreOriginal();
        var before = await MeasureAsync(match, 0, "Sem o limite", progress, cancellation).ConfigureAwait(false);
        var search = new CalibrationSearch(options, match.Ceiling);
        if (before.Gpu is not { } usage) throw new InvalidOperationException("A placa de vídeo não informou o uso durante a medida.");
        var limit = search.Next(0, usage, before.Fps);
        if (limit is null)
        {
            Save(g => g with { Limit = 0, Before = null, Comparison = null });
            return $"Nesta cena a placa fica em {usage:0}%, dentro da meta: nenhum limite é preciso. O controle continua atento e entra se ela saturar.";
        }

        for (var step = 1; limit is { } trying; step++)
        {
            Set(game, trying);
            var (gpu, fps) = await SampleAsync($"Procurando o melhor limite: {trying} FPS", step, progress, cancellation).ConfigureAwait(false);
            if (step == 1 && fps > trying * 1.04)
            {
                (gpu, fps) = await SampleAsync("Conferindo se o jogo obedece", step, progress, cancellation).ConfigureAwait(false);
                if (fps > trying * 1.04)
                {
                    Save(g => g with { Follows = false, Limit = trying, Before = before, Comparison = null });
                    return $"Este driver só lê o limite quando o jogo abre. O de {trying} FPS já ficou pronto: feche e abra o CS2, volte para a mesma cena e calibre de novo para comparar.";
                }
            }

            if (step == 1 && fps >= trying * 0.97) Save(g => g with { Follows = true });
            limit = search.Next(trying, gpu, fps);
        }

        if (search.Best is not { } best) throw new InvalidOperationException("A placa saturou até com pouco FPS nesta cena. Reduza os gráficos em CS2 Boost e calibre de novo.");
        Set(game, best);
        var after = await MeasureAsync(match, best, $"Com o limite de {best} FPS", progress, cancellation).ConfigureAwait(false);
        return Decide(before, after, best);
    }

    /// <summary>O driver só lê o limite na abertura do jogo: cada lado da comparação é uma abertura.</summary>
    private async Task<string> CalibrateReopeningAsync(Match match, IProgress<TestProgress> progress, CancellationToken cancellation)
    {
        var (settings, options) = (Settings, Tuned(Settings.Target));
        var measure = await MeasureAsync(match, match.Opened, match.Opened == 0 ? "Sem o limite" : $"Com o limite de {match.Opened} FPS", progress, cancellation).ConfigureAwait(false);
        if (measure.Gpu is not { } usage) throw new InvalidOperationException("A placa de vídeo não informou o uso durante a medida.");
        var next = new CalibrationSearch(options, match.Ceiling).Next(match.Opened, usage, measure.Fps);
        if (match.Opened == 0 && settings.Opens == false)
        {
            if (next is not { } typed) return $"Nesta cena a placa fica em {usage:0}%, dentro da meta: nenhum limite é preciso.";
            Save(g => g with { Limit = typed });
            return $"Nesta cena a placa fica em {usage:0}% com {measure.Fps:0} FPS. O limite indicado é de {typed} FPS, pelo próprio jogo: no console dele, digite fps_max {typed}.";
        }

        if (match.Opened == 0)
        {
            Save(g => g with { Limit = next ?? 0, Before = next is null ? null : measure, Comparison = null });
            return next is { } first ? $"O limite de {first} FPS já ficou pronto: feche e abra o CS2, volte para a mesma cena e calibre de novo para comparar." : $"Nesta cena a placa fica em {usage:0}%, dentro da meta: nenhum limite é preciso.";
        }

        var limit = next ?? match.Opened;
        var result = settings.Before is { } before ? Decide(before, measure, limit) : $"Com {match.Opened} FPS de limite, a placa fica em {usage:0}%.";
        if (settings.Before is null) Save(g => g with { Limit = limit });
        return next is null || !Settings.Enabled ? result : $"{result} O limite passa a {limit} FPS na próxima abertura do jogo.";
    }

    private string Decide(GpuMeasure before, GpuMeasure after, int limit)
    {
        var comparison = new GpuComparison(DateTime.UtcNow, before, after);
        if (comparison.Verdict == GpuVerdict.Worse)
        {
            // O que não melhora não fica: volta ao original e desliga, até o usuário querer tentar de novo.
            RestoreOriginal();
            Save(g => g with { Enabled = false, Limit = 0, Before = null, Comparison = comparison });
            return comparison.Summary;
        }

        Save(g => g with { Limit = limit, Before = null, Comparison = comparison });
        return comparison.Summary;
    }

    private void Set(string game, int limit)
    {
        ObjectDisposedException.ThrowIf(_disposed, this); // O T9Boost está fechando e já devolveu o limite.
        if (Manager.Set(game, limit) == LimitOutcome.ChangedOutside) throw new InvalidOperationException("O limite foi mudado fora do T9Boost durante a calibração. A sua escolha ficou.");
    }

    /// <summary>Uma captura completa, com a rede e o uso da placa no mesmo período.</summary>
    private async Task<GpuMeasure> MeasureAsync(Match match, int limit, string title, IProgress<TestProgress> progress, CancellationToken cancellation)
    {
        var stability = new MatchStability();
        List<(double Seconds, double Gpu)> usage = [];
        void Collect(PerformanceState state)
        {
            var (now, gpu) = (Now, Usage(state));
            lock (usage)
            {
                if (gpu is { } value) usage.Add((now, value));
                stability.Add((Interlocked.Exchange(ref match.Reply, null) ?? new(now)) with { Seconds = now, Gpu = gpu, Fps = state.Frames.Current });
            }
        }

        _hub.Updated += Collect;
        try
        {
            var options = new Cs2TestOptions { CaptureSeconds = 20, WarmupSeconds = 8 };
            var capture = await _cs2.MeasureOnceAsync(options, title, progress, cancellation).ConfigureAwait(false);
            lock (usage)
            {
                var during = usage.Where(u => Now - u.Seconds <= capture.Frames.Seconds + 1).ToList();
                return GpuMeasure.Of(limit, capture.Frames, capture.Readings with { GpuPercent = during.Count > 0 ? during.Average(u => u.Gpu) : null }, stability.Report());
            }
        }
        finally
        {
            _hub.Updated -= Collect;
        }
    }

    /// <summary>Médias de alguns segundos com o jogo à frente, depois de o limite novo se acomodar.</summary>
    private async Task<(double Gpu, double Fps)> SampleAsync(string title, int step, IProgress<TestProgress> progress, CancellationToken cancellation)
    {
        const int needed = 6;
        List<(double Gpu, double Fps)> samples = [];
        void Collect(PerformanceState state)
        {
            if (state.Activity?.ProcessId is not { } process || !_cs2.IsForeground(process) || Usage(state) is not { } gpu || state.Frames.Current is not { } fps) return;
            lock (samples) samples.Add((gpu, fps));
        }

        progress.Report(new(title, Math.Min(95, 10 * step), TimeSpan.Zero));
        await Task.Delay(TimeSpan.FromSeconds(4), cancellation).ConfigureAwait(false);
        var limit = Stopwatch.StartNew();
        _hub.Updated += Collect;
        try
        {
            while (true)
            {
                lock (samples)
                    if (samples.Count >= needed) return (samples.Average(s => s.Gpu), samples.Average(s => s.Fps));
                if (!_cs2.IsRunning()) throw new InvalidOperationException("O jogo foi fechado.");
                if (limit.Elapsed > TimeSpan.FromMinutes(2)) throw new InvalidOperationException("O jogo não voltou ao primeiro plano ou não entregou quadros. A calibração foi cancelada.");
                await Task.Delay(250, cancellation).ConfigureAwait(false);
            }
        }
        finally
        {
            _hub.Updated -= Collect;
        }
    }

    // ---- Diagnóstico

    /// <summary>
    /// Confere neste computador o que os testes do projeto não alcançam. Com o jogo fechado, grava um limite no perfil dele, relê e devolve.
    /// </summary>
    public async Task<IReadOnlyList<GpuCheck>> ValidateAsync(CancellationToken cancellation)
    {
        await IdentifyAsync().ConfigureAwait(false);
        List<GpuCheck> checks = [new("Placa e driver", _limiter.Unavailable is null, _limiter.Unavailable ?? _machine!)];
        if (_limiter.Unavailable is null && _cs2.Installation is { } game)
        {
            await _gate.WaitAsync(cancellation).ConfigureAwait(false);
            try
            {
                checks.AddRange(await Task.Run(() => Rehearse(game.Executable), cancellation).ConfigureAwait(false));
            }
            finally
            {
                _gate.Release();
            }
        }
        else if (_cs2.Installation is null) checks.Add(new("Jogo", false, "Não encontrado. Aponte o cs2.exe em CS2 Boost."));

        checks.Add(new("Mudança com o jogo aberto", Settings.Follows, Settings.Follows switch { true => "Comprovada pelo FPS medido", false => "Este driver só lê o limite na abertura do jogo", _ => "Ainda não comprovada: calibre com o jogo aberto" }));
        if (Settings.Opens is { } opens) checks.Add(new("Limite com que o jogo abre", opens, opens ? "Comprovado pelo FPS medido" : "O jogo não obedeceu ao driver: use o limite do próprio jogo"));
        _hub.AddViewer();
        try
        {
            using var router = new RouterProbe();
            using var drivers = new DriverLoadProbe();
            var replies = new List<RouterReply>();
            for (var i = 0; i < 10; i++)
            {
                replies.Add(await router.ReadAsync(cancellation).ConfigureAwait(false));
                await Task.Delay(200, cancellation).ConfigureAwait(false);
            }

            var sample = _hub.Latest?.Sample;
            checks.Add(new("Uso da placa", sample?.GpuPercent is not null, sample?.GpuPercent is { } gpu ? $"{gpu:0}% agora" : "A placa não informou"));
            checks.Add(new("Medição de FPS", _hub.FpsAccess == FpsAccess.Ready, _hub.FpsAccess == FpsAccess.Ready ? "Ativa" : "Permita nesta página"));
            var load = drivers.Read();
            var home = replies.Where(r => r.RouterMs is not null).Select(r => r.RouterMs!.Value).ToList();
            checks.Add(new("Roteador", home.Count > 0 ? true : null, home.Count > 0 ? $"{home.Average():0.0} ms, {home.Count} de {replies.Count} respostas" : "Não responde a este teste"));
            var provider = replies.Where(r => r.ProviderMs is not null).Select(r => r.ProviderMs!.Value).ToList();
            checks.Add(new("Provedor", provider.Count > 0 ? true : null, provider.Count > 0 ? $"{provider.Average():0.0} ms" : "Não responde a este teste"));
            checks.Add(new("Carga dos drivers", load is not null ? true : null, load is { } busy ? $"Até {busy:0.0}% de um núcleo" : "Indisponível"));
        }
        finally
        {
            _hub.RemoveViewer();
        }

        return checks;
    }

    private List<GpuCheck> Rehearse(string game)
    {
        const string name = "Gravar, conferir e devolver";
        try
        {
            var before = _limiter.Read(game);
            List<GpuCheck> checks = [new("Perfil do jogo", true, $"{before.Profile ?? "Nenhum; será criado"}. Limite atual: {(before.Effective == 0 ? "nenhum" : $"{before.Effective} FPS")}")];
            if (_cs2.IsRunning() || Manager.Active() is not null)
            {
                checks.Add(new(name, null, _cs2.IsRunning() ? "Feche o CS2 e repita" : "O limite do T9Boost já está gravado e confirmado"));
                return checks;
            }

            var trial = before.Effective == 240 ? 241 : 240;
            Manager.Set(game, trial);
            var written = _limiter.Read(game).Own == trial;
            Manager.Restore();
            var after = _limiter.Read(game);
            var restored = after == before;
            checks.Add(new(name, written && restored, written && restored ? "O driver aceitou, confirmou e voltou ao original" : $"O driver não voltou igual: era {before.Effective}, ficou {after.Effective}"));
            return checks;
        }
        catch (LimiterException e)
        {
            TryRestore();
            return [new(name, false, e.Message)];
        }
    }

    // ---- Avisos e fim

    /// <summary>Durante o jogo os avisos esperam: nada cobre a partida.</summary>
    private void Announce(string message)
    {
        LocalLog.Info(message);
        lock (_held)
            if (_match is not null)
            {
                if (!_held.Contains(message)) _held.Add(message);
                return;
            }

        Announced?.Invoke(message);
    }

    private void Release()
    {
        List<string> held;
        lock (_held)
        {
            held = [.. _held];
            _held.Clear();
        }

        foreach (var message in held) Announced?.Invoke(message);
    }

    private void Save(Func<GpuBoostSettings, GpuBoostSettings> change) => _settings.Update(s => s with { Gpu = change(s.Gpu) });

    /// <summary>Do desinstalador, sem o restante do aplicativo.</summary>
    internal static void RestoreForUninstall(AppPaths paths)
    {
        if (!File.Exists(paths.DatabaseFile)) return;
        new GpuLimitManager(new NvidiaLimiter(), new(new Database(paths.DatabaseFile))).Restore();
    }

    /// <summary>Fechar o T9Boost também devolve o limite: sem ele, ninguém o ajustaria.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _guard.ActivityChanged -= OnActivity;
        _hub.Updated -= OnUpdated;
        _cs2.Changed -= OnCs2;
        var held = _gate.Wait(TimeSpan.FromSeconds(5));
        if (_match is { } match)
        {
            End(match);
            match.Network.Wait(TimeSpan.FromSeconds(2));
        }

        if (_started) TryRestore();
        if (held) _gate.Release();
    }
}
