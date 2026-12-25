using T9Boost.Core.Common;
using T9Boost.Core.Diagnostics;
using T9Boost.Core.Fans;
using T9Boost.Core.Persistence;
using T9Boost.Core.Recovery;
using T9Boost.Windows;
using T9Boost.Windows.Fans;

namespace T9Boost.App.Services;

/// <summary>
/// Fan Boost do lado da interface: escolhe o perfil, acompanha a resposta e avisa. Quem lê a temperatura e escreve a velocidade é o processo
/// administrativo de <see cref="FanServer"/>, que continua trabalhando mesmo se esta janela travar.
/// </summary>
public sealed class FanBoostService : IDisposable
{
    private readonly FanSession _session;
    private readonly PerformanceHub _hub;
    private readonly ActivityGuard _guard;
    private readonly SettingsStore _settings;
    private readonly ChangeStore _changes;
    private readonly CpuBoostService _boost;
    private readonly GamingCooling _gaming = new();
    private readonly CoolingAlerts _alerts = new();
    private readonly SemaphoreSlim _one = new(1, 1);
    private double? _sentGraphics;
    private DateTime _graphicsAt;
    private bool _viewing;

    public FanBoostService(FanSession session, PerformanceHub hub, ActivityGuard guard, SettingsStore settings, ChangeStore changes, CpuBoostService boost)
    {
        (_session, _hub, _guard, _settings, _changes, _boost) = (session, hub, guard, settings, changes, boost);
        boost.FanRequest = () => Processor?.Requested;
        session.Received += OnReceived;
        session.Changed += OnSession;
        hub.Updated += OnUpdated;
    }

    public FanSettings Options => _settings.Current.Fans;
    public FanSessionState State => _session.State;
    public string? Error => _session.Error;

    /// <summary>Situação informada pelo processo administrativo; nula quando ele não está aberto.</summary>
    public CoolingStatus? Status => _session.Current;

    /// <summary>Perfil em vigor.</summary>
    public FanProfile Active => Status?.Profile ?? FanProfile.Bios;
    public bool IsGaming => _gaming.Previous is not null;
    public FanStatus? Processor => Status?.Fans.FirstOrDefault(f => FanNames.RoleOf(f.Name) == FanRole.Processor);
    public IReadOnlyList<FanTestResult> Tests { get; private set; } = [];

    /// <summary>Disparado fora da linha de execução da interface.</summary>
    public event Action? Changed;
    public event Action<string>? Alerted;

    public string NameOf(FanStatus fan) => Options.Of(fan.Id).Label is { Length: > 0 } label ? label : fan.Name;
    public void Save(Func<FanSettings, FanSettings> change) => _settings.Update(s => s with { Fans = change(s.Fans) });

    /// <summary>Programas abertos que também controlam ventoinhas.</summary>
    public static IReadOnlyList<FanConflicts.Conflict> Conflicts() => FanConflicts.Find(System.Diagnostics.Process.GetProcesses().Select(p =>
    {
        using (p) return p.ProcessName;
    }));

    /// <summary>Abre o controle, com a autorização do Windows, se ainda não estiver aberto.</summary>
    public async Task<FanSessionState> OpenAsync()
    {
        if (State is FanSessionState.Running) return State;
        if ((await Task.Run(Conflicts).ConfigureAwait(false)).FirstOrDefault(c => c.Blocks) is { } other) throw new InvalidOperationException($"{other.Name} está aberto e também controla as ventoinhas. Feche-o antes, para os dois não disputarem.");
        return await _session.StartAsync().ConfigureAwait(false);
    }

    /// <summary>Aplica um perfil e só retorna quando a releitura das ventoinhas confirmou ou o prazo acabou.</summary>
    /// <returns>As ventoinhas que passaram a ser controladas.</returns>
    public Task<IReadOnlyList<FanStatus>> ApplyAsync(FanProfile profile, CancellationToken cancellation) => ExclusiveAsync(async () =>
    {
        _gaming.Cancel();
        Save(f => f with { Profile = profile });
        Register();
        Send(profile);
        return await ConfirmAsync(cancellation).ConfigureAwait(false);
    }, cancellation);

    /// <summary>Velocidade máxima. Só há sucesso com ao menos uma ventoinha conferida.</summary>
    public Task<IReadOnlyList<FanStatus>> TurboAsync(int minutes, CancellationToken cancellation) => ExclusiveAsync(async () =>
    {
        var fans = Managed();
        Register();
        Require(_session.Send(new(FanRequest.Turbo) { Fans = [.. fans.Select(f => f.Id)], Minutes = minutes > 0 ? minutes : null }));
        return await ConfirmAsync(cancellation).ConfigureAwait(false);
    }, cancellation);

    public void EndTurbo() => _session.Send(new(FanRequest.EndTurbo));

    /// <summary>Devolve tudo à BIOS e encerra o processo administrativo.</summary>
    /// <returns>As ventoinhas que não confirmaram a devolução.</returns>
    public Task<IReadOnlyList<FanStatus>> RestoreAsync() => ExclusiveAsync(async () =>
    {
        _gaming.Cancel();
        var left = await _session.StopAsync().ConfigureAwait(false);
        if (left.Count == 0) Settle();
        return left;
    }, CancellationToken.None);

    /// <summary>Mede a rotação em cada velocidade. Perto do limite térmico só aumenta, e a proteção do motor vale o tempo todo.</summary>
    public Task<IReadOnlyList<FanTestResult>> TestAsync(IProgress<(string Text, double Percent)> progress, CancellationToken cancellation) => ExclusiveAsync(async () =>
    {
        var fans = Managed();
        var (celsius, limit) = (_hub.Latest?.Sample.CpuTemperature, _hub.Latest?.Sample.CpuLimit?.Celsius);
        if (celsius is not { } now) throw new InvalidOperationException("O teste só roda com a temperatura do processador ativa.");
        var steps = FanTestResult.Allowed(now, limit ?? 85, fans.Min(f => f.Percent ?? 100));
        var read = fans.ToDictionary(f => f.Id, _ => new List<(double, double?)>());
        try
        {
            for (var i = 0; i < steps.Count; i++)
            {
                progress.Report(($"Pedindo {steps[i]:0}% às ventoinhas", 100.0 * i / steps.Count));
                Require(_session.Send(new(FanRequest.Test) { Fans = [.. fans.Select(f => f.Id)], Value = steps[i] }));
                for (var second = 0; second < 8; second++)
                {
                    await Task.Delay(1000, cancellation).ConfigureAwait(false);
                    if (_guard.RunningGame is { } game) throw new InvalidOperationException($"{game} foi aberto. O teste parou.");
                }

                // Vale o que estava em vigor de verdade: a proteção pode ter pedido mais do que o teste.
                foreach (var fan in Status?.Fans.Where(f => read.ContainsKey(f.Id) && f.State is FanState.Controlled or FanState.Stopped or FanState.NoRotation && f.Percent is not null) ?? []) read[fan.Id].Add((fan.Percent!.Value, fan.Rpm));
            }
        }
        finally
        {
            _session.Send(new(FanRequest.EndTest));
        }

        return Tests = [.. fans.Select(f => new FanTestResult(NameOf(f), read[f.Id]))];
    }, cancellation);

    /// <summary>Reenvia o perfil em uso depois de uma mudança nas preferências.</summary>
    public void Refresh()
    {
        if (Status is not { } status) return;
        foreach (var command in Options.Update(status, _hub.Latest?.Sample.CpuLimit?.Celsius, DateTime.UtcNow)) Require(_session.Send(command));
    }

    /// <summary>Na abertura: o T9Boost pode ter sido fechado à força com o controle ativo.</summary>
    /// <returns>Um aviso, se ainda houver o que fazer.</returns>
    public string? Recover(DateTime bootedUtc)
    {
        if (Registered() is not { } change) return null;
        _changes.MarkReverted(change.Id); // Daqui em diante só a BIOS manda, e ela reassume as ventoinhas a cada inicialização.
        return bootedUtc > change.CreatedUtc ? null : "Fan Boost: o T9Boost fechou com o controle das ventoinhas ativo. Elas voltaram para a BIOS ou, se isso não foi possível, ficaram em 100%. Reiniciar o PC garante o padrão.";
    }

    public CoolingView View()
    {
        var a = _boost.Advisor.Averages;
        return new(a.Temperature, a.Load, a.Limit, _hub.Latest?.Sample.Fans.FirstOrDefault(f => f.IsProcessor)?.Rpm, Status) { Tests = Tests, NameOf = NameOf };
    }

    public void Dispose()
    {
        _session.Received -= OnReceived;
        _session.Changed -= OnSession;
        _hub.Updated -= OnUpdated;
        var controlled = _session.State == FanSessionState.Running;
        _session.Dispose();
        if (controlled && Registered() is { } change && _session.State == FanSessionState.Off) _changes.MarkReverted(change.Id);
    }

    private IReadOnlyList<FanStatus> Managed()
    {
        var fans = Options.Managed(Status?.Fans ?? []);
        return fans.Count > 0 ? fans : throw new InvalidOperationException("Nenhuma ventoinha pode ser controlada pelo Windows neste computador. Use as orientações da BIOS, em Avançado.");
    }

    private void Send(FanProfile profile)
    {
        var plan = Options.PlanFor(profile, Managed(), _hub.Latest?.Sample.CpuLimit?.Celsius);
        Require(_session.Send(plan is null ? new(FanRequest.Release) : new(FanRequest.Plan) { Plan = plan }));
    }

    private static void Require(bool sent)
    {
        if (!sent) throw new InvalidOperationException("O controle das ventoinhas não está mais aberto. Tente de novo.");
    }

    private async Task<IReadOnlyList<FanStatus>> ConfirmAsync(CancellationToken cancellation)
    {
        for (var i = 0; ; i++)
        {
            await Task.Delay(500, cancellation).ConfigureAwait(false);
            var status = Status ?? throw new InvalidOperationException(Error ?? "O controle das ventoinhas foi interrompido.");
            if (status.Stopped is { } reason) throw new InvalidOperationException(reason);
            var controlled = status.Fans.Where(f => f.State == FanState.Controlled).ToList();
            if (i >= 5 && (controlled.Count > 0 && !status.Fans.Any(f => f.State == FanState.Applying) || i >= 24)) return controlled;
        }
    }

    private async Task<T> ExclusiveAsync<T>(Func<Task<T>> work, CancellationToken cancellation)
    {
        if (!await _one.WaitAsync(0, cancellation).ConfigureAwait(false)) throw new InvalidOperationException("Já há um pedido às ventoinhas em andamento.");
        try
        {
            return await Task.Run(work, CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            _one.Release();
            Changed?.Invoke();
        }
    }

    private SettingChange? Registered() => _changes.Active().FirstOrDefault(c => c.Kind == ChangeKind.Fans);

    private void Register()
    {
        if (Registered() is null) _changes.Add(ChangeKind.Fans, "Controle das ventoinhas", "Fan Boost", "Controle da BIOS", "Controle do T9Boost");
    }

    private void Settle()
    {
        if (Registered() is { } change) _changes.MarkReverted(change.Id);
    }

    private void OnReceived(CoolingStatus status)
    {
        foreach (var alert in _alerts.Update(status, NameOf, DateTime.UtcNow)) Alerted?.Invoke(alert);
        Changed?.Invoke();
    }

    private void OnSession()
    {
        var running = State == FanSessionState.Running;
        if (running != _viewing)
        {
            // Com o controle ativo, a temperatura da placa de vídeo e o jogo aberto continuam sendo acompanhados sem a janela.
            _viewing = running;
            if (running) _hub.AddViewer();
            else _hub.RemoveViewer();
        }

        if (State is FanSessionState.Off or FanSessionState.Declined or FanSessionState.Failed)
        {
            _gaming.Cancel();
            _hub.EnsureCpuSensor(); // O leitor comum volta, se era usado.
        }

        if (State == FanSessionState.Failed && Error is { } error && Registered() is not null) Alerted?.Invoke(error);
        Changed?.Invoke();
    }

    private void OnUpdated(PerformanceState state)
    {
        if (Status is not { } status) return;
        var now = DateTime.UtcNow;
        if (state.Sample.GpuTemperature is { } graphics && (_sentGraphics is not { } sent || Math.Abs(sent - graphics) >= 1 || now - _graphicsAt > TimeSpan.FromSeconds(8)))
        {
            (_sentGraphics, _graphicsAt) = (graphics, now);
            _session.Send(new(FanRequest.Graphics) { Value = graphics });
        }

        if (!Options.GamingCooling && !IsGaming || _one.CurrentCount == 0) return;
        if (_gaming.Update(Options.GamingCooling && state.Activity is not null, status.Profile, TimeSpan.FromMinutes(Options.GamingMinutes), state.Sample.CpuTemperature, state.Sample.CpuLimit?.Celsius, now) is not { } next) return;
        try
        {
            if (next != FanProfile.Bios) Register();
            Send(next);
        }
        catch (InvalidOperationException e)
        {
            LocalLog.Error("Troca automática do perfil das ventoinhas.", e);
        }
    }
}
