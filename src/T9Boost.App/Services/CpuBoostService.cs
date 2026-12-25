using T9Boost.Core.Common;
using T9Boost.Core.CpuBoost;
using T9Boost.Core.Diagnostics;
using T9Boost.Core.Games;
using T9Boost.Core.Performance;
using T9Boost.Windows;

namespace T9Boost.App.Services;

/// <summary>O que a otimização inteligente mediu e decidiu.</summary>
public sealed record TuningOutcome(OptimizationRecord? Applied, BenchmarkResult Before, BenchmarkResult? After, string Message);

/// <summary>
/// CPU Boost: perfis, testes e histórico. Aproveita o monitoramento que já existe, sem ler sensores por conta própria, e só mantém
/// algo em execução durante um teste pedido pelo usuário.
/// </summary>
public sealed class CpuBoostService : IDisposable
{
    private readonly PerformanceHub _hub;
    private readonly ActivityGuard _guard;
    private readonly HardwareProbe _probe;
    private readonly CpuSensorSession _sensor;
    private readonly CpuTestRunner _runner = new(new CpuLoad(CpuAffinity.Pin), Environment.ProcessorCount, SystemProbe.HardwareErrorsSince);
    private readonly SemaphoreSlim _one = new(1, 1);
    private Task<HardwareInventory>? _hardware;

    public CpuBoostService(PerformanceHub hub, ActivityGuard guard, HardwareProbe probe, CpuSensorSession sensor, Core.Persistence.Database database, Core.Recovery.ChangeStore changes)
    {
        (_hub, _guard, _probe, _sensor) = (hub, guard, probe, sensor);
        Store = new CpuBoostStore(database);
        Profiles = new PowerProfileManager(new WindowsPowerSchemes(), changes, Store, LoadedClock.MeasureAsync);
        hub.Updated += OnUpdated;
        guard.ActivityChanged += OnActivity;
    }

    public CpuBoostStore Store { get; }
    public PowerProfileManager Profiles { get; }
    public MetricHistory History { get; } = new();
    public ThermalAdvisor Advisor { get; } = new();

    /// <summary>Velocidade que o Fan Boost pede à ventoinha do processador.</summary>
    internal Func<double?>? FanRequest { get; set; }

    /// <summary>Com o processador perto do limite, nenhum ajuste que gere mais calor é aplicado.</summary>
    /// <returns>O motivo da recusa, ou nulo se não há risco agora.</returns>
    public string? ThermalRisk() => Advisor.Averages is var a && Core.Fans.FanAdvisor.IsAtRisk(a.Temperature, a.Limit)
        ? $"O processador está a {a.Temperature:0} °C, perto do limite de {a.Limit:0} °C. Este ajuste gera mais calor: resolva a refrigeração antes, em Fan Boost." : null;

    /// <summary>Encurta os testes no autoteste da interface.</summary>
    internal double Scale { get; set; } = 1;

    public bool CanReadTemperature => _sensor.State == CpuSensorState.Running && _hub.Latest?.Sample.CpuTemperature is not null;

    /// <summary>Lido uma vez: o hardware não muda com o computador ligado.</summary>
    public Task<HardwareInventory> HardwareAsync() => _hardware is { IsFaulted: false } known ? known : _hardware = _probe.ReadAsync();

    /// <summary>Na abertura: conclui o que ficou pela metade. Retorna um aviso para cada coisa encontrada.</summary>
    public async Task<IReadOnlyList<string>> RecoverAsync()
    {
        List<string> notices = [];
        try
        {
            if (await Profiles.UndoUnprovenAsync().ConfigureAwait(false)) notices.Add("CPU Boost: um ajuste ainda em teste foi desfeito, porque o T9Boost fechou antes de comprovar o resultado.");
            await Task.Run(Profiles.CleanUp).ConfigureAwait(false);
        }
        catch (InvalidOperationException e)
        {
            LocalLog.Error("Recuperação do CPU Boost.", e);
        }

        foreach (var test in await Task.Run(() => Store.CloseInterrupted(SystemProbe.HardwareErrorsSince)).ConfigureAwait(false))
            notices.Add(test.HardwareErrors > 0 ? "O teste de estabilidade foi interrompido e o Windows registrou erro de hardware. Desfaça o último ajuste de BIOS." : "O último teste de estabilidade não terminou. Se o PC travou ou reiniciou, desfaça o último ajuste de BIOS.");
        return notices;
    }

    public Task<BenchmarkResult> BenchmarkAsync(BenchmarkKind kind, IProgress<TestProgress> progress, CancellationToken cancellation) => ExclusiveAsync(kind == BenchmarkKind.Thermal, async () =>
    {
        var result = await MeasureAsync(kind, progress, cancellation).ConfigureAwait(false);
        Store.Save(result);
        return result;
    }, cancellation);

    public Task<StabilityResult> StabilityAsync(TimeSpan duration, IProgress<TestProgress> progress, CancellationToken cancellation) => ExclusiveAsync(true, async () =>
    {
        var plan = Profiles.PlanName();
        var result = await _runner.StabilityAsync(Store.BeginStability(duration, plan), duration, plan, progress, cancellation).ConfigureAwait(false);
        Store.Save(result);
        return result;
    }, cancellation);

    /// <summary>
    /// Mede, pede autorização com o resultado em mãos, aplica, mede de novo e só mantém o que provou o benefício. Qualquer outra saída,
    /// inclusive cancelar ou abrir um jogo, devolve o perfil de antes.
    /// </summary>
    public Task<TuningOutcome?> TuneAsync(TuningGoal goal, Func<BenchmarkResult, IReadOnlyList<CpuProfile>, Task<bool>> authorize, IProgress<TestProgress> progress, CancellationToken cancellation) =>
        ExclusiveAsync(goal == TuningGoal.Cooler, async () =>
        {
            progress.Report(new("Observando em repouso", 0, TimeSpan.Zero));
            await Task.Delay(TimeSpan.FromSeconds(10 * Scale), cancellation).ConfigureAwait(false);
            var before = await MeasureAsync(BenchmarkKind.Full, progress, cancellation).ConfigureAwait(false);
            Store.Save(before);
            // Quem mais precisa de menos calor pode nem terminar o teste inicial: o caminho direto precisa ser dito.
            if (before.Stop == StopReason.Temperature) return new TuningOutcome(null, before, null, "O processador chegou perto do limite térmico já no teste inicial, e a carga parou. Nada foi alterado. Aplique o perfil Eco em Perfis e verifique a refrigeração: cooler bem preso, poeira e curva das ventoinhas.");
            if (!before.IsComplete) return new TuningOutcome(null, before, null, Describe(before.Stop) ?? "O teste inicial não terminou.");
            if (before.Errors > 0) return new(null, before, null, "O processador errou cálculos no teste inicial. Nada foi alterado: procure a causa antes de otimizar.");
            var current = Profiles.Current().Profile;
            var candidates = AutoTuning.Candidates(goal).Where(p => p != current).ToList();
            if (candidates.Count == 0) return new(null, before, null, "O perfil para este objetivo já está em uso.");
            if (!await authorize(before, candidates).ConfigureAwait(false)) return null;

            BenchmarkResult? after = null;
            var reason = "";
            foreach (var profile in candidates)
            {
                progress.Report(new($"Aplicando o perfil {PowerProfiles.NameOf(profile)}", 0, TimeSpan.Zero));
                var record = await Profiles.ApplyAsync(profile, cancellation, PowerProfileManager.Proving).ConfigureAwait(false);
                var keep = false;
                try
                {
                    // Volta à temperatura de partida: comparar um processador frio com um quente não prova nada.
                    await CoolAsync(before.Conditions.StartTemperature, progress, cancellation).ConfigureAwait(false);
                    after = await MeasureAsync(BenchmarkKind.Full, progress, cancellation).ConfigureAwait(false);
                    Store.Save(after);
                    var decision = AutoTuning.Judge(goal, before, after);
                    reason = decision.Reason;
                    if (keep = decision.Keep && after.IsComplete) return new(record, before, after, decision.Reason);
                    cancellation.ThrowIfCancellationRequested();
                    if (after.Stop != StopReason.None) break;
                }
                finally
                {
                    if (!keep) await Profiles.UndoLastAsync(CancellationToken.None).ConfigureAwait(false);
                    Profiles.Annotate(record.Id, keep ? $"Mantido. {reason}" : $"Desfeito. {(reason.Length > 0 ? reason : "O teste não terminou.")}");
                }
            }

            return new(null, before, after, $"Nada foi mantido. {reason}");
        }, cancellation);

    public static string? Describe(StopReason reason) => reason switch
    {
        StopReason.Temperature => "Interrompido por temperatura. A carga do T9Boost parou e nenhum outro programa foi fechado.", StopReason.SensorLost => "Interrompido: a temperatura deixou de ser lida.",
        StopReason.GameStarted => "Interrompido porque um jogo foi aberto.", StopReason.Cancelled => "Cancelado.", _ => null,
    };

    public void Dispose()
    {
        _hub.Updated -= OnUpdated;
        _guard.ActivityChanged -= OnActivity;
        _runner.Stop(StopReason.Cancelled);
    }

    private async Task<BenchmarkResult> MeasureAsync(BenchmarkKind kind, IProgress<TestProgress> progress, CancellationToken cancellation)
    {
        progress.Report(new("Conferindo as condições", 0, TimeSpan.Zero));
        var samples = new List<LiveSample>();
        void Collect(PerformanceState s)
        {
            lock (samples) samples.Add(s.Sample);
        }

        _hub.Updated += Collect;
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(4), cancellation).ConfigureAwait(false);
        }
        finally
        {
            _hub.Updated -= Collect;
        }

        // O jogo pode ter sido aberto entre uma etapa e outra, quando não há carga para interromper.
        if (_guard.RunningGame is { } game) throw new InvalidOperationException($"{game} foi aberto. O teste não começou.");
        var hardware = await HardwareAsync().ConfigureAwait(false);
        TestConditions conditions;
        lock (samples)
            conditions = new(hardware.Cpu?.Name ?? "Processador", Environment.ProcessorCount, SystemProbe.OnBattery(), samples.Average(s => s.CpuPercent), samples.LastOrDefault()?.CpuTemperature, Profiles.PlanName());
        return await _runner.BenchmarkAsync(kind, conditions, progress, cancellation, Scale).ConfigureAwait(false);
    }

    private async Task CoolAsync(double? target, IProgress<TestProgress> progress, CancellationToken cancellation)
    {
        progress.Report(new("Esperando o processador esfriar", 0, TimeSpan.Zero));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        do await Task.Delay(TimeSpan.FromSeconds(2), cancellation).ConfigureAwait(false);
        while (clock.Elapsed < TimeSpan.FromSeconds(15 * Scale) || target is { } wanted && _hub.Latest?.Sample.CpuTemperature > wanted + 4 && clock.Elapsed < TimeSpan.FromSeconds(120 * Scale));
    }

    private async Task<T> ExclusiveAsync<T>(bool requiresTemperature, Func<Task<T>> work, CancellationToken cancellation)
    {
        if (!await _one.WaitAsync(0, cancellation).ConfigureAwait(false)) throw new InvalidOperationException("Já há um teste do processador em andamento.");
        try
        {
            if (_guard.RunningGame is { } game) throw new InvalidOperationException($"Feche {game} antes de testar o processador.");
            if (SystemProbe.OnBattery() == true) throw new InvalidOperationException("Ligue o computador na tomada antes de testar.");
            if (requiresTemperature && !CanReadTemperature) throw new InvalidOperationException("Este teste só roda com a temperatura do processador ativa, para poder parar antes de esquentar demais.");
            _hub.AddViewer(); // Mantém as leituras mesmo se a janela for minimizada: elas são a proteção do teste.
            try
            {
                return await Task.Run(work, CancellationToken.None).ConfigureAwait(false);
            }
            finally
            {
                _hub.RemoveViewer();
            }
        }
        finally
        {
            _one.Release();
        }
    }

    internal void OnUpdated(PerformanceState state)
    {
        History.Add(state.Sample, FanRequest?.Invoke());
        Advisor.Add(state.Sample);
        _runner.Add(state.Sample);
    }

    private void OnActivity(GameActivity? activity)
    {
        if (activity is not null) _runner.Stop(StopReason.GameStarted);
    }
}
