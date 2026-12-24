using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using T9Boost.App.Services;
using T9Boost.Core.Common;
using T9Boost.Core.Performance;
using T9Boost.Windows;

namespace T9Boost.App.ViewModels;

/// <summary>Uma partida no histórico, com a comparação feita somente contra a partida anterior do mesmo jogo.</summary>
public sealed record SessionRow(GameSessionReport Report, GameSessionReport? Previous)
{
    public string Title => Report.Game;
    public string When => $"{Format.DateTime(Report.StartedUtc)}  ·  {(Report.Duration.TotalMinutes < 1 ? "menos de 1 min" : $"{Report.Duration.TotalMinutes:0} min")}";

    public IReadOnlyList<DialogLine> Figures { get; } =
    [
        new("FPS médio", Number(Report.Frames?.Average)), new("Mínimo e máximo", Report.Frames is { } f ? $"{f.Minimum:0} e {f.Maximum:0}" : Missing),
        new("1% low", Number(Report.Frames?.Low1)), new("0,1% low", Number(Report.Frames?.Low01)), new("Picos de frametime", Report.Frames is { } p ? $"{Format.Count(p.Spikes)}, pior {p.WorstMs:0} ms" : Missing),
    ];

    public IReadOnlyList<DialogLine> Thermals { get; } =
    [
        new("CPU, média e máxima", Range(Report.CpuTemperature)), new("GPU, média e máxima", Range(Report.GpuTemperature)),
        new("Uso médio de CPU e GPU", $"{Load(Report.CpuAverage)} e {Load(Report.GpuAverage)}"), new("Pico de memória", Load(Report.MemoryPeakPercent)),
        new("Tempo no limite térmico", Report.CpuThrottledSeconds is null && Report.GpuThrottledSeconds is null ? Missing : $"CPU {Seconds(Report.CpuThrottledSeconds)}, GPU {Seconds(Report.GpuThrottledSeconds)}"),
    ];

    public string? Comparison => Report.Frames?.Low1 is { } now && Previous?.Frames?.Low1 is { } before && before > 0
        ? $"1% low {Math.Abs(100 * (now / before - 1)):0}% {(now >= before ? "acima" : "abaixo")} da partida anterior. Mapa, servidor e número de jogadores também mudam o resultado."
        : Report.Frames is null ? "O FPS não foi medido nesta partida." : null;

    private const string Missing = "Não disponível";
    private static string Number(double? value) => value is { } v ? $"{v:0}" : Missing;
    private static string Load(double? value) => value is { } v ? Format.Percent(v) : Missing;
    private static string Seconds(double? value) => value is { } v ? $"{v:0} s" : "não disponível";
    private static string Range(SensorSummary? s) => s is null ? Missing : $"{s.Average:0} °C e {s.Maximum:0} °C";
}

public sealed partial class PerformanceViewModel(AppServices services, IUserInterface ui) : PageViewModel(services, ui)
{
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;

    public TemperatureReadout Cpu { get; } = new();
    public TemperatureReadout Gpu { get; } = new();

    [ObservableProperty] private string _fps = "—";
    [ObservableProperty] private string _fpsDetail = "sem jogo";
    [ObservableProperty] private string _game = "Nenhum jogo aberto";
    [ObservableProperty] private bool _isBoosting;
    [ObservableProperty] private IReadOnlyList<OverlayViewModel.DriveRow> _drives = [];
    [ObservableProperty] private bool _isPanelOpen;
    [ObservableProperty] private IReadOnlyList<SessionRow> _sessions = [];

    public OverlaySettingsViewModel Panel { get; } = new(services, ui);

    public override void OnShown()
    {
        Services.Performance.Updated += OnUpdated;
        Services.Performance.AddViewer();
        Services.Sessions.Changed += OnSessions;
        Services.Overlay.Changed += OnPanel;
        Panel.OnShown();
        OnPanel();
        LoadSessions();
        if (Services.Performance.Latest is { } latest) Show(latest);
    }

    public override void OnHidden()
    {
        Services.Performance.Updated -= OnUpdated;
        Services.Performance.RemoveViewer();
        Services.Sessions.Changed -= OnSessions;
        Services.Overlay.Changed -= OnPanel;
        Panel.OnHidden();
    }

    [RelayCommand] private void TogglePanel() => Services.Overlay.Toggle();
    [RelayCommand] private void Configure() => Ui.Navigate("Settings");

    public sealed record GameRow(string Name, string Path, string Kind);

    /// <summary>Escolhas do usuário: valem mais do que a detecção automática.</summary>
    public IReadOnlyList<GameRow> Choices =>
    [
        .. Services.Settings.Current.AddedGames.Select(p => new GameRow(System.IO.Path.GetFileNameWithoutExtension(p), p, "Sempre tratado como jogo")),
        .. Services.Settings.Current.IgnoredGames.Select(p => new GameRow(System.IO.Path.GetFileNameWithoutExtension(p), p, "Nunca tratado como jogo")),
    ];

    [RelayCommand]
    private void AddGame()
    {
        if (Ui.PickExecutable("Escolha o executável do jogo") is { } path) Choose(path, game: true);
    }

    /// <summary>Corrige um reconhecimento errado do programa que está aberto agora.</summary>
    [RelayCommand]
    private void NotGame()
    {
        if (Services.Guard.Activity?.Path is { } path) Choose(path, game: false);
    }

    [RelayCommand]
    private void Forget(GameRow row) => Choose(row.Path, game: null);

    private void Choose(string path, bool? game)
    {
        IReadOnlyList<string> Without(IReadOnlyList<string> list) => [.. list.Where(p => !p.Equals(path, StringComparison.OrdinalIgnoreCase))];
        Services.Settings.Update(s => s with
        {
            AddedGames = game == true ? [.. Without(s.AddedGames), path] : Without(s.AddedGames),
            IgnoredGames = game == false ? [.. Without(s.IgnoredGames), path] : Without(s.IgnoredGames),
        });
        OnPropertyChanged(nameof(Choices));
    }

    private void OnUpdated(PerformanceState state) => _dispatcher.BeginInvoke(() => Show(state));
    private void OnSessions() => _dispatcher.BeginInvoke(LoadSessions);
    private void OnPanel() => IsPanelOpen = Services.Overlay.IsOpen;

    internal void Show(PerformanceState state)
    {
        (Fps, FpsDetail, _) = OverlayViewModel.DescribeFrames(state);
        Game = state.Activity is { } game ? game.ExclusiveFullScreen ? $"{game.Name}, em tela cheia exclusiva: o painel não aparece sobre o jogo" : game.Name : "Nenhum jogo aberto";
        IsBoosting = state.Activity is not null;
        Cpu.Set(state.Cpu, "Não disponível. Veja abaixo como ativar.", detailed: true);
        Gpu.Set(state.Gpu, "A placa de vídeo não informou a temperatura.", detailed: true);
        Drives = [.. state.Sample.Drives.Select(d => new OverlayViewModel.DriveRow(d.Name, TemperatureReadout.Degrees(d.Celsius), TemperatureReadout.TintOf(Thermals.Classify(d))))];
    }

    private void LoadSessions()
    {
        var all = Services.Sessions.Recent(30);
        Sessions = [.. all.Select((r, i) => new SessionRow(r, all.Skip(i + 1).FirstOrDefault(o => o.Game == r.Game)))];
    }
}

/// <summary>Opções do painel flutuante e as duas autorizações de que as medições dependem.</summary>
public sealed partial class OverlaySettingsViewModel(AppServices services, IUserInterface ui) : PageViewModel(services, ui)
{
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;

    private OverlaySettings O => Services.Settings.Current.Overlay;

    public bool Enabled { get => O.Enabled; set => Set(o => o with { Enabled = value }); }

    /// <summary>Ligar também faz o T9Boost iniciar com o Windows. Desligar mantém o T9Boost na bandeja, sem o painel.</summary>
    public bool OpenWithWindows
    {
        get => O.OpenWithWindows && Shell.StartsWithWindows;
        set
        {
            if (value) Shell.StartsWithWindows = true;
            Set(o => o with { OpenWithWindows = value });
        }
    }

    public void RefreshStartup() => OnPropertyChanged(nameof(OpenWithWindows));

    public bool OpenWithGames { get => O.OpenWithGames; set => Set(o => o with { OpenWithGames = value }); }
    public bool CloseWithGames { get => O.CloseWithGames; set => Set(o => o with { CloseWithGames = value }); }
    public bool AlwaysOnTop { get => O.AlwaysOnTop; set => Set(o => o with { AlwaysOnTop = value }); }
    public bool ClickThrough { get => O.ClickThrough; set => Set(o => o with { ClickThrough = value }); }
    public bool ShowLogo { get => O.ShowLogo; set => Set(o => o with { ShowLogo = value }); }
    public bool ShowFrameTime { get => O.ShowFrameTime; set => Set(o => o with { ShowFrameTime = value }); }
    public bool ShowClocks { get => O.ShowClocks; set => Set(o => o with { ShowClocks = value }); }
    public bool ShowVideoMemory { get => O.ShowVideoMemory; set => Set(o => o with { ShowVideoMemory = value }); }
    public bool ShowPower { get => O.ShowPower; set => Set(o => o with { ShowPower = value }); }
    public double Opacity { get => O.OpacityPercent; set => Set(o => o with { OpacityPercent = (int)value }); }
    public double Scale { get => O.ScalePercent; set => Set(o => o with { ScalePercent = (int)value }); }
    public string Hotkey { get => O.Hotkey; set => Set(o => o with { Hotkey = value }); }

    public IReadOnlyList<Choice<ScreenCorner>> Corners { get; } =
        [new("Superior esquerdo", ScreenCorner.TopLeft), new("Superior direito", ScreenCorner.TopRight), new("Inferior esquerdo", ScreenCorner.BottomLeft), new("Inferior direito", ScreenCorner.BottomRight), new("Livre, onde eu soltar", ScreenCorner.Free)];
    public Choice<ScreenCorner> Corner { get => Corners.First(c => c.Value == O.Corner); set => Set(o => o with { Corner = value.Value }); }

    public IReadOnlyList<Choice<string>> Monitors { get; private set; } = [];
    public Choice<string>? Monitor
    {
        get => Monitors.FirstOrDefault(m => m.Value == O.Monitor) ?? Monitors.FirstOrDefault();
        set
        {
            if (value is not null) Set(o => o with { Monitor = value.Value });
        }
    }

    public IReadOnlyList<Choice<int>> Intervals { get; } = [new("Meio segundo", 500), new("1 segundo", 1000), new("2 segundos", 2000), new("5 segundos", 5000)];
    public Choice<int> Interval { get => Intervals.FirstOrDefault(i => i.Value == O.IntervalMs) ?? Intervals[1]; set => Set(o => o with { IntervalMs = value.Value }); }

    public IReadOnlyList<Choice<AlertSensitivity>> AlertModes { get; } =
        [new("Desligados", AlertSensitivity.Off), new("Só temperatura crítica", AlertSensitivity.Critical), new("Perto do limite e crítica", AlertSensitivity.NearLimit)];
    public Choice<AlertSensitivity> Alerts { get => AlertModes.First(a => a.Value == O.Alerts); set => Set(o => o with { Alerts = value.Value }); }

    public IReadOnlyList<Choice<int>> AlertTemperatures { get; } = [new("Limite do modelo", 0), new("70 °C", 70), new("75 °C", 75), new("80 °C", 80), new("85 °C", 85), new("90 °C", 90), new("95 °C", 95)];
    public Choice<int> CpuAlert { get => AlertTemperatures.FirstOrDefault(t => t.Value == O.CpuAlertCelsius) ?? AlertTemperatures[0]; set => Set(o => o with { CpuAlertCelsius = value.Value }); }
    public Choice<int> GpuAlert { get => AlertTemperatures.FirstOrDefault(t => t.Value == O.GpuAlertCelsius) ?? AlertTemperatures[0]; set => Set(o => o with { GpuAlertCelsius = value.Value }); }

    [ObservableProperty] private string _hotkeyNote = "";
    [ObservableProperty] private string _framesNote = "";
    [ObservableProperty] private string _framesAction = "";
    [ObservableProperty] private string _sensorNote = "";
    [ObservableProperty] private string _sensorAction = "";

    public override void OnShown()
    {
        var number = 1;
        Monitors = [new("Principal", ""), .. Screens.All().Select(s => new Choice<string>($"Monitor {number++} ({s.Right - s.Left}×{s.Bottom - s.Top}){(s.IsPrimary ? ", principal" : "")}", s.Id))];
        Services.CpuSensor.Changed += OnChanged;
        Services.FrameSession.Changed += OnChanged;
        Services.Overlay.Changed += OnChanged;
        Refresh();
    }

    public override void OnHidden()
    {
        Services.CpuSensor.Changed -= OnChanged;
        Services.FrameSession.Changed -= OnChanged;
        Services.Overlay.Changed -= OnChanged;
    }

    [RelayCommand] private void Open() => Services.Overlay.Open();

    /// <summary>Autoriza, com efeito imediato, ou retira a permissão de medir quadros.</summary>
    [RelayCommand]
    private Task Frames() => RunAsync("Aguardando a autorização do Windows", async cancellation =>
    {
        if (Services.Capture.Access != CaptureAccess.Allowed && Services.FrameSession.State != FrameSessionState.Running)
        {
            if (await Ui.ConfirmAsync(new("Permitir a medição de FPS?", "O Windows só entrega os tempos de quadro a usuários do grupo Usuários de Log de Desempenho. O T9Boost incluirá o seu usuário nele e começará a medir na hora.",
                    [new("O que muda no jogo", "Nada"), new("Como desfazer", "Neste mesmo botão")], "Autorizar", Footnote: "O Windows pedirá autorização de administrador. Depois que você reiniciar o PC, ele não pergunta mais. Esta mudança não aparece no T9Recovery.")))
                Services.FrameSession.Start();
            return;
        }

        if (!await Ui.ConfirmAsync(new("Retirar a permissão de medir FPS?", "O seu usuário sairá do grupo Usuários de Log de Desempenho. O painel continua funcionando, sem o FPS.", [], "Retirar"))) return;
        var messages = await Services.Elevated.RunAsync(ElevatedOperation.RevokeFrameCapture, [], simulate: false, null, cancellation);
        if (messages.FirstOrDefault(m => m.Error is not null)?.Error is { } error) Ui.Notify($"A permissão não foi alterada: {error}", NoticeKind.Error);
        else Ui.Notify("Permissão retirada. Se o FPS já funcionava sem perguntar, ele para depois que você reiniciar o PC.", NoticeKind.Success);
        Services.FrameSession.Stop();
        Services.Capture.Refresh();
        Refresh();
    });

    [RelayCommand]
    private async Task Sensor()
    {
        if (O.ReadCpuTemperature && Services.CpuSensor.State is CpuSensorState.Running or CpuSensorState.Starting)
        {
            Set(o => o with { ReadCpuTemperature = false });
            Services.CpuSensor.Stop();
            return;
        }

        if (!CpuSensors.IsDriverInstalled)
        {
            if (await Ui.ConfirmAsync(new("A temperatura do processador precisa de um driver", "O Windows não oferece essa leitura. Ela depende do PawnIO, um driver assinado e de código aberto, feito por terceiros. O T9Boost não instala drivers: se quiser, você baixa e instala pelo site oficial e depois volta aqui.",
                    [new("Versão mínima", CpuSensors.MinimumDriver.ToString()), new("Sem ele", "Todo o resto do painel funciona")], "Abrir site oficial",
                    Footnote: "Alguns anticheats, como o do FACEIT, já recusaram versões antigas deste driver. Se você joga nessas plataformas, confira antes. Para remover, use Aplicativos instalados no Windows.")))
                _ = Shell.OpenTool("https://pawnio.eu/");
            Refresh();
            return;
        }

        if (!O.ReadCpuTemperature && !await Ui.ConfirmAsync(new("Ler a temperatura do processador?", "Um processo pequeno do T9Boost, só de leitura, precisa rodar como administrador enquanto o T9Boost estiver aberto.",
                [new("Aviso do Windows", "Uma vez a cada abertura do T9Boost"), new("Durante jogos", "O aviso nunca aparece")], "Ativar"))) return;
        Set(o => o with { ReadCpuTemperature = true });
        Services.CpuSensor.Start();
    }

    private void OnChanged() => _dispatcher.BeginInvoke(Refresh);

    private void Refresh()
    {
        (FramesNote, FramesAction) = (Services.Capture.Access, Services.FrameSession.State) switch
        {
            (CaptureAccess.Missing, _) => ("O medidor de quadros não está nesta instalação. Reinstale o T9Boost.", ""),
            (CaptureAccess.Allowed, _) => ("Ativa. O PresentMon lê os eventos do Windows, sem tocar no jogo.", ElevatedRunner.IsAdministrator ? "" : "Retirar permissão"),
            (_, FrameSessionState.Running) => ("Ativa. Depois que você reiniciar o PC, o Windows não pergunta mais.", "Retirar permissão"),
            (_, FrameSessionState.Starting) => ("Aguardando a sua resposta ao aviso do Windows.", ""),
            (_, FrameSessionState.Declined) => ("A autorização do Windows não foi concedida.", "Tentar de novo"),
            (_, FrameSessionState.Failed) => ("O medidor não respondeu. Os detalhes estão no registro local.", "Tentar de novo"),
            (CaptureAccess.NeedsSignIn, _) => ("Autorizada. Até você reiniciar o PC, o Windows pergunta a cada abertura do T9Boost.", "Ativar agora"),
            _ => ("Falta a sua autorização. O FPS aparece na hora.", "Autorizar"),
        };
        (SensorNote, SensorAction) = !CpuSensors.IsDriverInstalled ? ("Não disponível: depende de um driver que o T9Boost não instala.", "Saiba como")
            : Services.CpuSensor.State switch
            {
                CpuSensorState.Running => ("Ativa.", "Desativar"),
                CpuSensorState.Starting => ("Aguardando a autorização do Windows.", "Cancelar"),
                CpuSensorState.Declined => ("A autorização de administrador não foi concedida.", "Tentar de novo"),
                CpuSensorState.Failed => ("O processador não respondeu. Os detalhes estão no registro local.", "Tentar de novo"),
                _ => ("Desligada.", "Ativar"),
            };
        HotkeyNote = O.Hotkey.Length == 0 ? "Sem atalho. Clique no campo e pressione a combinação." : Services.Overlay.IsHotkeyRegistered || !O.Enabled ? "Mostra ou oculta o painel, inclusive durante o jogo. Apague com Backspace." : "Outro programa já usa esta combinação. Escolha outra.";
        OnPropertyChanged(string.Empty);
    }

    private void Set(Func<OverlaySettings, OverlaySettings> change, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        Services.Overlay.Save(change);
        OnPropertyChanged(name);
    }
}
