using System.IO;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using T9Boost.App.Services;
using T9Boost.Core.Common;
using T9Boost.Core.CpuBoost;
using T9Boost.Core.Cs2;
using T9Boost.Core.Performance;
using T9Boost.Core.Recovery;
using T9Boost.Windows;
using T9Boost.Windows.Cs2;

namespace T9Boost.App.ViewModels;

public sealed record Cs2FindingRow(Cs2Finding Finding)
{
    public string Status => Finding.Status switch
    {
        FindingStatus.Recommended => "Recomendada", FindingStatus.Experimental => "Experimental", FindingStatus.AlreadyOptimized => "Já otimizada", FindingStatus.Incompatible => "Incompatível", FindingStatus.NoBenefit => "Sem benefício identificado",
        FindingStatus.RequiresRestart => "Requer reinicialização", FindingStatus.Attention => "Atenção", _ => "Indisponível",
    };

    public string Tint => Finding.Status switch { FindingStatus.AlreadyOptimized => "Good", FindingStatus.Attention => "Warn", FindingStatus.Recommended or FindingStatus.Experimental or FindingStatus.RequiresRestart => "Accent", _ => "Muted" };
    public string Action => Finding.Edit is not null ? "Aplicar" : Finding.ActionLabel ?? "";
}

public sealed record FindingGroup(string Name, IReadOnlyList<Cs2FindingRow> Rows);

public sealed record OptimizationRow(Cs2Optimization Optimization, string Status, string Tint, string? Result)
{
    public string Changes => string.Join("   ", Optimization.Edits.Select(Cs2BoostService.Describe));
    public string Facts => $"Risco: {Optimization.Risk}  Fonte: {Optimization.Source}.{(Optimization.NeedsGameClosed ? "  Precisa do jogo fechado." : "")}";
    /// <summary>Depois de medida, vale o resultado neste computador, e não a recomendação geral.</summary>
    public string? Level => Result is not null ? null : Optimization.Level == OptimizationLevel.Recommended ? "Recomendada" : "Experimental";
}

public sealed record TestRow(string Title, string When, string Status, string Tint, string Summary, IReadOnlyList<MetricLine> Lines);

public sealed record AppliedRow(SettingChange Change, string Changes);

public sealed record CaptureRow(Cs2Benchmark Benchmark, string Label)
{
    public override string ToString() => Label;
}

public sealed partial class ProgramRow : ObservableObject
{
    private readonly Action<ProgramRow> _changed;

    public ProgramRow(BackgroundProgram program, BackgroundAction? action, Action<ProgramRow> changed)
    {
        Program = program;
        Actions = [new("Não mexer", null), new("Baixa prioridade", BackgroundAction.LowerPriority), .. program.CanReopen ? new Choice<BackgroundAction?>[] { new("Fechar e reabrir", BackgroundAction.Close) } : []];
        _action = Actions.FirstOrDefault(a => a.Value == action) ?? Actions[0];
        _changed = changed;
    }

    public BackgroundProgram Program { get; }
    public string Usage => $"Processador {Program.CpuPercent:0.0}%  ·  Vídeo {(Program.GpuPercent is { } gpu ? $"{gpu:0.0}%" : "indisponível")}  ·  Memória {Format.Bytes(Program.Memory)}";
    public string Impact => Program.CpuPercent + (Program.GpuPercent ?? 0) switch { >= 5 => "Deve pesar no jogo", >= 1 => "Peso pequeno", _ => "Quase sem peso agora" };
    public IReadOnlyList<Choice<BackgroundAction?>> Actions { get; }
    [ObservableProperty] private Choice<BackgroundAction?> _action;
    partial void OnActionChanged(Choice<BackgroundAction?> value) => _changed(this);
}

/// <summary>CS2 Boost: medir, testar uma mudança por vez e guardar só o que provou benefício.</summary>
public sealed partial class Cs2BoostViewModel(AppServices services, IUserInterface ui) : PageViewModel(services, ui)
{
    private const string Missing = "Indisponível";
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private Cs2Analysis? _analysis;
    private string? _analyzedGame;
    private bool _visible, _loading, _again;

    private Cs2BoostService Boost => Services.Cs2Boost;

    [ObservableProperty] private string _tab = "Overview";

    // Situação
    [ObservableProperty] private string _status = "Procurando o jogo...";
    [ObservableProperty] private string _statusTint = "Muted";
    [ObservableProperty] private string _game = "";
    [ObservableProperty] private string _machine = "";
    [ObservableProperty] private string _profileText = "";
    [ObservableProperty] private string _averageFps = Missing;
    [ObservableProperty] private string _low1 = Missing;
    [ObservableProperty] private string _frameTime = Missing;
    [ObservableProperty] private string _measured = "";
    [ObservableProperty] private BottleneckReport? _bottleneck;
    [ObservableProperty] private string? _framesNotice;
    public TemperatureReadout Cpu { get; } = new();
    public TemperatureReadout Gpu { get; } = new();
    [ObservableProperty] private IReadOnlyList<FindingGroup> _findings = [];

    // Teste em andamento
    [ObservableProperty] private bool _hasTest;
    [ObservableProperty] private string _testTitle = "";
    [ObservableProperty] private string _testStep = "";
    [ObservableProperty] private string _testText = "";
    [ObservableProperty] private IReadOnlyList<MetricLine> _testLines = [];
    [ObservableProperty] private bool _canMeasure;
    [ObservableProperty] private bool _canOpenGame;
    [ObservableProperty] private bool _canDecide;

    // Otimizações
    public IReadOnlyList<Choice<Cs2Profile>> Profiles { get; } = [.. new[] { Cs2Profile.SmartAuto, Cs2Profile.Competitive, Cs2Profile.MaximumFps, Cs2Profile.Balanced, Cs2Profile.StableFps, Cs2Profile.ThermalSafe }.Select(p => new Choice<Cs2Profile>(Cs2Profiles.NameOf(p), p))];
    [ObservableProperty] private Choice<Cs2Profile>? _profile;
    [ObservableProperty] private string _profileDetail = "";
    [ObservableProperty] private IReadOnlyList<OptimizationRow> _optimizations = [];
    [ObservableProperty] private IReadOnlyList<AppliedRow> _applied = [];

    // Benchmark
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsReplay))] private IReadOnlyList<string> _scenarios = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsReplay))] private string? _scenario;
    public bool IsReplay => Scenario?.StartsWith("playdemo ", StringComparison.Ordinal) == true;
    public IReadOnlyList<Choice<int>> Lengths { get; } = [new("60 segundos", 60), new("90 segundos", 90), new("120 segundos", 120)];
    public IReadOnlyList<Choice<ExperimentOrder>> Orders { get; } = [new("Mais preciso: abre o jogo até quatro vezes", ExperimentOrder.Alternating), new("Mais simples: abre o jogo duas vezes", ExperimentOrder.Simple)];
    [ObservableProperty] private IReadOnlyList<DialogLine> _checks = [];

    // Durante o jogo
    [ObservableProperty] private IReadOnlyList<ProgramRow> _programs = [];
    [ObservableProperty] private string? _powerNote;

    // Resultados
    [ObservableProperty] private IReadOnlyList<TestRow> _tests = [];
    [ObservableProperty] private IReadOnlyList<CaptureRow> _benchmarks = [];
    [ObservableProperty] private CaptureRow? _before;
    [ObservableProperty] private CaptureRow? _after;
    [ObservableProperty] private IReadOnlyList<MetricLine> _comparison = [];
    [ObservableProperty] private string _comparisonNote = "";
    [ObservableProperty] private IReadOnlyList<DialogLine> _benchmarkDetails = [];

    public Choice<int> Length
    {
        get => Lengths.FirstOrDefault(l => l.Value == Boost.Settings.Test.CaptureSeconds) ?? Lengths[0];
        set => Save(s => s with { Test = s.Test with { CaptureSeconds = value.Value } });
    }

    public Choice<ExperimentOrder> Order
    {
        get => Orders.First(o => o.Value == Boost.Settings.Test.Order);
        set => Save(s => s with { Test = s.Test with { Order = value.Value } });
    }

    public double AverageGain
    {
        get => Boost.Settings.Criteria.AverageGain;
        set => Save(s => s with { Criteria = (s.Criteria with { AverageGain = value }).Clamped() });
    }

    public double LowGain
    {
        get => Boost.Settings.Criteria.LowGain;
        set => Save(s => s with { Criteria = (s.Criteria with { LowGain = value }).Clamped() });
    }

    public bool IsAutomatic
    {
        get => Boost.Settings.Automatic;
        set => Save(s => s with { Automatic = value }, react: true);
    }

    public bool ManagesPrograms
    {
        get => Boost.Settings.ManageBackground;
        set => Save(s => s with { ManageBackground = value }, react: true);
    }

    public bool UsesGamingPower
    {
        get => Boost.Settings.GamingPower;
        set => Save(s => s with { GamingPower = value }, react: true);
    }

    public override void OnShown()
    {
        _visible = true;
        Services.Performance.Updated += OnUpdated;
        Services.FrameSession.Changed += OnRecords;
        Boost.Store.Changed += OnRecords;
        Boost.Manager.Changed += OnRecords;
        Boost.Changed += OnRecords;
        Services.Performance.AddViewer();
        if (Services.Performance.Latest is { } latest) Show(latest);
        _ = LoadAsync();
    }

    public override void OnHidden()
    {
        _visible = false;
        Services.Performance.Updated -= OnUpdated;
        Services.FrameSession.Changed -= OnRecords;
        Boost.Store.Changed -= OnRecords;
        Boost.Manager.Changed -= OnRecords;
        Boost.Changed -= OnRecords;
        Services.Performance.RemoveViewer();
    }

    private void OnUpdated(PerformanceState state) => _dispatcher.BeginInvoke(() => Show(state));

    private void OnRecords() => _dispatcher.BeginInvoke(() => _ = LoadAsync());

    internal void Show(PerformanceState state)
    {
        if (!_visible) return;
        Cpu.Set(state.Cpu, "Ative a leitura em CPU Boost.", detailed: false);
        Gpu.Set(state.Gpu, "A placa de vídeo não informou.", detailed: false);
    }

    /// <summary>Refaz tudo o que depende dos registros. Vários avisos seguidos viram uma leitura só.</summary>
    internal async Task LoadAsync()
    {
        if (!_visible) return;
        if (_loading)
        {
            _again = true;
            return;
        }

        _loading = true;
        try
        {
            do
            {
                _again = false;
                var data = await Task.Run(async () =>
                {
                    var machine = await Boost.MachineAsync().ConfigureAwait(false);
                    var game = Boost.Installation;
                    return (Game: game, Machine: machine, Hardware: await Boost.HardwareAsync().ConfigureAwait(false), Now: await Boost.ConditionsAsync("").ConfigureAwait(false), Candidates: await Boost.CandidatesAsync().ConfigureAwait(false), Running: Boost.IsRunning(), Test: Boost.Test, Boost.Stage,
                        Benchmarks: Boost.Store.Benchmarks(), Experiments: Boost.Store.Experiments(), Active: Boost.Manager.Active(), Obstacle: Boost.PowerObstacle(), Replays: game is null ? [] : Cs2Locator.Replays(game.Directory));
                });

                var settings = Boost.Settings;
                if (_analysis is not null && _analyzedGame != data.Game?.Executable)
                {
                    // O jogo apareceu ou mudou de lugar: o que a análise dizia dele não vale mais.
                    _analysis = null;
                    Findings = [];
                }

                (Status, StatusTint) = data.Game is null ? ("Jogo não encontrado", "Warn") : data.Running ? ("Jogo aberto", "Good") : ("Jogo fechado", "Muted");
                Game = data.Game is null ? "Aponte o cs2.exe em Analisar computador." : string.Join("  ·  ", new[] { $"Versão {data.Game.Version ?? "não informada"}", data.Game.Account, Boost.Video().Resolution }.OfType<string>());
                Machine = string.Join("  ·  ", new[] { data.Hardware.Cpu?.Name, data.Now.VideoCard, data.Now.Memory > 0 ? Format.Bytes(data.Now.Memory) : null, data.Machine.MonitorHz is { } hz ? $"{hz:0} Hz" : null }.Where(t => t is { Length: > 0 }));
                FramesNotice = Services.Performance.FpsAccess switch { FpsAccess.Ready => null, FpsAccess.Missing => "O medidor de quadros não está nesta instalação. Reinstale o T9Boost.", FpsAccess.Starting => "Aguardando a sua resposta ao aviso do Windows.", _ => "Falta a permissão para medir FPS." };

                var (resolved, reason) = settings.Profile == Cs2Profile.SmartAuto ? Cs2Profiles.Resolve(data.Machine) : (settings.Profile, "");
                ProfileText = settings.Profile == Cs2Profile.SmartAuto ? $"Automático ({Cs2Profiles.NameOf(resolved)})" : Cs2Profiles.NameOf(resolved);
                ProfileDetail = settings.Profile == Cs2Profile.SmartAuto ? $"Usa agora o {Cs2Profiles.NameOf(resolved)}: {reason}. {Cs2Profiles.Describe(resolved)}" : Cs2Profiles.Describe(resolved);
                Profile = Profiles.First(p => p.Value == settings.Profile);
                Optimizations = [.. data.Candidates.Select(o => Describe(o, data.Now))];
                Applied = [.. data.Active.Select(c => new AppliedRow(c, string.Join("   ", Cs2SettingsManager.Edits(c).Select(Cs2BoostService.Describe))))];
                PowerNote = data.Obstacle;

                ShowScenarios(data.Replays, settings.Scenario);
                ShowTest(data.Test, data.Stage);
                ShowResults(data.Benchmarks, data.Experiments, data.Now);
            }
            while (_again && _visible);
        }
        catch (Exception e)
        {
            LocalLog.Error("CS2 Boost: página.", e);
            Ui.Notify("Não foi possível atualizar a página do CS2 Boost. Os detalhes estão no registro local.", NoticeKind.Error);
        }
        finally
        {
            _loading = false;
        }
    }

    private void ShowScenarios(IReadOnlyList<string> replays, string saved)
    {
        List<string> scenarios = [.. replays, "Treino offline com bots, sempre no mesmo mapa", "Mapa de medição da Oficina da Steam"];
        if (saved.Length > 0 && !scenarios.Contains(saved)) scenarios.Add(saved);
        if (!scenarios.SequenceEqual(Scenarios)) Scenarios = scenarios;
        if (Scenario is null || !scenarios.Contains(Scenario)) Scenario = saved.Length > 0 ? saved : scenarios[0];
    }

    private void ShowTest(Cs2Experiment? test, Cs2Stage stage)
    {
        HasTest = test is not null;
        (CanMeasure, CanOpenGame, CanDecide) = (stage == Cs2Stage.Measure, stage == Cs2Stage.OpenGame, stage == Cs2Stage.Decide);
        if (test is null) return;
        var left = Boost.Settings.Queue.Count;
        TestTitle = test.Name + (left > 0 ? $"  ·  {Format.Plural(left, "outra na fila", "outras na fila")}" : "");
        TestLines = stage == Cs2Stage.Decide ? test.Lines : [];
        TestStep = stage == Cs2Stage.Decide ? "Resultado" : $"Etapa {test.Block + 1} de {test.Blocks.Count}, {(test.Side == 'A' ? "sem a mudança" : "com a mudança")}  ·  faltam cerca de {Math.Ceiling(test.Remaining.TotalMinutes):0} min de medição";
        TestText = stage switch
        {
            Cs2Stage.CloseGame => "Feche o CS2. O T9Boost troca a configuração sozinho assim que ele fechar.",
            Cs2Stage.OpenGame => $"Abra o CS2 e entre no cenário: {test.Scenario}. Depois volte aqui.",
            Cs2Stage.Measure => "Com o cenário rodando, clique em Medir e volte para o jogo. Um som avisa o começo e o fim de cada captura.",
            _ => test.Summary,
        };
    }

    private void ShowResults(IReadOnlyList<Cs2Benchmark> benchmarks, IReadOnlyList<Cs2Experiment> experiments, CaptureConditions now)
    {
        if (benchmarks is [var latest, ..] && latest.Typical is { } typical)
        {
            var old = typical.Conditions.ChangesTo(now);
            (AverageFps, Low1, FrameTime) = ($"{typical.Frames.AverageFps:0}", typical.Frames.Low1 is { } low ? $"{low:0}" : Missing, $"{typical.Frames.MeanMs:0.0} ms");
            Measured = $"Medido em {Format.DateTime(latest.StartedUtc)}. {(old.Count > 0 ? $"Este resultado é antigo: mudou {string.Join(", ", old)}. Meça de novo." : typical.Conditions.Scenario)}";
            Bottleneck = latest.Bottleneck;
        }
        else
        {
            (AverageFps, Low1, FrameTime, Bottleneck) = (Missing, Missing, Missing, null);
            Measured = "Nenhum benchmark ainda.";
        }

        Tests = [.. experiments.Where(e => e.Status != ExperimentStatus.Running).Take(20).Select(e => Describe(e, now))];
        var (before, after) = (Before?.Benchmark.Id, After?.Benchmark.Id);
        var newest = Benchmarks.FirstOrDefault()?.Benchmark.Id;
        Benchmarks = [.. benchmarks.Where(b => b.Typical is not null).Select(b => new CaptureRow(b, $"{Format.DateTime(b.StartedUtc)}  ·  {b.Typical!.Frames.AverageFps:0} FPS  ·  {b.Typical.Conditions.Scenario}"))];
        var changed = newest != Benchmarks.FirstOrDefault()?.Benchmark.Id;
        After = (changed ? null : Benchmarks.FirstOrDefault(b => b.Benchmark.Id == after)) ?? Benchmarks.FirstOrDefault();
        Before = Benchmarks.FirstOrDefault(b => b.Benchmark.Id == before) ?? Benchmarks.LastOrDefault();
        Compare();
    }

    partial void OnBeforeChanged(CaptureRow? value) => Compare();
    partial void OnAfterChanged(CaptureRow? value) => Compare();

    private void Compare()
    {
        BenchmarkDetails = After?.Benchmark.Typical is { } t ? Details(t) : [];
        if (Before is null || After is null || Before == After)
        {
            (Comparison, ComparisonNote) = ([], Benchmarks.Count < 2 ? "A comparação aparece a partir do segundo benchmark." : "Escolha dois resultados diferentes.");
            return;
        }

        var result = Cs2Judge.Judge(TestGoal.Performance, Before.Benchmark.Captures, After.Benchmark.Captures, Boost.Settings.Criteria.Clamped());
        var same = Before.Benchmark.Typical?.Conditions.Scenario == After.Benchmark.Typical?.Conditions.Scenario;
        // Duas medições soltas, com semanas entre elas, mostram a diferença, mas não provam a causa.
        (Comparison, ComparisonNote) = (result.Lines, !same ? "Os cenários são diferentes: esta comparação não vale." : result.Lines.Count == 0 ? result.Summary : "Sem cor, a diferença está dentro da variação natural. Para saber qual ajuste causou o quê, use a Otimização inteligente.");
    }

    private static List<DialogLine> Details(Cs2Capture c)
    {
        var (f, r) = (c.Frames, c.Readings);
        string Value(double? value, string unit, string format = "0") => value is { } v ? v.ToString(format, Format.Culture) + unit : Missing;
        return
        [
            new("FPS médio e mediano", $"{Value(f.AverageFps, "")} e {Value(f.MedianFps, "")}"), new("1% low e 0,1% low", $"{Value(f.Low1, "")} e {Value(f.Low01, "")}"), new("Tempo de quadro médio", Value(f.MeanMs, " ms", "0.00")), new("P95 e P99", $"{Value(f.P95Ms, " ms", "0.00")} e {Value(f.P99Ms, " ms", "0.00")}"),
            new("Variação entre quadros", Value(f.StepMs, " ms", "0.00")), new("Travadas por minuto", Value(f.StuttersPerMinute, "", "0.0")), new("Placa de vídeo ocupada por quadro", $"{Value(f.GpuBusyMs, " ms", "0.00")}{(f.GpuBusyPercent is { } busy ? $", {busy:0}%" : "")}"), new("Entrega até a tela", Value(f.UntilDisplayedMs, " ms", "0.0")),
            new("Uso do processador e da placa de vídeo", $"{Value(r.CpuPercent, "%")} e {Value(r.GpuPercent, "%")}"), new("Núcleo mais ocupado", Value(r.BusiestThread, "%")), new("Temperatura do processador", r.CpuTemperature is null ? Missing : $"{Value(r.CpuTemperature, " °C")}, máxima {Value(r.CpuMaximum, " °C")}"), new("Temperatura da placa de vídeo", r.GpuTemperature is null ? Missing : $"{Value(r.GpuTemperature, " °C")}, máxima {Value(r.GpuMaximum, " °C")}"),
            new("Frequência do processador e da placa", $"{Value(r.CpuMhz, " MHz")} e {Value(r.GpuMhz, " MHz")}"), new("Consumo do processador e da placa", $"{Value(r.CpuWatts, " W")} e {Value(r.GpuWatts, " W")}"), new("Memória e memória de vídeo em uso", $"{Value(r.MemoryPercent, "%")} e {Value(r.VideoMemoryPercent, "%")}"),
            new("API e caminho até a tela", $"{f.Runtime ?? Missing}, {f.PresentMode ?? Missing}"), new("Versão do jogo", c.Conditions.Game ?? Missing), new("Driver de vídeo", c.Conditions.Driver ?? Missing), new("Windows", c.Conditions.Windows ?? Missing), new("Resolução", c.Conditions.Resolution ?? Missing), new("Plano de energia", c.Conditions.PowerPlan),
        ];
    }

    private OptimizationRow Describe(Cs2Optimization optimization, CaptureConditions now)
    {
        if (Boost.Store.ResultOf(optimization) is not { } test) return new(optimization, "Não testada", "Muted", null);
        var old = Cs2BoostService.Outdated(test, now);
        var (status, tint) = NameOf(test.Verdict);
        return old.Count > 0 ? new(optimization, "Resultado antigo", "Muted", $"{status} em {Format.Date(test.StartedUtc)}, mas mudou {string.Join(", ", old)}.") : new(optimization, status, tint, test.Summary);
    }

    private static TestRow Describe(Cs2Experiment test, CaptureConditions now)
    {
        var (status, tint) = test.Status switch { ExperimentStatus.Cancelled => ("Cancelado", "Muted"), ExperimentStatus.Interrupted => ("Interrompido", "Warn"), _ => NameOf(test.Verdict) };
        var old = Cs2BoostService.Outdated(test, now);
        return new(test.Name, $"{Format.DateTime(test.StartedUtc)}  ·  {test.Scenario}{(test is { Kept: true, IsFinal: false } ? "  ·  mantida" : "")}{(old.Count > 0 ? $"  ·  resultado antigo: mudou {string.Join(", ", old)}" : "")}", status, tint, test.Summary, test.Lines);
    }

    private static (string, string) NameOf(Verdict verdict) => verdict switch
    {
        Verdict.Beneficial => ("Validada com benefício", "Good"), Verdict.NoBenefit => ("Sem benefício significativo", "Muted"), Verdict.Regression => ("Com regressão", "Bad"), Verdict.Inconclusive => ("Resultado inconclusivo", "Warn"), Verdict.Incompatible => ("Incompatível", "Warn"), _ => ("Não testada", "Muted"),
    };

    // ---- Botões principais

    [RelayCommand] private void SetTab(string tab) => Tab = tab;

    [RelayCommand]
    private async Task Analyze()
    {
        Tab = "Overview";
        await RunAsync("Analisando o computador e a rede", async cancellation =>
        {
            _analysis = await Boost.AnalyzeAsync(cancellation);
            _analyzedGame = Boost.Installation?.Executable;
            Findings = [.. _analysis.Findings.Select(f => new Cs2FindingRow(f)).GroupBy(r => GroupOf(r.Finding.Id)).OrderBy(g => g.Key.Order).Select(g => new FindingGroup(g.Key.Name, [.. g.OrderBy(r => r.Finding.Status is FindingStatus.AlreadyOptimized or FindingStatus.Unavailable or FindingStatus.NoBenefit)]))];
            ShowPrograms(_analysis.Programs);
        });
        await LoadAsync();
    }

    private static (int Order, string Name) GroupOf(string id) => id switch
    {
        "jogo" or "video" or "sombras" => (0, "Counter-Strike 2"), _ when id.StartsWith("inicio", StringComparison.Ordinal) => (0, "Counter-Strike 2"),
        "cpu-quente" or "monitor" or "memoria" or "memoria-livre" or "disco" or "disco-livre" or "cabo" => (1, "Computador"), "rede" or "roteador" or "trafego" or "servidor" => (3, "Rede"), _ => (2, "Windows"),
    };

    [RelayCommand]
    private async Task Follow(Cs2FindingRow row)
    {
        if (row.Finding.Edit is { } edit)
        {
            if (!await Ui.ConfirmAsync(new($"{Cs2SettingsManager.NameOf(edit)}: {Cs2SettingsManager.LabelOf(edit, edit.To).ToLowerInvariant()}?", row.Finding.Detail, [new("Como desfazer", "Nesta página ou no T9Recovery")], "Aplicar")) || Simulated()) return;
            if (await RunAsync("Aplicando", async _ =>
                {
                    await Boost.ApplyAsync(Cs2SettingsManager.NameOf(edit), [edit]);
                    Ui.Notify("Aplicado e conferido no Windows.", NoticeKind.Success);
                })) await Analyze();
            return;
        }

        if (row.Finding.Action == Cs2Advisor.ChooseGame) await ChooseGame();
        else if (row.Finding.Action is { } action && action.Contains(':'))
        {
            if (!Shell.OpenTool(action)) Ui.Notify("O Windows não abriu essa página.", NoticeKind.Warning);
        }
        else if (row.Finding.Action is { } page) Ui.Navigate(page);
    }

    private async Task ChooseGame()
    {
        if (Ui.PickExecutable("Aponte o cs2.exe") is not { } file) return;
        if (Cs2Locator.DirectoryOf(file) is null)
        {
            Ui.Notify("Esse arquivo não é o cs2.exe de uma instalação do jogo.", NoticeKind.Warning);
            return;
        }

        Save(s => s with { Executable = file });
        await Analyze();
    }

    /// <summary>Otimizar CS2: aplica o que tem fundamento e risco baixo. O que depende do computador fica para o teste A/B.</summary>
    [RelayCommand]
    private async Task Optimize()
    {
        if (IsBusy || !Ready(needsClosed: true)) return;
        var candidates = Boost.Video() is { Values.Count: > 0 } video ? Cs2Profiles.Plan(Boost.Settings.Profile, video, await Boost.MachineAsync(), Boost.FpsLimit()) : [];
        var plan = candidates.Where(o => o.Level == OptimizationLevel.Recommended).ToList();
        if (plan.Count == 0)
        {
            Ui.Notify(Boost.Video().Values.Count == 0 ? "As configurações do jogo não foram encontradas. Abra o CS2 uma vez com a sua conta." : "O jogo já está de acordo com este perfil.");
            return;
        }

        List<DialogLine> lines = [.. plan.SelectMany(o => o.Edits).Select(e => new DialogLine(Cs2SettingsManager.NameOf(e), $"{Cs2SettingsManager.LabelOf(e, e.From)} → {Cs2SettingsManager.LabelOf(e, e.To)}"))];
        if (candidates.Where(o => o.Level == OptimizationLevel.Experimental).Select(o => o.Name).ToList() is { Count: > 0 } experimental) lines.Add(new("Fora desta vez, só com teste", string.Join(", ", experimental)));
        if (!await Ui.ConfirmAsync(new($"Aplicar o perfil {ProfileText}?", "Resolução, proporção e modo de tela ficam como estão. O arquivo original é guardado antes.", lines, "Aplicar", Footnote: "O ganho só é conhecido depois de medir. Use Comparar com o original, em Otimizações.")) || Simulated()) return;
        await RunAsync("Aplicando", async _ =>
        {
            await Boost.ApplyPlanAsync(plan);
            Ui.Notify("Aplicado e conferido no arquivo do jogo. O ganho ainda não foi medido.", NoticeKind.Success);
        });
        await LoadAsync();
    }

    [RelayCommand]
    private async Task Benchmark()
    {
        Tab = "Benchmark";
        if (IsBusy || !await CanMeasureAsync()) return;
        if (!GameProbe.IsRunning)
        {
            Ui.Notify("Abra o CS2, entre no cenário escolhido e clique em Benchmark de novo.");
            return;
        }

        var options = Boost.Settings.Test.Clamped();
        if (!await Ui.ConfirmAsync(new("Medir o CS2?", "São três capturas seguidas. Volte para o jogo: a medição começa sozinha e um som avisa o começo e o fim de cada uma.",
                [new("Cenário", Boost.Settings.Scenario), new("Duração", $"Cerca de {Math.Ceiling((options.WarmupSeconds + 3 * options.CaptureSeconds + 16) / 60.0):0} minutos"), new("Muda alguma configuração", "Não")], "Medir", Footnote: "Não use em partidas online: elas nunca são iguais, e o resultado não serviria."))) return;
        if (await RunAsync("Preparando", async cancellation =>
            {
                await Boost.BenchmarkAsync(Progressing(), cancellation);
                Ui.Notify("Benchmark concluído.", NoticeKind.Success);
            })) Tab = "Overview";
        await LoadAsync();
    }

    [RelayCommand]
    private async Task Smart()
    {
        Tab = "Optimizations";
        if (IsBusy || !Ready(needsClosed: false) || !await CanMeasureAsync() || Simulated()) return;
        if (Boost.Test is not null)
        {
            Ui.Notify("Já há um teste em andamento. Siga o passo indicado no alto da página.");
            return;
        }

        var now = await Boost.ConditionsAsync("");
        if (Boost.Store.Benchmarks().FirstOrDefault()?.Typical is not { } typical || typical.Conditions.ChangesTo(now).Count > 0)
        {
            Ui.Notify("Faça um benchmark primeiro: é ele que mostra o que limita o FPS e o que vale a pena testar.", NoticeKind.Warning);
            Tab = "Benchmark";
            return;
        }

        var pending = (await Boost.CandidatesAsync()).Where(o => Boost.Store.ResultOf(o) is not { } r || r.Verdict == Verdict.Inconclusive || Cs2BoostService.Outdated(r, now).Count > 0).ToList();
        if (pending.Count == 0)
        {
            Ui.Notify("Tudo o que este computador permite já foi testado. Os resultados estão em Resultados.");
            return;
        }

        var options = Boost.Settings.Test.Clamped();
        var each = new Cs2Experiment { Id = "", OptimizationId = "", Name = "", Signature = "", Options = options };
        if (!await Ui.ConfirmAsync(new("Começar a Otimização inteligente?", "O T9Boost testa uma mudança por vez, com e sem ela, e só pede para manter o que melhorou de verdade. O resto é desfeito sozinho.",
                [new("Vai testar", string.Join(", ", pending.Select(o => o.Name))), new("Medição", $"Cerca de {Math.Ceiling(each.Remaining.TotalMinutes):0} minutos por mudança"), new("O que você faz", "Abre e fecha o CS2 quando pedido e coloca o mesmo cenário"), new("Cenário", Boost.Settings.Scenario)], "Começar", Footnote: "Pode parar quando quiser. O que já foi mantido continua."))) return;
        await RunAsync("Preparando", _ => Boost.StartQueueAsync(pending));
        await LoadAsync();
    }

    [RelayCommand]
    private async Task Restore()
    {
        if (IsBusy) return;
        var active = Boost.Manager.Active();
        if (active.Count == 0 && Boost.Test is null)
        {
            Ui.Notify("Não há ajuste do CS2 Boost para desfazer.");
            return;
        }

        if (!await Ui.ConfirmAsync(new("Restaurar as configurações?", "O jogo e o Windows voltam ao que eram antes do CS2 Boost. Um teste em andamento é cancelado.", [.. active.Select(c => new DialogLine(c.Name, "Será desfeito"))], "Restaurar", Footnote: "O que você mudou depois, dentro do jogo, não é sobrescrito.")) || Simulated()) return;
        await RunAsync("Restaurando", async _ => Report(await Boost.RevertAsync(null), Ui));
        await LoadAsync();
    }

    // ---- Otimizações e testes

    partial void OnProfileChanged(Choice<Cs2Profile>? value)
    {
        if (value is not null && value.Value != Boost.Settings.Profile) Save(s => s with { Profile = value.Value });
    }

    [RelayCommand]
    private async Task ApplyOne(OptimizationRow row)
    {
        if (IsBusy || !Ready(row.Optimization.NeedsGameClosed)) return;
        var o = row.Optimization;
        if (!await Ui.ConfirmAsync(new($"Aplicar {o.Name} sem testar?", $"{o.Why} O ganho neste computador só é conhecido com o teste.", [.. o.Edits.Select(e => new DialogLine(Cs2SettingsManager.NameOf(e), $"{Cs2SettingsManager.LabelOf(e, e.From)} → {Cs2SettingsManager.LabelOf(e, e.To)}")), new("Risco", o.Risk)], "Aplicar")) || Simulated()) return;
        await RunAsync("Aplicando", async _ =>
        {
            await Boost.ApplyAsync(o.Name, o.Edits);
            Ui.Notify($"{o.Name}: aplicado e conferido.", NoticeKind.Success);
        });
        await LoadAsync();
    }

    [RelayCommand]
    private async Task TestOne(OptimizationRow row)
    {
        if (IsBusy || !Ready(needsClosed: false) || !await CanMeasureAsync() || Simulated()) return;
        await RunAsync("Preparando", _ => Boost.StartTestAsync(row.Optimization));
        await LoadAsync();
    }

    [RelayCommand]
    private async Task CompareAll()
    {
        if (IsBusy || !Ready(needsClosed: true) || !await CanMeasureAsync() || Simulated()) return;
        if (!await Ui.ConfirmAsync(new("Comparar com o original?", "O T9Boost mede o jogo como era antes do CS2 Boost e com tudo o que está em vigor. Se o conjunto piorar, ele é desfeito.", [.. Applied.Select(a => new DialogLine(a.Change.Name, a.Changes))], "Começar"))) return;
        await RunAsync("Preparando", _ => Boost.StartFinalAsync());
        await LoadAsync();
    }

    [RelayCommand]
    private async Task Measure()
    {
        if (IsBusy || !await CanMeasureAsync()) return;
        await RunAsync("Preparando", cancellation => Boost.MeasureTestAsync(Progressing(), cancellation));
        await LoadAsync();
    }

    [RelayCommand]
    private async Task Decide(string keep)
    {
        var name = Boost.Test?.Name;
        await RunAsync("Guardando a decisão", _ => Boost.DecideAsync(keep == "true"));
        if (name is not null) Ui.Notify(keep == "true" ? $"{name}: mantida." : $"{name}: será desfeita{(GameProbe.IsRunning ? " quando o jogo fechar" : "")}.");
        await LoadAsync();
    }

    [RelayCommand]
    private async Task CancelTest()
    {
        var final = Boost.Test?.IsFinal == true;
        await RunAsync("Cancelando o teste", _ => Boost.CancelTestAsync());
        Ui.Notify(final ? "Comparação cancelada. As otimizações aprovadas ficam em vigor com o jogo fechado." : GameProbe.IsRunning ? "Teste cancelado. Se houver uma mudança em teste, ela é desfeita quando o jogo fechar." : "Teste cancelado. A mudança em teste foi desfeita.");
        await LoadAsync();
    }

    [RelayCommand]
    private async Task Undo(AppliedRow row)
    {
        if (IsBusy || Simulated()) return;
        await RunAsync("Desfazendo", async _ => Report(await Boost.RevertAsync(row.Change), Ui));
        await LoadAsync();
    }

    [RelayCommand]
    private void OpenGame()
    {
        if (!Shell.OpenTool("steam://rungameid/730")) Ui.Notify("A Steam não respondeu. Abra o jogo por ela.", NoticeKind.Warning);
    }

    [RelayCommand]
    private void VerifyFiles()
    {
        if (!Shell.OpenTool("steam://validate/730")) Ui.Notify("A Steam não respondeu.", NoticeKind.Warning);
    }

    [RelayCommand]
    private void CopyScenario()
    {
        if (Copy(Scenario ?? "")) Ui.Notify("Comando copiado. Cole no console do CS2.", NoticeKind.Success);
    }

    partial void OnScenarioChanged(string? value)
    {
        if (value is not null && value != Boost.Settings.Scenario) Save(s => s with { Scenario = value });
    }

    [RelayCommand]
    private Task Permit() => OverlaySettingsViewModel.RequestFramesAsync(Services, Ui);

    [RelayCommand]
    private Task Validate() => RunAsync("Conferindo", async cancellation =>
    {
        var checks = await Boost.ValidateAsync(Progressing(), cancellation);
        Checks = [.. checks.Select(c => new DialogLine($"{(c.Passed switch { true => "OK", false => "Falhou", _ => "Pendente" })}  ·  {c.Name}", c.Detail))];
    });

    [RelayCommand]
    private void CopyChecks()
    {
        if (Copy(string.Join("\r\n", Checks.Select(c => $"{c.Label}: {c.Value}").Prepend($"T9Boost {AppServices.Version}, CS2 Boost")))) Ui.Notify("Resultado copiado.", NoticeKind.Success);
    }

    // ---- Durante o jogo

    [RelayCommand]
    private Task ReadPrograms() => RunAsync("Observando os programas abertos", async cancellation =>
    {
        ShowPrograms(await Boost.ReadProgramsAsync(cancellation));
        if (Programs.Count == 0) Ui.Notify("Nenhum programa aberto está atrapalhando agora.", NoticeKind.Success);
    });

    private void ShowPrograms(IReadOnlyList<BackgroundProgram> found)
    {
        var chosen = Boost.Settings.Programs;
        // Um programa autorizado que está fechado agora continua na lista: de outro modo não haveria como retirá-lo.
        var closed = chosen.Where(c => found.All(f => !f.Path.Equals(c.Path, StringComparison.OrdinalIgnoreCase))).Select(c => new BackgroundProgram(c.Name, c.Path, "Fechado agora.", 0, null, 0, BackgroundPrograms.CanReopen(c.Path)));
        Programs = [.. found.Concat(closed).Select(p => new ProgramRow(p, chosen.FirstOrDefault(c => c.Path.Equals(p.Path, StringComparison.OrdinalIgnoreCase))?.Action, OnProgram))];
    }

    private void OnProgram(ProgramRow row)
    {
        Save(s => s with { Programs = [.. s.Programs.Where(p => !p.Path.Equals(row.Program.Path, StringComparison.OrdinalIgnoreCase)), .. row.Action.Value is { } action ? new BackgroundChoice[] { new(row.Program.Path, row.Program.Name, action) } : []] });
        if (Boost.Settings is { Programs.Count: > 0, ManageBackground: false }) ManagesPrograms = true;
        OnPropertyChanged(nameof(ManagesPrograms));
    }

    [RelayCommand] private void OpenCpuBoost() => Ui.Navigate("CpuBoost");

    // ---- Resultados

    [RelayCommand]
    private async Task Export(string format)
    {
        var json = format == "json";
        if (Ui.PickSaveFile("Exportar resultados", $"T9Boost-CS2-{DateTime.Now:yyyy-MM-dd-HHmm}.{format}", json ? "JSON (*.json)|*.json" : "Planilha CSV (*.csv)|*.csv") is not { } file) return;
        await RunAsync("Exportando", async cancellation =>
        {
            await File.WriteAllTextAsync(file, json ? Boost.Store.ToJson($"T9Boost {AppServices.Version}") : Boost.Store.ToCsv(), new System.Text.UTF8Encoding(!json), cancellation);
            Ui.Notify("Resultados exportados.", NoticeKind.Success);
        });
    }

    // ---- Apoio

    internal static void Report(RevertResult result, IUserInterface ui)
    {
        if (result.Kept.Count > 0) ui.Notify($"Desfeito. {string.Join(", ", result.Kept.Select(Cs2SettingsManager.NameOf).Distinct())} mudou depois e ficou como você deixou.", NoticeKind.Warning);
        else ui.Notify("Desfeito e conferido.", NoticeKind.Success);
    }

    /// <summary>Confere o que impede uma mudança agora e explica.</summary>
    private bool Ready(bool needsClosed)
    {
        var problem = Boost.Installation is null ? "O Counter-Strike 2 não foi encontrado. Use Analisar computador para apontar o cs2.exe." : needsClosed && Boost.IsRunning() ? "Feche o CS2 primeiro: aberto, ele regravaria as próprias configurações." : null;
        if (problem is not null) Ui.Notify(problem, NoticeKind.Warning);
        return problem is null;
    }

    private async Task<bool> CanMeasureAsync()
    {
        if (Services.Performance.FpsAccess == FpsAccess.Ready) return true;
        await Permit();
        return Services.Performance.FpsAccess == FpsAccess.Ready;
    }

    private bool Simulated()
    {
        if (!Services.Settings.Current.SimulationMode) return false;
        Ui.Notify("Modo de simulação: nada foi alterado.");
        return true;
    }

    private void Save(Func<Cs2Settings, Cs2Settings> change, bool react = false)
    {
        Services.Settings.Update(s => s with { Cs2 = change(s.Cs2) });
        if (react) _ = Boost.ReactAsync();
        else _ = LoadAsync();
    }

    private bool Copy(string text)
    {
        try
        {
            Clipboard.SetText(text);
            return true;
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            Ui.Notify("Outro programa está usando a área de transferência. Tente de novo.", NoticeKind.Warning);
            return false;
        }
    }

    private Progress<TestProgress> Progressing() => new(p =>
    {
        if (!IsBusy) return;
        IsIndeterminate = p.Percent == 0;
        Progress = p.Percent;
        ProgressText = p.Remaining > TimeSpan.Zero ? $"{p.Phase}  ·  {p.Remaining.ToString(@"m\:ss", Format.Culture)}" : p.Phase;
    });
}
