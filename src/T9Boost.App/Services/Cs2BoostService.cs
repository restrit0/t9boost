using System.Diagnostics;
using System.Globalization;
using System.IO;
using T9Boost.Core.Common;
using T9Boost.Core.CpuBoost;
using T9Boost.Core.Cs2;
using T9Boost.Core.Diagnostics;
using T9Boost.Core.Games;
using T9Boost.Core.Performance;
using T9Boost.Core.Persistence;
using T9Boost.Core.Recovery;
using T9Boost.Windows;
using T9Boost.Windows.Cs2;

namespace T9Boost.App.Services;

/// <summary>O que falta para o teste A/B continuar.</summary>
public enum Cs2Stage
{
    None,
    CloseGame,
    OpenGame,
    Measure,

    /// <summary>A mudança provou benefício e espera a decisão do usuário.</summary>
    Decide,
}

/// <param name="Passed">Nulo quando não foi possível conferir agora.</param>
public sealed record Cs2Check(string Name, bool? Passed, string Detail);

public sealed record Cs2Analysis(HardwareInventory Hardware, LiveSample? Now, VideoSettings Video, WindowsGaming Windows, NetworkReport Network, IReadOnlyList<BackgroundProgram> Programs, IReadOnlyList<Cs2Finding> Findings);

/// <summary>
/// CS2 Boost: aplica, mede, compara e desfaz. Só configurações e ferramentas externas ao jogo: o processo dele nunca é aberto para
/// leitura ou escrita. Fora de um teste pedido pelo usuário, reage apenas à abertura e ao fechamento do jogo, sem consultas próprias.
/// </summary>
public sealed class Cs2BoostService : IDisposable
{
    private const string Testing = "Em teste: ";
    private readonly PerformanceHub _hub;
    private readonly ActivityGuard _guard;
    private readonly SettingsStore _settings;
    private readonly Journal _journal;
    private readonly CpuBoostService _cpu;
    private readonly BackgroundPrograms _background;
    private readonly SemaphoreSlim _reacting = new(1, 1), _measuring = new(1, 1);
    private Cs2Installation? _installation;
    private bool _started;
    private readonly HashSet<string> _held = [];
    private volatile bool _playing, _powered, _tooHot, _prepared;

    public Cs2BoostService(AppPaths paths, PerformanceHub hub, ActivityGuard guard, SettingsStore settings, Database database, ChangeStore changes, Journal journal, CpuBoostService cpu, ProcessProbe processes)
    {
        (_hub, _guard, _settings, _journal, _cpu) = (hub, guard, settings, journal, cpu);
        _background = new(processes);
        Store = new(database);
        BackupDirectory = Path.Combine(paths.DataDirectory, "CS2");
        Manager = new(new Dictionary<Cs2Target, ICs2Target>
        {
            [Cs2Target.Video] = new ValveFileTarget(() => Installation?.VideoFile, () => IsRunning(), BackupDirectory), [Cs2Target.Convars] = new ValveFileTarget(LimitFile, () => IsRunning(), BackupDirectory),
            [Cs2Target.Windows] = new WindowsGamingTarget(), [Cs2Target.Session] = new SessionTarget(settings),
        }, changes);
        guard.ActivityChanged += OnActivity;
        hub.Updated += OnUpdated;
    }

    public Cs2Store Store { get; }
    public Cs2SettingsManager Manager { get; }
    public string BackupDirectory { get; }
    public Cs2Settings Settings => _settings.Current.Cs2;

    /// <summary>Trocado no autoteste, que não tem o jogo.</summary>
    internal Func<Cs2Installation?>? Locate { get; set; }
    /// <summary>Encurta as medições no autoteste.</summary>
    internal double Scale { get; set; } = 1;
    internal Func<int, bool> IsForeground { get; set; } = GameProbe.IsForeground;
    internal Func<bool> IsRunning { get; set; } = () => GameProbe.IsRunning;

    public Cs2Installation? Installation => _installation ??= Refresh();

    public Cs2Installation? Refresh() => _installation = Locate is not null ? Locate() : GameProbe.Find(Settings.Executable);

    /// <summary>A situação mudou; pode chegar em qualquer linha de execução.</summary>
    public event Action? Changed;
    public event Action<string>? Announced;

    public VideoSettings Video()
    {
        try
        {
            return Installation?.VideoFile is { } file && File.Exists(file) && ValveDocument.Parse(File.ReadAllBytes(file)) is { } document ? VideoSettings.Of(document) : VideoSettings.Empty;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return VideoSettings.Empty;
        }
    }

    public string? FpsLimit() => Manager.Read(Cs2Target.Convars, SettingKeys.FpsLimit);

    // ---- Abertura, início e fim do jogo

    /// <summary>Na abertura do T9Boost: desfaz o que uma queda deixou pela metade.</summary>
    public async Task<string?> RecoverAsync()
    {
        string? notice = null;
        if (Store.Running() is { } test)
        {
            // O computador pode ter sido reiniciado para continuar o teste, mas não há como saber se as condições são as mesmas.
            Store.Save(test.Close(ExperimentStatus.Interrupted, DateTime.UtcNow));
            notice = test.IsFinal ? "CS2 Boost: a comparação final foi interrompida. As otimizações aprovadas voltaram." : $"CS2 Boost: o teste de {test.Name} foi interrompido, e a mudança em teste foi desfeita.";
        }

        var leftover = Store.Session is not null && !IsRunning();
        _started = true;
        await ReactAsync().ConfigureAwait(false);
        return notice ?? (leftover ? "CS2 Boost: as mudanças temporárias da última partida foram desfeitas." : null);
    }

    private void OnActivity(GameActivity? activity)
    {
        if (_started) _ = ReactAsync();
    }

    /// <summary>Proteção térmica da partida: perto do limite, o perfil Jogos sai na hora. O restante das leituras já é mostrado pelo painel.</summary>
    private void OnUpdated(PerformanceState state)
    {
        if (!_powered || _tooHot || _cpu.ThermalRisk() is null) return;
        _tooHot = true;
        _ = ReactAsync();
    }

    /// <summary>Durante o jogo os avisos esperam: nada cobre a partida.</summary>
    private void Announce(string message)
    {
        LocalLog.Info(message);
        lock (_held)
            if (_playing)
            {
                if (!_held.Contains(message)) _held.Add(message);
                return;
            }

        Announced?.Invoke(message);
    }

    /// <summary>Leva o computador ao estado que a situação atual pede. Pode ser chamado a qualquer momento, quantas vezes for.</summary>
    public async Task ReactAsync()
    {
        await _reacting.WaitAsync().ConfigureAwait(false);
        try
        {
            await Task.Run(async () =>
            {
                var playing = IsRunning();
                if (_playing && !playing) VerifyAcceptance();
                _playing = playing;
                if (!playing)
                {
                    _tooHot = false;
                    List<string> held;
                    lock (_held)
                    {
                        held = [.. _held];
                        _held.Clear();
                    }

                    foreach (var message in held) Announce(message);
                }

                Align(playing);
                await AdvanceQueueAsync().ConfigureAwait(false);
                await SyncSessionAsync(playing).ConfigureAwait(false);
            }).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            LocalLog.Error("CS2 Boost.", e);
            Announce(e is InvalidOperationException ? $"CS2 Boost: {e.Message}" : "CS2 Boost: uma etapa falhou. Os detalhes estão no registro local.");
        }
        finally
        {
            _reacting.Release();
        }

        Changed?.Invoke();
    }

    /// <summary>O jogo fechou e já gravou as próprias configurações: o que ele não aceitou precisa ser dito.</summary>
    private void VerifyAcceptance()
    {
        var different = Manager.Active().SelectMany(Cs2SettingsManager.Edits).DistinctBy(e => (e.Target, e.Key)).Where(e => e.NeedsGameClosed && !Cs2SettingsManager.SameValue(Manager.Read(e.Target, e.Key), e.To)).Select(Cs2SettingsManager.NameOf).ToList();
        if (different.Count > 0) Announce($"CS2 Boost: {string.Join(", ", different)} mudou dentro do jogo e ficou como o jogo gravou.");
    }

    private async Task SyncSessionAsync(bool playing)
    {
        var settings = Settings;
        var active = playing && (settings.Automatic || Store.Running() is not null);
        var session = Store.Session ?? new() { StartedUtc = DateTime.UtcNow };

        var power = active && settings.GamingPower && !_tooHot;
        if (power && !session.PowerApplied)
        {
            // As leituras seguem durante a partida para a proteção térmica, mesmo sem o painel. A primeira pode levar alguns segundos.
            _hub.SetPace(_background, TimeSpan.FromSeconds(2));
            for (var i = 0; i < 20 && _hub.Latest is null; i++) await Task.Delay(250).ConfigureAwait(false);
            if (PowerObstacle() is { } obstacle) Announce($"CS2 Boost: o perfil de energia Jogos não foi usado. {obstacle}");
            else if (_cpu.Profiles.Current().Profile != CpuProfile.Gaming)
            {
                Store.Session = session = session with { PowerApplied = true };
                try
                {
                    await _cpu.Profiles.ApplyAsync(CpuProfile.Gaming, default, "Durante o CS2", measured: false).ConfigureAwait(false);
                }
                catch (InvalidOperationException)
                {
                    Store.Session = session with { PowerApplied = false };
                    throw;
                }
            }
        }
        else if (session.PowerApplied && !power)
        {
            if (_tooHot) Announce("CS2 Boost: o perfil de energia Jogos foi desligado durante a partida, porque o processador chegou perto do limite térmico.");
            // Se o usuário trocou de perfil no meio da partida, a escolha dele fica.
            if (_cpu.Profiles.Current().Profile == CpuProfile.Gaming) await _cpu.Profiles.UndoLastAsync().ConfigureAwait(false);
            Store.Session = session = session with { PowerApplied = false };
        }

        _powered = session.PowerApplied;
        if (!_powered) _hub.SetPace(_background, null);
        var manage = active && settings is { ManageBackground: true, Programs.Count: > 0 };
        if (manage && !_prepared && session.Programs.Count == 0)
        {
            // Uma vez por partida: o que o usuário abrir depois é escolha dele.
            _prepared = true;
            foreach (var note in await _background.PrepareAsync(settings.Programs, program => Store.Session = session = session with { Programs = [.. session.Programs, program] }, TimeSpan.FromSeconds(8), default).ConfigureAwait(false)) Announce($"CS2 Boost: {note}");
        }
        else if (!manage)
        {
            _prepared = false;
            if (session.Programs.Count == 0) return;
            _background.Restore(session.Programs);
            Store.Session = session with { Programs = [] };
        }
    }

    /// <summary>Por que o perfil Jogos não pode ser usado agora; nulo quando pode.</summary>
    public string? PowerObstacle() => _cpu.ThermalRisk() is { } risk ? risk
        : !_cpu.CanReadTemperature ? "A temperatura do processador não está sendo lida, e sem ela não é seguro aumentar o calor."
        : _cpu.Profiles.Current().Profile == CpuProfile.Eco || _cpu.Profiles.MaximumState() < 100 ? "Você limitou o processador de propósito, e o T9Boost não desfaz isso sozinho." : null;

    // ---- Ajustes

    public Task<HardwareInventory> HardwareAsync() => _cpu.HardwareAsync();

    public async Task<Cs2Machine> MachineAsync()
    {
        var hardware = await HardwareAsync().ConfigureAwait(false);
        var gpu = hardware.Gpus.FirstOrDefault(g => g.DrivesPrimaryDisplay) ?? hardware.Gpus.FirstOrDefault();
        var now = await ConditionsAsync("").ConfigureAwait(false);
        var latest = Store.Benchmarks().FirstOrDefault(b => b.Typical is { } t && t.Conditions.ChangesTo(now).Count == 0);
        return new()
        {
            IsNvidia = gpu is not null && Cs2Advisor.IsNvidia(gpu), VideoMemory = gpu?.VideoMemory, MonitorHz = (hardware.Monitors.FirstOrDefault(m => m.IsPrimary) ?? hardware.Monitors.FirstOrDefault())?.CurrentHz,
            ThermalRisk = _cpu.ThermalRisk() is not null, Bottleneck = latest?.Bottleneck?.Kind ?? Bottleneck.Unknown, Measured = latest?.Typical?.Frames,
        };
    }

    /// <summary>Tudo o que ainda pode ser testado, do perfil escolhido aos experimentos.</summary>
    public async Task<IReadOnlyList<Cs2Optimization>> CandidatesAsync()
    {
        var (video, machine, limit) = (Video(), await MachineAsync().ConfigureAwait(false), FpsLimit());
        var profile = Cs2Profiles.Plan(Settings.Profile, video, machine, limit);
        var experiments = Cs2Profiles.Experiments(video, machine, limit, PowerObstacle() is null ? Settings.GamingPower : null, Settings.Programs.Count > 0 ? Settings.ManageBackground : null);
        return [.. profile, .. experiments.Where(e => profile.All(p => p.Id != e.Id))];
    }

    public async Task<SettingChange?> ApplyAsync(string name, IReadOnlyList<SettingEdit> edits)
    {
        RequireNoTest();
        var change = await Task.Run(() => Manager.Apply(name, edits)).ConfigureAwait(false);
        if (change is not null) _journal.RecordAdjustment($"CS2 Boost: {name}", string.Join("\r\n", Cs2SettingsManager.Edits(change).Select(Describe)));
        await ReactAsync().ConfigureAwait(false);
        return change;
    }

    /// <summary>Aplica as mudanças de um perfil, cada uma com o seu registro. Se uma falhar, as desta vez são desfeitas.</summary>
    public async Task ApplyPlanAsync(IReadOnlyList<Cs2Optimization> plan)
    {
        RequireNoTest();
        await Task.Run(() =>
        {
            List<SettingChange> applied = [];
            try
            {
                foreach (var o in plan)
                    if (Manager.Apply(o.Name, o.Edits) is { } change) applied.Add(change);
            }
            catch (InvalidOperationException)
            {
                foreach (var change in Enumerable.Reverse(applied)) Manager.Revert(change);
                throw;
            }

            if (applied.Count > 0) _journal.RecordAdjustment($"CS2 Boost: perfil {Cs2Profiles.NameOf(Settings.Profile)}", string.Join("\r\n", applied.SelectMany(Cs2SettingsManager.Edits).Select(Describe)));
        }).ConfigureAwait(false);
        await ReactAsync().ConfigureAwait(false);
    }

    public async Task<RevertResult> RevertAsync(SettingChange? change)
    {
        ClearQueue();
        // Restaurar vence: uma comparação final em andamento não pode reaplicar o que está sendo desfeito.
        if (Store.Experiments(1) is [{ } test] && (test.Status == ExperimentStatus.Running || test is { IsFinal: true, Kept: false }))
            Store.Save((test.Status == ExperimentStatus.Running ? test.Close(ExperimentStatus.Cancelled, DateTime.UtcNow) : test) with { Kept = test.IsFinal });
        var result = await Task.Run(() => change is null ? Manager.RevertAll() : Manager.Revert(change)).ConfigureAwait(false);
        _journal.RecordAdjustment("CS2 Boost: ajuste desfeito", change is null ? "Todas as configurações voltaram ao original." : change.Name);
        await ReactAsync().ConfigureAwait(false);
        return result;
    }

    public static string Describe(SettingEdit e) => $"{Cs2SettingsManager.NameOf(e)}: {Cs2SettingsManager.LabelOf(e, e.From)} → {Cs2SettingsManager.LabelOf(e, e.To)}";

    // ---- Teste A/B

    public Cs2Experiment? Test => Store.Running() ?? (TestChange is not null ? Store.Experiments(1).FirstOrDefault(IsUndecided) : null);

    private SettingChange? TestChange => Manager.Active().FirstOrDefault(c => c.Name.StartsWith(Testing, StringComparison.Ordinal));

    private static bool IsUndecided(Cs2Experiment e) => e is { Status: ExperimentStatus.Finished, Verdict: Verdict.Beneficial, Kept: false, IsFinal: false };

    public Cs2Stage Stage
    {
        get
        {
            if (Test is not { } test) return Cs2Stage.None;
            if (test.Status != ExperimentStatus.Running) return Cs2Stage.Decide;
            var running = IsRunning();
            if (TestChange is not null != (test.Side == 'B')) return test.NeedsGameClosed && running ? Cs2Stage.CloseGame : Cs2Stage.OpenGame;
            return running ? Cs2Stage.Measure : Cs2Stage.OpenGame;
        }
    }

    public async Task StartTestAsync(Cs2Optimization optimization)
    {
        RequireNoTest();
        Begin(optimization);
        await ReactAsync().ConfigureAwait(false);
    }

    /// <summary>Otimização inteligente: testa uma mudança por vez e só guarda as que o usuário aprovar depois de provadas.</summary>
    public async Task StartQueueAsync(IReadOnlyList<Cs2Optimization> optimizations)
    {
        RequireNoTest();
        _settings.Update(s => s with { Cs2 = s.Cs2 with { Queue = [.. optimizations.Select(o => o.Id)] } });
        await ReactAsync().ConfigureAwait(false);
    }

    /// <summary>O resultado foi obtido neste mesmo computador, com a mesma versão do jogo, do driver e do Windows.</summary>
    public static IReadOnlyList<string> Outdated(Cs2Experiment test, CaptureConditions now) => test.Captures is [.., var last] ? last.Capture.Conditions.ChangesTo(now) : [];

    private void Begin(Cs2Optimization o) =>
        Store.Save(new Cs2Experiment { Id = Guid.NewGuid().ToString("N"), StartedUtc = DateTime.UtcNow, OptimizationId = o.Id, Name = o.Name, Signature = o.Signature, Goal = o.Goal, Edits = o.Edits, Scenario = Settings.Scenario, Options = Settings.Test.Clamped() });

    private void ClearQueue()
    {
        if (Settings.Queue.Count > 0) _settings.Update(s => s with { Cs2 = s.Cs2 with { Queue = [] } });
    }

    private async Task AdvanceQueueAsync()
    {
        if (Settings.Queue.Count == 0 || Test is not null || TestChange is not null) return;
        // O que já foi aprovado muda o que ainda faz sentido testar: a lista é refeita a cada passo.
        var candidates = await CandidatesAsync().ConfigureAwait(false);
        while (Settings.Queue is { Count: > 0 } queue)
        {
            var next = queue[0];
            _settings.Update(s => s with { Cs2 = s.Cs2 with { Queue = [.. queue.Skip(1)] } });
            if (candidates.FirstOrDefault(c => c.Id == next) is not { } optimization) continue;
            Begin(optimization);
            return;
        }
    }

    /// <summary>Tudo como era antes do CS2 Boost, contra todas as mudanças em vigor juntas.</summary>
    public async Task StartFinalAsync()
    {
        RequireNoTest();
        // Do mais novo ao mais antigo: o destino é o do mais novo, e a origem, a do mais antigo.
        List<SettingEdit> edits = [.. Manager.Active().SelectMany(Cs2SettingsManager.Edits).GroupBy(e => (e.Target, e.Key)).Select(g => g.Last() with { To = g.First().To }).Where(e => e.From != e.To && Cs2SettingsManager.SameValue(Manager.Read(e.Target, e.Key), e.To))];
        if (edits.Count == 0) throw new InvalidOperationException("Não há otimizações em vigor para comparar.");
        if (IsRunning() && edits.Exists(e => e.NeedsGameClosed)) throw new InvalidOperationException("Feche o Counter-Strike 2 para começar a comparação final.");
        Store.Save(new Cs2Experiment { Id = Guid.NewGuid().ToString("N"), StartedUtc = DateTime.UtcNow, OptimizationId = "final", Name = "Comparação final", Signature = "final", Goal = TestGoal.Performance, Edits = edits, Scenario = Settings.Scenario, Options = Settings.Test.Clamped(), IsFinal = true });
        await Task.Run(Manager.RevertAll).ConfigureAwait(false);
        await ReactAsync().ConfigureAwait(false);
    }

    /// <summary>Faz as capturas que faltam na etapa atual e, na última, decide.</summary>
    public Task MeasureTestAsync(IProgress<TestProgress> progress, CancellationToken cancellation) => ExclusiveAsync(async () =>
    {
        if (Stage != Cs2Stage.Measure || Store.Running() is not { } test) throw new InvalidOperationException("Este não é o momento de medir: siga o passo indicado.");
        if (test.Side == 'B' && test.Edits.FirstOrDefault(e => !Cs2SettingsManager.SameValue(Manager.Read(e.Target, e.Key), e.To)) is { } refused)
        {
            Store.Save(test with { Status = ExperimentStatus.Finished, FinishedUtc = DateTime.UtcNow, Verdict = Verdict.Incompatible, Summary = $"O jogo não aceitou {Cs2SettingsManager.NameOf(refused)} nesta versão." });
            await ReactAsync().ConfigureAwait(false);
            return;
        }

        var block = test.Block;
        for (var problems = 0; !test.HasAllCaptures && test.Block == block;)
        {
            var title = $"Etapa {block + 1} de {test.Blocks.Count}, captura {test.CapturesPerBlock - test.RemainingInBlock + 1} de {test.CapturesPerBlock}";
            var capture = await CaptureAsync(test.Options, test.Scenario, title, test.RemainingInBlock == test.CapturesPerBlock, progress, cancellation).ConfigureAwait(false);
            test = test.With(capture);
            Store.Save(test);
            if (capture.Problem is { } problem && (++problems == 2 || IsThermal(capture))) throw new InvalidOperationException($"A captura não vale: {problem} As anteriores foram guardadas; meça de novo quando estiver pronto.");
        }

        if (test.HasAllCaptures)
        {
            test = test.Judge(Settings.Criteria.Clamped(), DateTime.UtcNow);
            Store.Save(test);
            _journal.RecordAdjustment($"CS2 Boost: teste de {test.Name}", test.Summary);
        }

        await ReactAsync().ConfigureAwait(false);
    });

    public async Task DecideAsync(bool keep)
    {
        if (Test is not { Status: ExperimentStatus.Finished } test || TestChange is not { } change) return;
        // Recusada, ela deixa de estar indecisa e é desfeita em seguida, ou assim que o jogo fechar.
        Store.Save(keep ? test with { Kept = true } : test with { Verdict = Verdict.NoBenefit, Summary = test.Summary + " Desfeita a seu pedido." });
        if (keep) Manager.Rename(change, test.Name);
        await ReactAsync().ConfigureAwait(false);
    }

    public async Task CancelTestAsync()
    {
        ClearQueue();
        if (Store.Running() is { } test) Store.Save(test.Close(ExperimentStatus.Cancelled, DateTime.UtcNow));
        await ReactAsync().ConfigureAwait(false);
    }

    /// <summary>Aplica ou desfaz a mudança em teste conforme a etapa. O que precisa do jogo fechado espera ele fechar.</summary>
    private void Align(bool playing)
    {
        var change = TestChange;
        var test = Store.Experiments(1) is [var latest] ? latest : null;
        if (test is null || test.Status != ExperimentStatus.Running && !test.IsFinal && (change is null || IsUndecided(test))) return;
        // A comparação final reúne mudanças que já foram aprovadas uma a uma: só uma piora as retira.
        var wanted = test.Status == ExperimentStatus.Running ? test.Side == 'B' : test is { IsFinal: true, Kept: false } && test.Verdict is not (Verdict.Regression or Verdict.Incompatible);
        var settled = test.Status != ExperimentStatus.Running;
        if (settled && test.Kept || playing && test.NeedsGameClosed && (change is not null) != wanted) return;
        if (wanted && change is null)
        {
            var problem = "As configurações já estavam com esses valores.";
            try
            {
                change = Manager.Apply(Testing + test.Name, test.Edits);
            }
            catch (InvalidOperationException e)
            {
                problem = e.Message;
            }

            if (change is null)
            {
                // Sem isto o teste esperaria para sempre por uma mudança que não vai acontecer.
                Store.Save(test with { Status = ExperimentStatus.Finished, FinishedUtc = test.FinishedUtc ?? DateTime.UtcNow, Verdict = settled ? test.Verdict : Verdict.Incompatible, Summary = settled ? test.Summary : problem, Kept = test.IsFinal });
                Announce(settled ? $"CS2 Boost: as otimizações aprovadas não puderam ser reaplicadas. {problem}" : $"CS2 Boost: {test.Name} não pôde ser testada. {problem}");
                return;
            }
        }
        else if (!wanted && change is not null)
        {
            Manager.Revert(change);
            change = null;
        }

        if (!settled || !test.IsFinal) return;
        if (change is not null) Manager.Split(change);
        Store.Save(test with { Kept = true }); // Resolvida: não volta a ser aplicada se o usuário a desfizer depois.
    }

    private void RequireNoTest()
    {
        if (Test is { } test) throw new InvalidOperationException($"Termine ou cancele antes o teste de {test.Name}.");
        if (TestChange is not null) throw new InvalidOperationException("Feche o Counter-Strike 2 para o último teste ser desfeito.");
        if (Store.Experiments(1) is [{ IsFinal: true, Kept: false }]) throw new InvalidOperationException("Feche o Counter-Strike 2 para as otimizações aprovadas voltarem.");
    }

    // ---- Benchmark

    public async Task<Cs2Benchmark> BenchmarkAsync(IProgress<TestProgress> progress, CancellationToken cancellation)
    {
        Cs2Benchmark? result = null;
        await ExclusiveAsync(async () =>
        {
            var started = DateTime.UtcNow;
            List<Cs2Capture> captures = [];
            for (var problems = 0; captures.Count < Cs2Judge.MinimumCaptures;)
            {
                var capture = await CaptureAsync(Settings.Test.Clamped(), Settings.Scenario, $"Captura {captures.Count + 1} de {Cs2Judge.MinimumCaptures}", captures.Count == 0, progress, cancellation).ConfigureAwait(false);
                if (capture.Problem is null) captures.Add(capture);
                else if (++problems == 2 || IsThermal(capture)) throw new InvalidOperationException($"O benchmark parou: {capture.Problem}");
            }

            result = new() { Id = Guid.NewGuid().ToString("N"), StartedUtc = started, Captures = captures };
            var typical = result.Typical!;
            var hardware = await HardwareAsync().ConfigureAwait(false);
            double? limit = double.TryParse(FpsLimit(), NumberStyles.Float, CultureInfo.InvariantCulture, out var fps) ? fps : null;
            result = result with { Bottleneck = BottleneckAnalyzer.Analyze(typical.Frames, typical.Readings, limit, hardware.Monitors.FirstOrDefault(m => m.IsPrimary)?.CurrentHz, Video().Is(VideoOptions.VSync, "1")) };
            Store.Save(result);
        }).ConfigureAwait(false);
        Changed?.Invoke();
        return result!;
    }

    private static bool IsThermal(Cs2Capture capture) => capture.Problem?.Contains("limite térmico", StringComparison.Ordinal) == true;

    /// <summary>Há uma medição em andamento: nada pode mudar o ritmo do jogo agora.</summary>
    public bool IsMeasuring => _measuring.CurrentCount == 0;

    /// <summary>Uma captura avulsa, com as mesmas regras das do benchmark.</summary>
    /// <exception cref="InvalidOperationException">A captura não vale, com o motivo.</exception>
    public async Task<Cs2Capture> MeasureOnceAsync(Cs2TestOptions options, string title, IProgress<TestProgress> progress, CancellationToken cancellation)
    {
        Cs2Capture? capture = null;
        await ExclusiveAsync(async () => capture = await CaptureAsync(options, "GPU Boost", title, first: true, progress, cancellation).ConfigureAwait(false)).ConfigureAwait(false);
        return capture!.Problem is { } problem ? throw new InvalidOperationException($"A medida não vale: {problem}") : capture;
    }

    private async Task ExclusiveAsync(Func<Task> work)
    {
        if (!await _measuring.WaitAsync(0).ConfigureAwait(false)) throw new InvalidOperationException("Já há uma medição em andamento.");
        try
        {
            if (_hub.FpsAccess != FpsAccess.Ready) throw new InvalidOperationException("Permita a medição de FPS primeiro, em Desempenho.");
            _hub.SetPace(this, TimeSpan.FromSeconds(1));
            await Task.Run(work).ConfigureAwait(false);
        }
        finally
        {
            _hub.SetPace(this, null);
            _measuring.Release();
        }
    }

    /// <summary>
    /// Espera o jogo em primeiro plano, aquece e mede. Sair do jogo recomeça o aquecimento; durante a captura, invalida o resultado.
    /// </summary>
    private async Task<Cs2Capture> CaptureAsync(Cs2TestOptions options, string scenario, string title, bool first, IProgress<TestProgress> progress, CancellationToken cancellation)
    {
        var process = GameProbe.ProcessId ?? throw new InvalidOperationException("Abra o Counter-Strike 2 e entre no cenário do teste.");
        FrameCollector? collector = null;
        var samples = new List<LiveSample>();
        var seen = 0L;
        void Frame(PresentedFrame frame)
        {
            if (frame.ProcessId != process) return;
            Volatile.Write(ref seen, Environment.TickCount64);
            Volatile.Read(ref collector)?.Add(frame);
        }

        void Sample(PerformanceState state)
        {
            lock (samples) samples.Add(state.Sample);
        }

        _hub.Benchmark(Frame);
        try
        {
            var warmup = TimeSpan.FromSeconds((first ? options.WarmupSeconds : 8) * Scale);
            var limit = Stopwatch.StartNew();
            var (ready, blind) = (new Stopwatch(), new Stopwatch());
            while (ready.Elapsed < warmup)
            {
                if (!IsForeground(process) && GameProbe.CpuTime(process) is null) throw new InvalidOperationException("O jogo foi fechado.");
                if (limit.Elapsed > TimeSpan.FromMinutes(10)) throw new InvalidOperationException("O jogo não voltou ao primeiro plano. A medição foi cancelada.");
                var focused = IsForeground(process);
                var flowing = Environment.TickCount64 - Volatile.Read(ref seen) < 2500; // Os quadros chegam em blocos de cerca de um segundo.
                if (focused && flowing) ready.Start();
                else ready.Reset();
                if (focused && !flowing) blind.Start();
                else blind.Reset();
                if (blind.Elapsed > TimeSpan.FromSeconds(45)) throw new InvalidOperationException("O Windows não entregou os quadros do jogo. Feche e abra o CS2 e meça de novo.");
                progress.Report(ready.IsRunning ? new($"{title}: aquecendo", 0, warmup - ready.Elapsed) : new(focused ? $"{title}: esperando os quadros do jogo" : $"{title}: volte para o jogo. A medição começa sozinha.", 0, TimeSpan.Zero));
                await Task.Delay(250, cancellation).ConfigureAwait(false);
            }

            System.Media.SystemSounds.Asterisk.Play();
            var conditions = await ConditionsAsync(scenario).ConfigureAwait(false);
            var started = DateTime.UtcNow;
            var usedBefore = GameProbe.CpuTime(process);
            _hub.Updated += Sample;
            var measuring = new FrameCollector();
            Volatile.Write(ref collector, measuring);
            var clock = Stopwatch.StartNew();
            var length = TimeSpan.FromSeconds(options.CaptureSeconds * Scale);
            var kept = true;
            while (clock.Elapsed < length && kept)
            {
                await Task.Delay(250, cancellation).ConfigureAwait(false);
                kept = IsForeground(process);
                lock (samples)
                    if (samples.Count > 0 && samples[^1] is { CpuTemperature: { } celsius, CpuLimit.Celsius: var ceiling } && celsius >= ceiling) break;
                progress.Report(new($"{title}: medindo", 100 * clock.Elapsed / length, length - clock.Elapsed));
            }

            Volatile.Write(ref collector, null);
            clock.Stop();
            var used = GameProbe.CpuTime(process) ?? throw new InvalidOperationException("O jogo foi fechado durante a captura.");
            System.Media.SystemSounds.Asterisk.Play();
            CaptureReadings readings;
            lock (samples) readings = CaptureReadings.Of([.. samples]);
            // O tempo do jogo vem do próprio Windows; o restante do uso total é de outros programas.
            if (readings.CpuPercent is { } total && used - usedBefore is { } own) readings = readings with { OtherCpu = Math.Max(0, total - 100 * own / clock.Elapsed / Environment.ProcessorCount) };
            var frames = measuring.Finish();
            return new() { Id = Guid.NewGuid().ToString("N"), StartedUtc = started, Frames = frames ?? new(), Readings = readings, Conditions = conditions, Problem = Cs2Capture.Validate(frames, measuring.Pauses, length.TotalSeconds, kept, readings) };
        }
        finally
        {
            _hub.Updated -= Sample;
            _hub.Benchmark(null);
        }
    }

    public async Task<CaptureConditions> ConditionsAsync(string scenario)
    {
        var hardware = await HardwareAsync().ConfigureAwait(false);
        var gpu = hardware.Gpus.FirstOrDefault(g => g.DrivesPrimaryDisplay) ?? hardware.Gpus.FirstOrDefault();
        var video = Video();
        return new()
        {
            Processor = hardware.Cpu?.Name ?? "", VideoCard = gpu?.Name ?? "", Driver = gpu?.DriverVersion, Memory = hardware.Memory.Sum(m => m.Capacity), Windows = $"{hardware.Windows.Edition} {hardware.Windows.DisplayVersion} ({hardware.Windows.Build})",
            Game = Installation?.Version, Resolution = video.Resolution, PowerPlan = _cpu.Profiles.PlanName(), Scenario = scenario, Video = video.Values,
        };
    }

    // ---- Diagnóstico

    /// <summary>
    /// Confere neste computador o que os testes do projeto não alcançam: o jogo, os sensores e a captura de verdade. A gravação é
    /// ensaiada em uma cópia; o arquivo do jogo não é tocado.
    /// </summary>
    public async Task<IReadOnlyList<Cs2Check>> ValidateAsync(IProgress<TestProgress> progress, CancellationToken cancellation)
    {
        List<Cs2Check> checks = [];
        var game = Refresh();
        checks.Add(new("Jogo", game is not null, game is null ? "Não encontrado" : $"Versão {game.Version ?? "não informada"}, em {game.Directory}"));
        var video = Video();
        checks.Add(new("Configurações gráficas", video.Values.Count > 0, video.Values.Count == 0 ? "O arquivo não foi encontrado ou tem um formato desconhecido" : $"{VideoOptions.All.Count(o => video[o.Key] is { } v && o.Accepts(v))} de {VideoOptions.All.Count} opções reconhecidas"));
        checks.Add(await Task.Run(Rehearse, cancellation).ConfigureAwait(false));
        checks.Add(new("Limite de FPS", FpsLimit() is null ? null : true, FpsLimit() is { } limit ? limit == "0" ? "Sem limite" : $"{limit} FPS" : "O jogo ainda não gravou um limite. Mude-o uma vez dentro do jogo para o T9Boost poder ajustar"));
        checks.Add(new("Permissão para medir FPS", _hub.FpsAccess == FpsAccess.Ready, _hub.FpsAccess == FpsAccess.Ready ? "Ativa" : "Permita em Desempenho"));
        if (GameProbe.ProcessId is not null && _hub.FpsAccess == FpsAccess.Ready)
            await ExclusiveAsync(async () =>
            {
                var (own, clock) = (Environment.CpuUsage.TotalTime, Stopwatch.StartNew());
                var capture = await CaptureAsync(new() { CaptureSeconds = 15, WarmupSeconds = 5 }, "Validação", "Validação", true, progress, cancellation).ConfigureAwait(false);
                var share = 100 * (Environment.CpuUsage.TotalTime - own) / clock.Elapsed / Environment.ProcessorCount;
                var (f, r) = (capture.Frames, capture.Readings);
                checks.Add(new("Captura do jogo", f.Frames > 0, f.Frames > 0 ? $"{f.Frames} quadros, {f.AverageFps:0} FPS em média{(capture.Problem is { } p ? $". Aviso: {p}" : "")}" : capture.Problem ?? "Sem quadros"));
                checks.Add(new("Caminho até a tela", f.PresentMode is not null, f.PresentMode is null ? "Indisponível" : $"{f.Runtime}, {f.PresentMode}"));
                checks.Add(new("Tempo da placa de vídeo por quadro", f.GpuBusyMs is not null, f.GpuBusyMs is { } busy ? $"{busy:0.00} ms" : "Indisponível"));
                checks.Add(new("Temperatura do processador", r.CpuTemperature is not null, r.CpuTemperature is { } cpu ? $"{cpu:0} °C" : "Indisponível: ative a leitura em CPU Boost"));
                checks.Add(new("Temperatura da placa de vídeo", r.GpuTemperature is not null, r.GpuTemperature is { } gpu ? $"{gpu:0} °C" : "Indisponível"));
                checks.Add(new("Frequência efetiva do processador", r.IsEffectiveClock ? true : null, r.CpuMhz is { } mhz ? $"{mhz:0} MHz{(r.IsEffectiveClock ? "" : ", informada pelo Windows")}" : "Indisponível"));
                checks.Add(new("Consumo do T9Boost durante a captura", share < 2, $"{share:0.0}% do processador"));
            }).ConfigureAwait(false);
        else checks.Add(new("Captura do jogo", null, "Abra o CS2 e repita para conferir a medição de verdade"));
        return checks;
    }

    private Cs2Check Rehearse()
    {
        const string name = "Gravar e desfazer";
        if (Installation?.VideoFile is not { } original) return new(name, null, "Sem o arquivo do jogo");
        var folder = Path.Combine(BackupDirectory, "ensaio");
        try
        {
            Directory.CreateDirectory(folder);
            var copy = Path.Combine(folder, Path.GetFileName(original));
            File.Copy(original, copy, overwrite: true);
            File.SetAttributes(copy, FileAttributes.Normal);
            var before = File.ReadAllBytes(copy);
            var target = new ValveFileTarget(() => copy, () => false, folder);
            var option = VideoOptions.All.FirstOrDefault(o => target.Read(o.Key) is { } v && o.Accepts(v));
            if (option is null) return new(name, false, "Nenhuma opção conhecida no arquivo");
            var value = target.Read(option.Key)!;
            var other = option.Values.Select(v => v.Value).First(v => v != value);
            target.Write(new Dictionary<string, string> { [option.Key] = other });
            var changed = target.Read(option.Key) == other;
            target.Write(new Dictionary<string, string> { [option.Key] = value });
            var restored = File.ReadAllBytes(copy).AsSpan().SequenceEqual(before);
            return new(name, changed && restored, changed && restored ? "Funcionou em uma cópia do arquivo, que voltou idêntica" : "A cópia não voltou ao original: não aplique mudanças");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return new(name, false, e.Message);
        }
        finally
        {
            try
            {
                Directory.Delete(folder, recursive: true); // Criada aqui mesmo, só com a cópia do ensaio.
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                LocalLog.Warn($"Pasta do ensaio: {e.Message}");
            }
        }
    }

    public Task<IReadOnlyList<BackgroundProgram>> ReadProgramsAsync(CancellationToken cancellation) => _background.ReadAsync(TimeSpan.FromSeconds(3), cancellation);

    public async Task<Cs2Analysis> AnalyzeAsync(CancellationToken cancellation)
    {
        Refresh();
        _hub.SetPace(this, TimeSpan.FromSeconds(1));
        try
        {
            var hardware = HardwareAsync();
            var network = NetworkProbe.ReadAsync(30, cancellation);
            var programs = _background.ReadAsync(TimeSpan.FromSeconds(3), cancellation);
            await Task.WhenAll(hardware, network, programs).ConfigureAwait(false);
            var (video, game, now) = (Video(), Installation, _hub.Latest?.Sample);
            var windows = GameProbe.Windows(game?.Executable);
            var machine = await MachineAsync().ConfigureAwait(false);
            List<Cs2Finding> findings = [.. Cs2Advisor.Game(game, video), .. Cs2Advisor.Hardware(hardware.Result, now, game, video), .. Cs2Advisor.Windows(windows, hardware.Result, video, machine.Measured), .. Cs2Advisor.Network(network.Result)];
            return new(hardware.Result, now, video, windows, network.Result, programs.Result, findings);
        }
        finally
        {
            _hub.SetPace(this, null);
        }
    }

    public void Dispose()
    {
        _guard.ActivityChanged -= OnActivity;
        _hub.Updated -= OnUpdated;
        _started = false;
    }

    /// <summary>Só o arquivo em que o jogo já gravou o limite. Sem isso, o valor em uso é o padrão do jogo, que muda entre versões.</summary>
    private string? LimitFile()
    {
        foreach (var file in Installation?.ConvarFiles ?? [])
            try
            {
                if (ValveDocument.Parse(File.ReadAllBytes(file))?[SettingKeys.FpsLimit] is not null) return file;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Tenta o próximo.
            }

        return null;
    }

    /// <summary>Preferências do próprio CS2 Boost, para que também possam ser testadas e desfeitas.</summary>
    private sealed class SessionTarget(SettingsStore settings) : ICs2Target
    {
        public string? Read(string key) => key switch { SettingKeys.GamingPower => settings.Current.Cs2.GamingPower ? "1" : "0", SettingKeys.Background => settings.Current.Cs2.ManageBackground ? "1" : "0", _ => null };

        public void Write(IReadOnlyDictionary<string, string> values) => settings.Update(s => s with
        {
            Cs2 = s.Cs2 with
            {
                GamingPower = values.TryGetValue(SettingKeys.GamingPower, out var power) ? power == "1" : s.Cs2.GamingPower, ManageBackground = values.TryGetValue(SettingKeys.Background, out var background) ? background == "1" : s.Cs2.ManageBackground,
            },
        });
    }
}
