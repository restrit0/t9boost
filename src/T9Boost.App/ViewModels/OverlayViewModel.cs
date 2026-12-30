using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using T9Boost.App.Services;
using T9Boost.Core.Common;
using T9Boost.Core.Diagnostics;
using T9Boost.Core.Performance;
using T9Boost.Core.Persistence;
using T9Boost.Windows;

namespace T9Boost.App.ViewModels;

/// <summary>Um indicador de temperatura. As propriedades só avisam a tela quando o texto ou a cor realmente mudam.</summary>
public sealed partial class TemperatureReadout : ObservableObject
{
    [ObservableProperty] private string _text = "N/D";
    [ObservableProperty] private string _tint = "Muted";
    [ObservableProperty] private ThermalLevel _level;
    [ObservableProperty] private bool _isThrottling;
    [ObservableProperty] private string _tip = "";
    [ObservableProperty] private string _range = "";
    [ObservableProperty] private IReadOnlyList<double> _points = [];

    public void Set(SensorState s, string missing, bool detailed)
    {
        Text = Degrees(s.Current);
        Tint = TintOf(s.Level);
        Level = s.Level;
        IsThrottling = s.Throttling || s.Alerting;
        Tip = s.Current is null ? missing : $"{Describe(s.Level)}{(s.Limit is { } limit ? $" Limite: {limit.Celsius:0} °C. {limit.Source}." : "")}{(s.Throttling ? " Desempenho reduzido por temperatura." : "")}";
        if (!detailed) return;
        Range = s.Average is null ? "Sem leitura" : $"mín. {s.Minimum:0}°  ·  méd. {s.Average:0}°  ·  máx. {s.Maximum:0}°";
        Points = s.Points;
    }

    public static string Degrees(double? celsius) => celsius is { } value ? $"{value:0} °C" : "N/D";
    public static string TintOf(ThermalLevel level) => level switch { ThermalLevel.Normal => "Good", ThermalLevel.Elevated => "Warn", ThermalLevel.NearLimit => "Hot", ThermalLevel.Critical => "Bad", _ => "Muted" };

    public static string Describe(ThermalLevel level) => level switch
    {
        ThermalLevel.Normal => "Temperatura normal.", ThermalLevel.Elevated => "Temperatura elevada.", ThermalLevel.NearLimit => "Perto do limite térmico.", ThermalLevel.Critical => "Temperatura crítica.",
        _ => "Sem classificação: o limite deste modelo não é conhecido.",
    };
}

public sealed partial class OverlayViewModel(AppServices services, OverlayController controller) : ObservableObject, IDisposable
{
    private const string DesktopName = "Desktop";
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private bool _disposed;

    [ObservableProperty] private string _fps = "—";
    [ObservableProperty] private string _fpsDetail = DesktopName;
    [ObservableProperty] private string _low = "";
    [ObservableProperty] private string _fpsTip = "";
    [ObservableProperty] private bool _needsPermission;
    [ObservableProperty] private bool _needsCpuSensor;
    [ObservableProperty] private string _cpu = "—";
    [ObservableProperty] private string _gpu = "—";
    [ObservableProperty] private string _memory = "—";
    [ObservableProperty] private string _memoryDetail = "";
    [ObservableProperty] private bool _isBoosting;
    [ObservableProperty] private string _extras = "";
    [ObservableProperty] private bool _isExpanded;
    [ObservableProperty] private bool _isMinimized = services.Settings.Current.Overlay.IsMinimized;
    [ObservableProperty] private bool _showLogo = services.Settings.Current.Overlay.ShowLogo;
    [ObservableProperty] private IReadOnlyList<DriveRow> _drives = [];

    public sealed record DriveRow(string Name, string Text, string Tint);

    public TemperatureReadout CpuTemperature { get; } = new();
    public TemperatureReadout GpuTemperature { get; } = new();

    /// <summary>Uma leitura nova chegou; a janela usa para o pulso e para se manter à frente.</summary>
    public event Action? Refreshed;

    public void Start()
    {
        services.Performance.Updated += OnUpdated;
        services.Settings.Changed += OnSettings;
        services.Performance.AddViewer();
        services.Performance.ShowDesktop(true);
        if (services.Performance.Latest is { } latest) Show(latest);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        services.Performance.Updated -= OnUpdated;
        services.Settings.Changed -= OnSettings;
        services.Performance.ShowDesktop(false);
        services.Performance.RemoveViewer();
    }

    [RelayCommand] private void Authorize() => services.FrameSession.Start();

    /// <summary>Com tudo já autorizado antes, só falta o aviso do Windows. Na primeira vez, a janela principal explica o que será instalado.</summary>
    [RelayCommand]
    private void ActivateCpu()
    {
        if (services.Settings.Current.Overlay.ReadCpuTemperature && CpuSensors.IsDriverInstalled) _ = services.CpuTemperature.RetryAsync();
        else services.CpuTemperatureRequested?.Invoke();
    }

    [RelayCommand] private void Close() => controller.Close();
    [RelayCommand] private void ToggleMinimized() => controller.Save(o => o with { IsMinimized = !o.IsMinimized });

    [RelayCommand]
    private void ToggleExpanded()
    {
        // Minimizado, "mais detalhes" devolve o painel inteiro: os detalhes ficam dentro dele.
        if (IsMinimized) controller.Save(o => o with { IsMinimized = false });
        else IsExpanded = !IsExpanded;
        if (services.Performance.Latest is { } latest) Show(latest);
    }

    private void OnUpdated(PerformanceState state) => _dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
    {
        if (_disposed) return;
        Show(state);
        Refreshed?.Invoke();
    });

    private void OnSettings(AppSettings settings) => _dispatcher.BeginInvoke(() => (IsMinimized, ShowLogo) = (settings.Overlay.IsMinimized, settings.Overlay.ShowLogo));

    internal void Show(PerformanceState state)
    {
        var s = state.Sample;
        var options = services.Settings.Current.Overlay;
        (Fps, FpsDetail, FpsTip) = DescribePanel(state);
        Low = state.Activity is not null && state.Frames.Low1 is { } low ? $"1% low {low:0}" : "";
        NeedsPermission = state.Access == FpsAccess.NeedsPermission;
        Cpu = Percent(s.CpuPercent);
        Gpu = Percent(s.GpuPercent);
        Memory = Percent(s.Memory?.UsedPercent);
        MemoryDetail = s.Memory is { } m ? $"{m.Used / 1073741824.0:0.0} GB" : "N/D";
        CpuTemperature.Set(state.Cpu, MissingCpu(), IsExpanded);
        NeedsCpuSensor = state.Cpu.Current is null && services.CpuSensor.State is (CpuSensorState.Off or CpuSensorState.Declined);
        GpuTemperature.Set(state.Gpu, "A placa de vídeo não informou a temperatura.", IsExpanded);
        IsBoosting = state.Activity is not null;
        Extras = DescribeExtras(options, state, services.FanBoost.Status);
        if (!IsExpanded) return;
        DriveRow[] drives = [.. s.Drives.Select(d => new DriveRow(d.Name, TemperatureReadout.Degrees(d.Celsius), TemperatureReadout.TintOf(Thermals.Classify(d))))];
        if (!Drives.SequenceEqual(drives)) Drives = drives;
    }

    /// <summary>Com um jogo, só os quadros dele. Sem jogo, os do Windows. Nunca um no lugar do outro.</summary>
    internal static (string Value, string Detail, string Tip) DescribePanel(PerformanceState state)
    {
        var frames = DescribeFrames(state);
        if (state.Access != FpsAccess.Ready) return frames;
        if (state.Activity is { } game) return (frames.Value, game.Name, $"{game.Name}. {(state.Frames.Low1 is { } low ? $"1% low: {low:0}. " : "")}{(state.Frames.Current is null ? frames.Tip + " " : "")}As análises do T9Boost ficam suspensas durante o jogo.");
        return (state.DesktopFps is { } fps ? $"{fps:0}" : "—", DesktopName, state.DesktopFps is null ? "Medindo os quadros do Windows."
            : "Quadros por segundo que o Windows apresenta no monitor mais ativo. Com a tela parada o número cai, porque não há nada novo para desenhar. Não é a frequência do monitor.");
    }

    /// <summary>Sem captura não existe número: o motivo aparece no lugar.</summary>
    internal static (string Value, string Detail, string Tip) DescribeFrames(PerformanceState state) => state switch
    {
        { Access: FpsAccess.Missing } => ("—", "indisponível", "O medidor de quadros não está instalado. Reinstale o T9Boost."),
        { Access: FpsAccess.Starting } => ("—", "aguardando", "Responda ao aviso do Windows."),
        { Access: FpsAccess.NeedsPermission } => ("—", "autorizar", "Clique para autorizar no Windows. Seu usuário entra no grupo que pode medir FPS e o número aparece na hora. Para desfazer: Desempenho."),
        { Activity: null } => ("—", "sem jogo", "O FPS aparece quando um jogo é aberto. Se o seu não for reconhecido, adicione-o em Desempenho."),
        { Frames.Current: { } fps } => ($"{fps:0}", state.Frames.Low1 is { } low ? $"1% low {low:0}" : "1% low —", "1% low: ritmo dos quadros mais lentos do último minuto. É o que mais se sente como travamento."),
        _ => ("—", "aguardando", "O jogo ainda não apresentou quadros."),
    };

    private string MissingCpu() => services.CpuSensor.State switch
    {
        CpuSensorState.Starting => services.CpuSensor.Step ?? "Aguardando a primeira leitura.",
        CpuSensorState.Failed => services.CpuSensor.Error ?? "O leitor não respondeu.",
        _ => $"Clique para mostrar a temperatura do processador. O Windows pede a sua autorização. {services.Settings.Current.Overlay.CpuPromptProblem}".TrimEnd(),
    };

    private static string DescribeExtras(OverlaySettings o, PerformanceState state, Core.Fans.CoolingStatus? cooling)
    {
        var s = state.Sample;
        var parts = new List<string>(5);
        if (o.ShowFrameTime) parts.Add(state.Frames.FrameMs is { } ms ? $"{ms:0.0} ms" : "— ms");
        if (o.ShowClocks) parts.Add($"{(s.CpuMhz is { } c ? $"{c / 1000:0.0}" : "—")} / {(s.GpuMhz is { } g ? $"{g / 1000:0.0}" : "—")} GHz");
        if (o.ShowVideoMemory) parts.Add(s.GpuMemoryUsedBytes is { } v ? $"VRAM {v / 1073741824.0:0.0} GB" : "VRAM —");
        if (o.ShowPower) parts.Add(s.GpuWatts is { } w ? $"GPU {w:0} W" : "GPU — W");
        if (o.ShowCooling)
        {
            parts.Add(s.Fans.FirstOrDefault(f => f.IsProcessor) is { } fan ? $"Cooler {fan.Rpm.ToString("N0", Format.Culture)} RPM" : "Cooler — RPM");
            if (cooling is { IsTurbo: true } or { IsControlling: true }) parts.Add(cooling.IsTurbo ? "Turbo Cooling" : FanBoostViewModel.NameOf(cooling.Profile));
        }

        return string.Join("   ·   ", parts);
    }

    private static string Percent(double? value) => value is { } v ? Format.Percent(v) : "—";
}
