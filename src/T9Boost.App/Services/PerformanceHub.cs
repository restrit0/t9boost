using T9Boost.Core.Diagnostics;
using T9Boost.Core.Games;
using T9Boost.Core.Performance;
using T9Boost.Core.Persistence;
using T9Boost.Windows;

namespace T9Boost.App.Services;

/// <summary>Resumo imutável de um sensor de temperatura, pronto para a interface.</summary>
public sealed record SensorState(double? Current, double? Minimum, double? Average, double? Maximum, IReadOnlyList<double> Points, ThermalLevel Level, ThermalLimit? Limit, bool Throttling, bool Alerting)
{
    public static readonly SensorState Empty = new(null, null, null, null, [], ThermalLevel.Unknown, null, false, false);
}

/// <summary>Retrato publicado a cada leitura. O painel e a página de desempenho mostram exatamente os mesmos números.</summary>
public sealed record PerformanceState(LiveSample Sample, FrameSnapshot Frames, GameActivity? Activity, FpsAccess Access, SensorState Cpu, SensorState Gpu)
{
    /// <summary>Quadros do próprio Windows. Só existe sem jogo aberto e nunca entra em <see cref="Frames"/>.</summary>
    public double? DesktopFps { get; init; }
}

public enum FpsAccess
{
    /// <summary>Mede agora, com a permissão do Windows ou pelo processo administrativo.</summary>
    Ready,

    /// <summary>Aguardando a resposta do usuário ao aviso do Windows.</summary>
    Starting,
    NeedsPermission,
    Missing,
}

/// <summary>
/// Liga o monitoramento existente ao painel, à página de desempenho e ao registro de partidas. Não lê sensores por conta própria:
/// apenas assina o <see cref="LiveFeed"/> enquanto houver interessado ou jogo aberto.
/// </summary>
public sealed class PerformanceHub : IDisposable
{
    private readonly LiveFeed _feed;
    private readonly SettingsStore _settings;
    private readonly ActivityGuard _guard;
    private readonly GameMonitor _games;
    private readonly DesktopMonitor _desktop;
    private readonly CpuSensorSession _cpuSensor;
    private readonly FrameCapture _capture;
    private readonly ElevatedFrameSession _frames;
    private readonly Lock _gate = new();
    private readonly ThermalAlert _cpuAlert = new(), _gpuAlert = new();
    private ThermalHistory _cpu = new(), _gpu = new();
    private int _viewers;
    private volatile bool _showsDesktop;
    private readonly Dictionary<object, TimeSpan> _paces = [];
    private TimeSpan? _widgets;
    private bool _attached;
    private volatile bool _benchmarking, _following;

    public PerformanceHub(LiveFeed feed, SettingsStore settings, ActivityGuard guard, FrameCapture capture, ElevatedFrameSession frames, GameSessionStore sessions, CpuSensorSession cpuSensor)
    {
        (_feed, _settings, _guard, _capture, _frames, _cpuSensor) = (feed, settings, guard, capture, frames, cpuSensor);
        _games = new GameMonitor(Source, sessions) { Candidates = () => guard.Candidates };
        _desktop = new(Source);

        IFrameSource? Source() => capture.Access == CaptureAccess.Allowed ? capture : frames.State == FrameSessionState.Running ? frames : null;

        frames.Changed += OnFrames;
        guard.ActivityChanged += OnActivity;
        settings.Changed += OnSettings;
    }

    public PerformanceState? Latest { get; private set; }

    /// <summary>Disparado na linha de execução do monitoramento.</summary>
    public event Action<PerformanceState>? Updated;

    public event Action<string>? Alerted;

    public void AddViewer()
    {
        lock (_gate) _viewers++;
        Attach();
        EnsureCpuSensor();
    }

    public void RemoveViewer()
    {
        lock (_gate) _viewers--;
        Attach();
    }

    /// <summary>O painel flutuante está aberto e mostra o FPS do desktop quando não há jogo.</summary>
    public void ShowDesktop(bool shown)
    {
        _showsDesktop = shown;
        FollowDesktop();
    }

    /// <summary>Com um jogo reconhecido, a medição do desktop para: vale só a do jogo.</summary>
    private void FollowDesktop() => _desktop.Set(_showsDesktop && _guard.Activity is null);

    /// <summary>
    /// Ritmo pedido por quem mostra poucas leituras, como os widgets; nulo quando nada disso está à vista. Vale o mais
    /// rápido entre os pedidos, e o painel, se aberto, manda no ritmo.
    /// </summary>
    public void SetPace(object owner, TimeSpan? interval)
    {
        lock (_gate)
        {
            if (_paces.TryGetValue(owner, out var now) ? now == interval : interval is null) return;
            if (interval is { } wanted) _paces[owner] = wanted;
            else _paces.Remove(owner);
            _widgets = _paces.Count > 0 ? _paces.Values.Min() : null;
        }

        Attach();
        if (interval is not null) EnsureCpuSensor();
    }

    /// <summary>Alguém vai mostrar a temperatura do processador. Quem decide como começar é <see cref="CpuTemperatureSetup.Ensure"/>.</summary>
    public Action? CpuSensorWanted { get; set; }

    /// <summary>Começa a leitura do processador, se habilitada.</summary>
    public void EnsureCpuSensor() => CpuSensorWanted?.Invoke();

    public FpsAccess FpsAccess => _capture.Access switch
    {
        CaptureAccess.Missing => FpsAccess.Missing,
        CaptureAccess.Allowed => FpsAccess.Ready,
        _ => _frames.State switch { FrameSessionState.Running => FpsAccess.Ready, FrameSessionState.Starting => FpsAccess.Starting, _ => FpsAccess.NeedsPermission },
    };

    /// <summary>
    /// Autorizado antes, mas o Windows ainda não aplicou: retoma a medição ao abrir o painel. Só sem jogo aberto e uma vez por abertura do T9Boost.
    /// </summary>
    public async void EnsureFrames()
    {
        await _guard.Ready;
        if (_guard.Activity is null && _frames.State == FrameSessionState.Off && _capture.Access == CaptureAccess.NeedsSignIn) _frames.Start();
    }

    /// <summary>Mede o jogo aberto com todos os detalhes até ser chamado de novo com nulo, mesmo que o painel esteja desligado.</summary>
    public void Benchmark(Action<PresentedFrame>? frame)
    {
        _benchmarking = frame is not null;
        OnActivity(_guard.Activity);
        _games.Benchmark(frame);
    }

    /// <summary>O GPU Boost acompanha a partida mesmo com o painel desligado, pela mesma medição leve de sempre.</summary>
    public void Follow(bool following)
    {
        if (_following == following) return;
        _following = following;
        if (!_settings.Current.Overlay.Enabled) OnActivity(_guard.Activity);
    }

    internal PerformanceState Process(LiveSample sample)
    {
        var options = _settings.Current.Overlay;
        var activity = _games.Activity;
        if (activity is not null) _games.Add(sample);
        _cpu.Add(sample.CpuTemperature);
        _gpu.Add(sample.GpuTemperature);
        var cpuLevel = Thermals.Classify(sample.CpuTemperature, sample.CpuLimit);
        var gpuLevel = Thermals.Classify(sample.GpuTemperature, sample.GpuLimit);
        if (_cpuAlert.Update(sample.CpuTemperature, cpuLevel, options.Alerts, options.CpuAlertCelsius)) Alerted?.Invoke($"Processador a {sample.CpuTemperature:0} °C. Confira a ventilação do gabinete e do cooler.");
        if (_gpuAlert.Update(sample.GpuTemperature, gpuLevel, options.Alerts, options.GpuAlertCelsius)) Alerted?.Invoke($"Placa de vídeo a {sample.GpuTemperature:0} °C. Confira a ventilação do gabinete.");
        return Latest = new(sample, activity is null ? FrameSnapshot.Empty : _games.Frames, activity, FpsAccess,
            State(_cpu, cpuLevel, sample.CpuLimit, sample.CpuThrottling, _cpuAlert), State(_gpu, gpuLevel, sample.GpuLimit, sample.GpuThrottling, _gpuAlert)) { DesktopFps = activity is null && _guard.Activity is null ? _desktop.Fps : null };
    }

    public void Dispose()
    {
        _guard.ActivityChanged -= OnActivity;
        _settings.Changed -= OnSettings;
        _frames.Changed -= OnFrames;
        _desktop.Set(false); // Os dois fecham ao mesmo tempo.
        _games.Dispose();
        _desktop.Dispose();
        _frames.Dispose();
        _cpuSensor.Dispose();
    }

    private static SensorState State(ThermalHistory h, ThermalLevel level, ThermalLimit? limit, bool? throttling, ThermalAlert alert) =>
        new(h.Current, h.Minimum, h.Average, h.Maximum, [.. h.Points], level, limit, throttling == true, alert.IsActive);

    private void OnSample(LiveSample sample) => Updated?.Invoke(Process(sample));

    private void OnFrames()
    {
        _capture.Refresh();
        if (_frames.State == FrameSessionState.Running) _games.Restart(); // Autorizado com o jogo aberto: mede na hora.
        _desktop.Restart();
        // A resposta ao aviso aparece no painel sem esperar a próxima leitura.
        if (Latest is { } latest) Updated?.Invoke(Latest = latest with { Access = FpsAccess });
    }

    private void OnActivity(GameActivity? activity)
    {
        FollowDesktop();
        var wanted = IsRecording ? activity : null;
        if (wanted is not null && wanted.Name != _games.Activity?.Name) (_cpu, _gpu) = (new(), new()); // Cada partida tem as próprias mínimas e máximas.
        _games.Update(wanted);
        Attach();
    }

    private bool IsRecording => _benchmarking || _following || _settings.Current.Overlay.Enabled;

    private void OnSettings(AppSettings settings)
    {
        if (IsRecording != (_games.Activity is not null) && _guard.Activity is not null) OnActivity(_guard.Activity);
        if (!settings.Overlay.ReadCpuTemperature) _cpuSensor.Stop();
        Attach();
    }

    private void Attach()
    {
        lock (_gate)
        {
            var wanted = _viewers > 0 || _widgets is not null || _games.Activity is not null;
            // Sem ninguém olhando, só o registro da partida: metade do ritmo basta.
            var panel = TimeSpan.FromMilliseconds(Math.Clamp(_settings.Current.Overlay.IntervalMs, 500, 5000));
            _feed.BackgroundInterval = _viewers > 0 ? panel : _widgets is not { } widgets ? panel * 2 : _games.Activity is null || widgets < panel * 2 ? widgets : panel * 2;
            if (wanted == _attached) return;
            _attached = wanted;
            if (wanted) _feed.SubscribeBackground(OnSample);
            else _feed.UnsubscribeBackground(OnSample);
        }
    }
}
