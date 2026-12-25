using System.Diagnostics;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using T9Boost.App.Services;
using T9Boost.Core.Common;
using T9Boost.Core.CpuBoost;
using T9Boost.Core.Diagnostics;
using T9Boost.Core.Performance;
using T9Boost.Core.Persistence;
using T9Boost.Core.Recovery;
using T9Boost.Windows;

namespace T9Boost.App.ViewModels;

public sealed record ProfileRow(CpuProfile Profile, string Name, string Summary, string Effect, bool IsActive, bool IsRecommended);

public sealed record CapabilityRow(string Name, string Level, string Tint, string Explanation);

public sealed record AdviceRow(Advice Advice)
{
    public string Facts => $"Benefício: {Advice.Benefit}  Risco: {Advice.Risk}  {(Advice.NeedsRestart ? "Exige desligar ou reiniciar." : "Não exige reiniciar.")}  {(Advice.CanUndo ? "Pode ser desfeito." : "Não pode ser desfeito.")}";
    public string Action => Advice.Action switch
    {
        AdviceAction.ActivateSensor => "Ativar leitura", AdviceAction.ApplyEco => "Usar Eco", AdviceAction.ApplyBalanced => "Usar Equilibrado", AdviceAction.OpenAdvanced => "Ver ajustes", AdviceAction.OpenMemory => "Ver programas", _ => "",
    };
}

/// <summary>Uma linha dos históricos de testes e de ajustes.</summary>
public sealed record RecordRow(string Title, string When, string Status, string Tint, IReadOnlyList<DialogLine> Lines, string? Note);

public sealed partial class BenchmarkRow(BenchmarkResult result) : ObservableObject
{
    public BenchmarkResult Result { get; } = result;
    public string Label { get; } = $"{Format.DateTime(result.StartedUtc)}  ·  {CpuBoostViewModel.NameOf(result.Kind)}  ·  {result.Conditions.PowerPlan}";
    public override string ToString() => Label;
}

public sealed partial class CpuBoostViewModel : PageViewModel
{
    private const string Missing = "Indisponível";
    private static readonly TimeSpan OwnInterval = TimeSpan.FromSeconds(5);
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private CpuIdentity? _cpu;
    private HardwareInventory? _hardware;
    private bool _visible;
    private (TimeSpan Cpu, long Stamp)? _ownReading;

    public CpuBoostViewModel(AppServices services, IUserInterface ui) : base(services, ui)
    {
        _period = Periods[1];
        _metric = Metrics[0];
        _duration = Durations[1];
    }

    private CpuBoostService Boost => Services.CpuBoost;

    [ObservableProperty] private string _tab = "Overview";
    [ObservableProperty] private string _processor = "Identificando o processador...";

    // Visão geral
    public TemperatureReadout Temperature { get; } = new();
    [ObservableProperty] private string _load = "—";
    [ObservableProperty] private string _clock = "—";
    [ObservableProperty] private string _power = "—";
    [ObservableProperty] private IReadOnlyList<double> _threads = [];
    [ObservableProperty] private IReadOnlyList<DialogLine> _live = [];
    [ObservableProperty] private IReadOnlyList<DialogLine> _other = [];
    [ObservableProperty] private string _rating = "Observando";
    [ObservableProperty] private string _ratingTint = "Muted";
    [ObservableProperty] private string _diagnosis = "";
    [ObservableProperty] private string _diagnosisDetail = "";
    [ObservableProperty] private IReadOnlyList<AdviceRow> _advice = [];
    [ObservableProperty] private IReadOnlyList<double> _chart = [];
    [ObservableProperty] private string _chartNote = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanTest))] private bool _hasTemperature;

    public IReadOnlyList<Choice<TimeSpan>> Periods { get; } = [new("1 min", TimeSpan.FromMinutes(1)), new("5 min", TimeSpan.FromMinutes(5)), new("15 min", TimeSpan.FromMinutes(15)), new("60 min", TimeSpan.FromMinutes(60))];
    public IReadOnlyList<Choice<CpuMetric>> Metrics { get; } = [new("Temperatura", CpuMetric.Temperature), new("Uso", CpuMetric.Load), new("Frequência", CpuMetric.Clock), new("Consumo", CpuMetric.Power)];
    [ObservableProperty] private Choice<TimeSpan> _period;
    [ObservableProperty] private Choice<CpuMetric> _metric;

    // Perfis
    [ObservableProperty] private IReadOnlyList<ProfileRow> _profiles = [];
    [ObservableProperty] private string _plan = "";
    [ObservableProperty] private bool _canUndo;
    [ObservableProperty] private IReadOnlyList<DialogLine> _applied = [];

    // Otimização inteligente e benchmark
    [ObservableProperty] private string _tuningMessage = "";
    [ObservableProperty] private IReadOnlyList<ComparisonLine> _tuningLines = [];
    [ObservableProperty] private IReadOnlyList<BenchmarkRow> _benchmarks = [];
    [ObservableProperty] private RecordRow? _lastBenchmark;
    [ObservableProperty] private BenchmarkRow? _before;
    [ObservableProperty] private BenchmarkRow? _after;
    [ObservableProperty] private IReadOnlyList<ComparisonLine> _comparison = [];
    [ObservableProperty] private string _comparisonNote = "";

    // Estabilidade
    public IReadOnlyList<Choice<int>> Durations { get; } = [new("5 minutos", 5), new("15 minutos", 15), new("30 minutos", 30), new("60 minutos", 60), new("Personalizado", 0)];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsCustom))] private Choice<int> _duration;
    [ObservableProperty] private double _customMinutes = 120;
    public bool IsCustom => Duration.Value == 0;
    [ObservableProperty] private IReadOnlyList<RecordRow> _stability = [];

    // Histórico e avançado
    [ObservableProperty] private IReadOnlyList<RecordRow> _optimizations = [];
    [ObservableProperty] private IReadOnlyList<CapabilityRow> _capabilities = [];
    [ObservableProperty] private IReadOnlyList<DialogLine> _machine = [];
    [ObservableProperty] private IReadOnlyList<GuideStep> _guide = [];
    [ObservableProperty] private IReadOnlyList<string> _biosSettings = [];
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(SaveNoteCommand))] private string? _biosSetting;
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(SaveNoteCommand))] private string _biosBefore = "";
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(SaveNoteCommand))] private string _biosAfter = "";
    [ObservableProperty] private IReadOnlyList<BiosNote> _biosNotes = [];
    [ObservableProperty] private string? _biosReminder;
    [ObservableProperty] private string? _toolName;
    [ObservableProperty] private string? _toolNote;
    [ObservableProperty] private string _fans = "";
    [ObservableProperty] private string _own = "Medindo...";

    /// <summary>Os testes que forçam o processador só existem com a temperatura à vista.</summary>
    public bool CanTest => HasTemperature;

    public IReadOnlyList<Choice<int>> Intervals { get; } = [new("Meio segundo", 500), new("1 segundo", 1000), new("2 segundos", 2000), new("5 segundos", 5000)];
    public Choice<int> Interval
    {
        get => Intervals.FirstOrDefault(i => i.Value == Services.Settings.Current.Overlay.IntervalMs) ?? Intervals[1];
        set => Services.Overlay.Save(o => o with { IntervalMs = value.Value });
    }

    public override void OnShown()
    {
        _visible = true;
        Services.Performance.Updated += OnUpdated;
        Boost.Store.Changed += OnRecords;
        Boost.Profiles.Changed += OnRecords;
        Services.CpuSensor.Changed += OnRecords;
        Services.Performance.AddViewer();
        Reload();
        if (_hardware is null) _ = IdentifyAsync();
        if (Services.Performance.Latest is { } latest) Show(latest);
    }

    public override void OnHidden()
    {
        _visible = false;
        Services.Performance.Updated -= OnUpdated;
        Boost.Store.Changed -= OnRecords;
        Boost.Profiles.Changed -= OnRecords;
        Services.CpuSensor.Changed -= OnRecords;
        Services.Performance.RemoveViewer();
        _ownReading = null;
    }

    [RelayCommand]
    private void SetTab(string tab)
    {
        Tab = tab;
        if (Services.Performance.Latest is { } latest) Show(latest);
    }

    partial void OnPeriodChanged(Choice<TimeSpan> value) => DrawChart();
    partial void OnMetricChanged(Choice<CpuMetric> value) => DrawChart();
    partial void OnBeforeChanged(BenchmarkRow? value) => Compare();
    partial void OnAfterChanged(BenchmarkRow? value) => Compare();

    internal static string NameOf(BenchmarkKind kind) => kind switch { BenchmarkKind.Quick => "Rápido", BenchmarkKind.Full => "Completo", _ => "Térmico" };

    // ---- Perfis

    [RelayCommand]
    private async Task Apply(ProfileRow row)
    {
        if (row.IsActive || IsBusy) return;
        if (row.Profile == CpuProfile.Original)
        {
            await Restore();
            return;
        }

        var definition = PowerProfiles.Find(row.Profile);
        List<DialogLine> lines = definition is null ? [] : [.. definition.Values.Where(v => v.Value.Plugged is not null && v.Key is not PowerSetting.MaximumState).Select(v => new DialogLine(PowerProfiles.NameOf(v.Key), PowerProfiles.Describe(v.Key, v.Value.Plugged!.Value)))];
        lines.Add(new("Como desfazer", "Nesta página ou no T9Recovery"));
        if (!await Ui.ConfirmAsync(new($"Aplicar o perfil {row.Name}?", $"{row.Summary} {row.Effect}", lines, "Aplicar", Footnote: "O T9Boost usa uma cópia do seu plano de energia. O plano original não é alterado."))) return;
        if (Simulated()) return;
        await RunAsync($"Aplicando o perfil {row.Name}", async cancellation =>
        {
            var record = await Boost.Profiles.ApplyAsync(row.Profile, cancellation);
            Services.Journal.RecordAdjustment($"CPU Boost: perfil {row.Name}", $"Plano anterior: {record.OriginalName}.");
            Ui.Notify($"Perfil {row.Name} ativo e conferido no Windows.{Effect(record)}", NoticeKind.Success);
        });
        Reload();
    }

    [RelayCommand]
    private async Task Undo()
    {
        if (Simulated()) return;
        await RunAsync("Desfazendo", async cancellation => Done(await Boost.Profiles.UndoLastAsync(cancellation)));
        Reload();
    }

    [RelayCommand]
    private async Task Restore()
    {
        if (Simulated()) return;
        await RunAsync("Restaurando", async cancellation => Done(await Boost.Profiles.RestoreAsync(cancellation)));
        Reload();
    }

    [RelayCommand]
    private Task RestoreDefaults() => Apply(new(CpuProfile.WindowsDefault, "Padrão do Windows", "Liga o plano Equilibrado que vem com o Windows.", "Se você personalizou esse plano, ele fica como você deixou.", false, false));

    private void Done(string? name)
    {
        if (name is null)
        {
            Ui.Notify("Não há ajuste do CPU Boost para desfazer.");
            return;
        }

        Services.Journal.RecordAdjustment("CPU Boost: ajuste desfeito", $"Em uso: {name}.");
        Ui.Notify($"Desfeito. Em uso: {name}.", NoticeKind.Success);
    }

    private bool Simulated()
    {
        if (!Services.Settings.Current.SimulationMode) return false;
        Ui.Notify("Modo de simulação: nada foi alterado.");
        return true;
    }

    private static string Effect(OptimizationRecord r) => r is { LoadedMhzBefore: { } before, LoadedMhzAfter: { } after }
        ? $" Com um núcleo em uso total: {Ghz(before)} antes, {Ghz(after)} agora.{(r.Profile == CpuProfile.Eco && LiveMonitor.NominalMhz is { } nominal && after > nominal * 1.05 ? " O turbo não desligou por completo: o efeito neste computador pode ser pequeno." : "")}" : "";

    // ---- Recomendações

    [RelayCommand]
    private Task Follow(AdviceRow row) => row.Advice.Action switch
    {
        AdviceAction.ActivateSensor => ActivateSensor(), AdviceAction.ApplyEco => ApplyNamed(CpuProfile.Eco), AdviceAction.ApplyBalanced => ApplyNamed(CpuProfile.Balanced), AdviceAction.OpenAdvanced => Go("Advanced"),
        AdviceAction.OpenMemory => Go("", "Memory"), _ => Go("Thermal"),
    };

    private Task Go(string tab, string? page = null)
    {
        if (page is not null) Ui.Navigate(page);
        else Tab = tab;
        return Task.CompletedTask;
    }

    private Task ApplyNamed(CpuProfile profile) => Profiles.FirstOrDefault(p => p.Profile == profile) is { } row ? Apply(row) : Task.CompletedTask;

    [RelayCommand] private Task ActivateSensor() => Services.CpuTemperature.ActivateAsync(Ui);

    // ---- Testes

    [RelayCommand]
    private async Task Benchmark(string kind)
    {
        var wanted = Enum.Parse<BenchmarkKind>(kind);
        if (wanted == BenchmarkKind.Thermal && !await EnsureTemperatureAsync()) return;
        await RunAsync("Preparando o teste", async cancellation =>
        {
            var result = await Boost.BenchmarkAsync(wanted, Progressing(), cancellation);
            if (!result.IsComplete) Ui.Notify(CpuBoostService.Describe(result.Stop)!, result.Stop == StopReason.Temperature ? NoticeKind.Warning : NoticeKind.Information);
            else if (result.Errors > 0) Ui.Notify("O processador errou cálculos durante o teste. Isso indica instabilidade.", NoticeKind.Error);
            else Ui.Notify("Benchmark concluído.", NoticeKind.Success);
        });
        Reload();
    }

    [RelayCommand]
    private async Task TestStability()
    {
        if (!await EnsureTemperatureAsync()) return;
        var minutes = IsCustom ? (int)Math.Clamp(CustomMinutes, 1, 720) : Duration.Value;
        if (!await Ui.ConfirmAsync(new("Iniciar o teste de estabilidade?", $"O processador vai trabalhar no máximo durante {minutes} minutos, com pausas. Salve o que estiver aberto: se um ajuste de BIOS estiver instável, o PC pode travar ou reiniciar.",
                [new("Para sozinho", "Com erro, perto do limite térmico ou se um jogo abrir"), new("Muda alguma configuração", "Não")], "Iniciar"))) return;
        await RunAsync("Preparando o teste", async cancellation =>
        {
            var result = await Boost.StabilityAsync(TimeSpan.FromMinutes(minutes), Progressing(), cancellation);
            var (text, tint) = Describe(result);
            Ui.Notify(text, tint == "Good" ? NoticeKind.Success : tint == "Bad" ? NoticeKind.Error : NoticeKind.Warning);
        });
        Reload();
    }

    [RelayCommand]
    private async Task Tune(string goal)
    {
        var wanted = Enum.Parse<TuningGoal>(goal);
        if (Simulated() || wanted == TuningGoal.Cooler && !await EnsureTemperatureAsync()) return;
        (TuningMessage, TuningLines) = ("", []);
        await RunAsync("Preparando a análise", async cancellation =>
        {
            var outcome = await Boost.TuneAsync(wanted, (before, candidates) => _dispatcher.InvokeAsync(() => AuthorizeAsync(wanted, before, candidates)).Task.Unwrap(), Progressing(), cancellation);
            if (outcome is null)
            {
                TuningMessage = "Nada foi alterado: a aplicação não foi autorizada.";
                return;
            }

            var lines = outcome.After is { } after ? BenchmarkComparison.Of(outcome.Before, after).Lines : [];
            (TuningMessage, TuningLines) = (outcome.Applied is { } a ? $"Perfil {PowerProfiles.NameOf(a.Profile)} mantido. {outcome.Message}" : outcome.Message, lines);
            if (outcome.Applied is not { } applied) return;
            Services.Journal.RecordAdjustment($"CPU Boost: perfil {PowerProfiles.NameOf(applied.Profile)}", $"Otimização inteligente. {outcome.Message}");
            if (!await Ui.ConfirmAsync(new($"Manter o perfil {PowerProfiles.NameOf(applied.Profile)}?", outcome.Message, [.. lines.Select(l => new DialogLine(l.Name, $"{l.Before} → {l.After}  ({l.Difference})"))], "Manter", Cancel: "Desfazer")))
            {
                await Boost.Profiles.UndoLastAsync(CancellationToken.None);
                TuningMessage = "Desfeito a seu pedido.";
            }
        });
        Reload();
    }

    private Task<bool> AuthorizeAsync(TuningGoal goal, BenchmarkResult before, IReadOnlyList<CpuProfile> candidates)
    {
        List<DialogLine> lines = [new("Todos os núcleos", $"{before.MultiScore:N0} pontos")];
        if (before.Readings.SettledTemperature is { } celsius) lines.Add(new("Temperatura no teste", $"{celsius:0} °C"));
        if (before.Readings.AverageWatts is { } watts) lines.Add(new("Consumo no teste", $"{watts:0} W"));
        if (before.Readings.ThrottledSeconds > 0) lines.Add(new("Tempo no limite térmico", $"{before.Readings.ThrottledSeconds:0} s"));
        lines.Add(new("Vai testar", string.Join(", depois ", candidates.Select(PowerProfiles.NameOf))));
        lines.Add(new("Risco", goal == TuningGoal.Cooler ? "O perfil Eco reduz o desempenho" : "Mais calor e consumo"));
        return Ui.ConfirmAsync(new("Testar os ajustes?", "O ponto de partida foi medido. Cada ajuste é aplicado, medido de novo e só fica se provar o benefício; senão, o T9Boost desfaz sozinho.", lines, "Testar", Footnote: "Leva até 5 minutos. São ajustes do Windows: nada muda na BIOS nem na tensão."));
    }

    private async Task<bool> EnsureTemperatureAsync()
    {
        if (Boost.CanReadTemperature) return true;
        await Services.CpuTemperature.ActivateAsync(Ui);
        for (var i = 0; i < 20 && !Boost.CanReadTemperature && Services.CpuSensor.State == CpuSensorState.Running; i++) await Task.Delay(250);
        return Boost.CanReadTemperature;
    }

    private Progress<TestProgress> Progressing() => new(p =>
    {
        if (!IsBusy) return;
        IsIndeterminate = p.Remaining == TimeSpan.Zero;
        Progress = p.Percent;
        ProgressText = p.Remaining > TimeSpan.Zero ? $"{p.Phase}  ·  faltam {(p.Remaining.TotalHours >= 1 ? p.Remaining.ToString(@"h\:mm\:ss", Format.Culture) : p.Remaining.ToString(@"m\:ss", Format.Culture))}{(Temperature.Text == "N/D" ? "" : $"  ·  {Temperature.Text}")}" : p.Phase;
    });

    // ---- BIOS

    private bool CanSaveNote() => BiosSetting is { Length: > 0 } && BiosBefore.Trim().Length > 0 && BiosAfter.Trim().Length > 0;

    [RelayCommand(CanExecute = nameof(CanSaveNote))]
    private void SaveNote()
    {
        Boost.Store.Save(new BiosNote { Id = Guid.NewGuid().ToString("N"), CreatedUtc = DateTime.UtcNow, Setting = BiosSetting!, Before = BiosBefore.Trim(), After = BiosAfter.Trim(), Board = BoardName });
        (BiosBefore, BiosAfter) = ("", "");
        Ui.Notify("Anotado. Para voltar atrás, use o valor de antes na BIOS.", NoticeKind.Success);
    }

    [RelayCommand] private void DeleteNote(BiosNote note) => Boost.Store.DeleteBiosNote(note.Id);
    [RelayCommand] private void OpenFirmware() => Shell.OpenTool("ms-settings:recovery");

    [RelayCommand]
    private void OpenTool()
    {
        if (_cpu is { } cpu && BiosGuide.OfficialTool(cpu) is { } tool) Shell.OpenTool(tool.Url);
    }

    // ---- Exibição

    private void OnUpdated(PerformanceState state) => _dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
    {
        if (_visible) Show(state);
    });

    private void OnRecords() => _dispatcher.BeginInvoke(() =>
    {
        if (_visible) Reload();
    });

    private string BoardName => _hardware is { } h ? $"{h.Motherboard.Manufacturer} {h.Motherboard.Model}".Trim() : "";
    private static string Ghz(double mhz) => $"{(mhz / 1000).ToString("0.00", Format.Culture)} GHz";
    private static string Unit(double? value, string format) => value is { } v ? v.ToString(format, Format.Culture) : Missing;

    internal void Show(PerformanceState state)
    {
        var s = state.Sample;
        Temperature.Set(state.Cpu, "Ative a leitura para ver a temperatura e proteger os testes.", detailed: true);
        HasTemperature = s.CpuTemperature is not null;
        switch (Tab)
        {
            case "Overview": ShowOverview(state); break;
            case "Thermal": ShowThermal(s); break;
            case "Advanced":
                ShowOwn();
                if (Capabilities.Count == 0) BuildCapabilities();
                break;
        }
    }

    private void ShowOverview(PerformanceState state)
    {
        var s = state.Sample;
        Load = s.CpuPercent is { } l ? Format.Percent(l) : Missing;
        Clock = s.CpuMhz is { } m ? Ghz(m) : Missing;
        Power = Unit(s.CpuWatts, "0 W");
        Threads = s.CpuThreads;
        Live =
        [
            new("Temperatura mínima, média e máxima", state.Cpu.Average is null ? Missing : $"{state.Cpu.Minimum:0}, {state.Cpu.Average:0} e {state.Cpu.Maximum:0} °C"),
            new("Limite térmico", s.CpuLimit is { } limit ? $"{limit.Celsius:0} °C" : Missing), new("Limitação por temperatura", s.CpuThrottling switch { true => "Sim, agora", false => "Não", _ => Missing }),
            new("Limitação por energia ou corrente", s.CpuPerformanceLimit switch { null => Missing, < 99.5 => $"Sim: o firmware limitou a {s.CpuPerformanceLimit:0}%", _ => "Nenhuma informada pelo Windows" }),
            new("Frequência efetiva", s.CpuEffectiveMhz is { } e ? Ghz(e) : Missing), new("Maior frequência registrada", Boost.History.MaximumMhz is { } max ? Ghz(max) : Missing), new("Tensão do processador", Unit(s.CpuVolts, "0.000 V")),
        ];
        Other =
        [
            new("Ventoinha do processador", s.Fans.FirstOrDefault(f => f.IsProcessor) is { } fan ? $"{fan.Rpm:N0} RPM" : Missing), new("Temperatura da placa-mãe", Unit(s.BoardTemperature, "0 °C")),
            new("Temperatura da placa de vídeo", Unit(s.GpuTemperature, "0 °C")), new("Uso da placa de vídeo", s.GpuPercent is { } g ? Format.Percent(g) : Missing),
        ];
        DrawChart();
        Diagnose();
    }

    private void ShowThermal(LiveSample s)
    {
        Fans = s.Fans.Count > 0 ? string.Join("\n", s.Fans.Select(f => $"{f.Name}: {f.Rpm:N0} RPM")) : HasTemperature ? "O leitor não reconheceu as ventoinhas desta placa-mãe." : "Ative a leitura da temperatura para ver as ventoinhas.";
        Diagnose();
    }

    private void Diagnose()
    {
        var d = Boost.Advisor.Evaluate(_cpu?.TdpWatts);
        (Diagnosis, DiagnosisDetail) = (d.Title, d.Detail);
        (Rating, RatingTint) = d.Rating switch
        {
            HealthRating.Excellent => ("Excelente", "Good"), HealthRating.Normal => ("Normal", "Good"), HealthRating.Attention => ("Atenção", "Warn"), HealthRating.High => ("Elevado", "Hot"), HealthRating.Critical => ("Crítico", "Bad"), _ => ("Sem avaliação", "Muted"),
        };
        // A lista só é refeita quando muda, para não piscar nem gastar processamento a cada segundo.
        if (!Advice.Select(a => a.Advice).SequenceEqual(d.Advice)) Advice = [.. d.Advice.Select(a => new AdviceRow(a))];
    }

    private void DrawChart()
    {
        var values = Boost.History.Read(Metric.Value, Period.Value, DateTime.UtcNow);
        if (values.Count == 0)
        {
            (Chart, ChartNote) = ([], "Sem leituras neste período.");
            return;
        }

        var (scale, format) = Metric.Value switch { CpuMetric.Temperature => (1.0, "0 °C"), CpuMetric.Load => (1.0, "0'%'"), CpuMetric.Clock => (100 / Math.Max(1, values.Max()), "N0"), _ => (100 / Math.Max(1, values.Max()), "0 W") };
        Chart = [.. values.Select(v => v * scale)];
        var unit = Metric.Value == CpuMetric.Clock ? " MHz" : "";
        string Text(double v) => v.ToString(format, Format.Culture) + unit;
        ChartNote = $"Mínimo {Text(values.Min())}  ·  média {Text(values.Average())}  ·  máximo {Text(values.Max())}";
    }

    /// <summary>Consumo do próprio T9Boost, medido no processo, sem estimativas.</summary>
    private void ShowOwn()
    {
        if (_ownReading is { } recent && Stopwatch.GetElapsedTime(recent.Stamp) < OwnInterval) return;
        using var process = Process.GetCurrentProcess();
        var cpu = process.TotalProcessorTime;
        if (_ownReading is { } before) Own = $"{(100 * (cpu - before.Cpu) / Stopwatch.GetElapsedTime(before.Stamp) / Environment.ProcessorCount).ToString("0.0", Format.Culture)}% do processador e {Format.Bytes(process.PrivateMemorySize64)} de memória";
        _ownReading = (cpu, Stopwatch.GetTimestamp());
    }

    private async Task IdentifyAsync()
    {
        try
        {
            _hardware = await Boost.HardwareAsync();
        }
        catch (Exception e)
        {
            LocalLog.Error("Identificação do processador.", e);
            Processor = "O Windows não informou o modelo do processador.";
            return;
        }

        var (h, cpu) = (_hardware, _cpu = CpuIdentity.Parse(_hardware.Cpu?.Name, _hardware.Cpu?.Manufacturer));
        Processor = $"{cpu.Name}{(h.Cpu is { } c ? $"  ·  {c.Cores} núcleos e {c.Threads} threads" : "")}";
        Machine =
        [
            new("Processador", cpu.Name), new("Arquitetura", cpu.Architecture ?? Missing), new("Geração", cpu.Generation ?? Missing), new("Núcleos e threads", h.Cpu is { } n ? $"{n.Cores} e {n.Threads}" : Missing),
            new("Frequência base", LiveMonitor.NominalMhz is { } nominal ? Ghz(nominal) : Missing), new("Limite térmico", Thermals.ForProcessor(cpu.Name, null) is { } l ? $"{l.Celsius:0} °C" : "Informado durante a leitura, se o processador fornecer"),
            new("Placa-mãe", BoardName is { Length: > 0 } b ? b : Missing), new("Chipset", Chipsets.FromBoard(h.Motherboard.Model) ?? Missing), new("BIOS", $"{h.Motherboard.BiosVersion ?? Missing}{(h.Motherboard.BiosDate is { } date ? $", de {Format.Date(date)}" : "")}"),
            new("Windows", $"{h.Windows.Edition} {h.Windows.DisplayVersion} ({h.Windows.Build}.{h.Windows.Revision})"),
        ];
        Guide = BiosGuide.Steps(cpu, BoardName);
        BiosSettings = BiosGuide.Settings(cpu, Chipsets.FromBoard(h.Motherboard.Model));
        BiosSetting = BiosSettings.FirstOrDefault();
        (ToolName, ToolNote) = BiosGuide.OfficialTool(cpu) is { } tool ? ($"Abrir página do {tool.Name}", tool.Note) : (null, null);
        BuildCapabilities();
        RemindBios();
    }

    /// <summary>Ligar ou perder o leitor muda o que dá para verificar.</summary>
    partial void OnHasTemperatureChanged(bool value) => BuildCapabilities();

    private void BuildCapabilities()
    {
        if (_cpu is not { } cpu || _hardware is not { } h) return;
        IReadOnlySet<PowerSetting> supported;
        try
        {
            supported = Boost.Profiles.Supported();
        }
        catch (InvalidOperationException)
        {
            supported = new HashSet<PowerSetting>();
        }

        Capabilities = [.. Compatibility.Build(new(cpu, Chipsets.FromBoard(h.Motherboard.Model), Services.Performance.Latest?.Sample, Services.CpuSensor.State == CpuSensorState.Running, supported)).Select(c => new CapabilityRow(c.Name, c.LevelText, c.Level switch
        {
            SupportLevel.Available => "Good", SupportLevel.Limited => "Warn", SupportLevel.RequiresBios or SupportLevel.RequiresOfficialTool => "Accent", _ => "Muted",
        }, c.Explanation))];
    }

    private void Reload()
    {
        try
        {
            var (active, change) = Boost.Profiles.Current();
            var original = change is not null && Guid.TryParse(change.Original, out _) ? Boost.Store.Optimizations().FirstOrDefault(o => o.RevertedUtc is null)?.OriginalName : null;
            Plan = $"Plano de energia em uso: {Boost.Profiles.PlanName()}";
            CanUndo = change is not null;
            Profiles =
            [
                new(CpuProfile.Original, "Original", original is { Length: > 0 } name ? $"O plano de antes do T9Boost: {name}." : "O seu plano de energia, sem nada do T9Boost.", "Nada fica rodando em segundo plano.", active == CpuProfile.Original, false),
                new(CpuProfile.Eco, "Eco", "Menos calor, consumo e ruído. Desliga o turbo pelo Windows.", "Jogos e programas pesados ficam mais lentos. Não é o Eco Mode da AMD, que fica na BIOS.", active == CpuProfile.Eco, false),
                new(CpuProfile.Balanced, "Equilibrado", "Turbo eficiente: acelera quando compensa.", "Bom para o dia a dia, Photoshop e jogos.", active == CpuProfile.Balanced, true),
                new(CpuProfile.Gaming, "Jogos", "Resposta mais rápida do processador, sem fixar a frequência no máximo.", "Mais calor e consumo. O resultado depende do jogo e do processador: compare com o benchmark.", active == CpuProfile.Gaming, false),
            ];
        }
        catch (InvalidOperationException e)
        {
            (Plan, Profiles) = (e.Message, []);
        }

        var records = Boost.Store.Optimizations();
        Applied = records.FirstOrDefault(o => o is { Verified: true, RevertedUtc: null }) is { } current ? Lines(current) : [];
        Optimizations = [.. records.Select(o => new RecordRow($"Perfil {PowerProfiles.NameOf(o.Profile)}", Format.DateTime(o.AppliedUtc), o.Failure is not null ? "Não aplicado" : o.RevertedUtc is { } r ? $"Desfeito em {Format.DateTime(r)}" : o.Verified ? "Em uso, conferido" : "Não conferido",
            o.Failure is not null ? "Bad" : o.RevertedUtc is not null ? "Muted" : o.Verified ? "Good" : "Warn", Lines(o), o.Failure ?? o.TestResult))];
        var benchmarks = Boost.Store.Benchmarks();
        Benchmarks = [.. benchmarks.Where(b => b.IsComplete).Select(b => new BenchmarkRow(b))];
        LastBenchmark = benchmarks.Count > 0 ? Describe(benchmarks[0]) : null;
        // Sugere a comparação mais útil: o teste mais recente contra o anterior do mesmo tipo.
        After = Benchmarks.FirstOrDefault();
        Before = After is { } last ? Benchmarks.Skip(1).FirstOrDefault(b => b.Result.Kind == last.Result.Kind) : null;
        Stability = [.. Boost.Store.StabilityTests().Select(t =>
        {
            var (text, tint) = Describe(t);
            return new RecordRow(text, $"{Format.DateTime(t.StartedUtc)}  ·  {t.PowerPlan}", $"{Minutes(t.DurationSeconds)} de {Minutes(t.PlannedSeconds)}", tint,
                [new("Cálculos conferidos", t.Interrupted ? Missing : Format.Count(t.Blocks)), new("Erros de cálculo", Format.Count(t.Errors)), new("Erros de hardware no Windows", t.HardwareErrors is { } w ? Format.Count(w) : Missing), .. Lines(t.Readings)],
                t.NeedsLongerTest ? "Recomendado um teste de 30 minutos ou mais: um teste curto não garante estabilidade." : t.Interrupted ? "O T9Boost ou o computador fechou no meio do teste." : CpuBoostService.Describe(t.Stop));
        })];
        BiosNotes = Boost.Store.BiosNotes();
        RemindBios();
        if (_hardware is not null) BuildCapabilities();
    }

    /// <summary>Depois de reiniciar com uma mudança anotada, o próximo passo é testar.</summary>
    private void RemindBios() => BiosReminder = _hardware is { } h && Boost.Store.BiosNotes(1).FirstOrDefault() is { } note && h.Windows.BootedUtc > note.CreatedUtc && !Boost.Store.StabilityTests(1).Any(t => t.StartedUtc > h.Windows.BootedUtc)
        ? $"O PC reiniciou depois de você anotar {note.Setting}: {note.After}. Rode o teste de estabilidade antes de confiar nessa mudança." : null;

    private void Compare()
    {
        if (Before is not { } a || After is not { } b || a == b)
        {
            (Comparison, ComparisonNote) = ([], Benchmarks.Count < 2 ? "Faça o mesmo benchmark antes e depois de uma mudança para comparar." : "Escolha dois testes diferentes.");
            return;
        }

        var c = BenchmarkComparison.Of(a.Result, b.Result);
        (Comparison, ComparisonNote) = (c.Lines, c.Refusal is { } refusal ? $"Não dá para comparar. {refusal}" : string.Join(" ", ["Diferenças abaixo de 2% são variação normal.", .. c.Notes]));
    }

    private static RecordRow Describe(BenchmarkResult r) => new($"{NameOf(r.Kind)}  ·  {r.Conditions.PowerPlan}", Format.DateTime(r.StartedUtc), r.IsComplete ? r.Errors > 0 ? "Erros de cálculo" : "Concluído" : "Interrompido", r.Errors > 0 ? "Bad" : r.IsComplete ? "Good" : "Warn",
    [
        new("Um núcleo", r.SingleScore is { } one ? $"{one:N0} pontos" : "Não medido"), new("Todos os núcleos", r.MultiScore is { } all ? $"{all:N0} pontos" : "Não medido"), new("Pontos por watt", Unit(r.Efficiency, "N1")), .. Lines(r.Readings),
        new("Tempo", $"{r.DurationSeconds:0} s"), new("Erros de cálculo", Format.Count(r.Errors)),
    ], CpuBoostService.Describe(r.Stop));

    internal static (string Text, string Tint) Describe(StabilityResult r) => r.Verdict switch
    {
        StabilityVerdict.NoErrors => ("Nenhum erro detectado durante o teste", "Good"), StabilityVerdict.Unstable => ("Instabilidade detectada", "Bad"),
        StabilityVerdict.StoppedByTemperature => ("Teste interrompido por temperatura", "Hot"), _ => ("Teste inconclusivo", "Warn"),
    };

    private static string Minutes(double seconds) => seconds < 60 ? $"{seconds:0} s" : $"{seconds / 60:0} min";

    private static List<DialogLine> Lines(TestReadings r) =>
    [
        new("Temperatura média e máxima", r.AverageTemperature is null ? Missing : $"{r.AverageTemperature:0} e {r.MaximumTemperature:0} °C"), new(r.IsEffectiveClock ? "Frequência efetiva média" : "Frequência média", r.AverageMhz is { } m ? Ghz(m) : Missing),
        new("Consumo médio e máximo", r.AverageWatts is null ? Missing : $"{r.AverageWatts:0} e {r.MaximumWatts:0} W"), new("Tempo no limite térmico", Unit(r.ThrottledSeconds, "0 s")),
    ];

    private static List<DialogLine> Lines(OptimizationRecord o)
    {
        static string Text(PowerSetting setting, uint? value) => value is { } v ? PowerProfiles.Describe(setting, v) : "?";
        List<DialogLine> lines = [.. o.Changes.Select(c => new DialogLine(PowerProfiles.NameOf(c.Setting), c.Confirmed is null ? "O Windows não oferece neste computador" : c.Before == c.After ? $"{Text(c.Setting, c.After)}, sem mudança" : $"{Text(c.Setting, c.Before)} → {Text(c.Setting, c.After)}"))];
        lines.Add(new("Plano original", o.OriginalName));
        if (o is { LoadedMhzBefore: { } before, LoadedMhzAfter: { } after }) lines.Add(new("Um núcleo em uso total", $"{Ghz(before)} → {Ghz(after)}"));
        return lines;
    }
}
