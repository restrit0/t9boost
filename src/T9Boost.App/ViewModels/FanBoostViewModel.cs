using System.IO;
using System.Text;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using T9Boost.App.Services;
using T9Boost.Core.Common;
using T9Boost.Core.Fans;
using T9Boost.Core.Performance;
using T9Boost.Core.Persistence;
using T9Boost.Windows;
using T9Boost.Windows.Fans;

namespace T9Boost.App.ViewModels;

public sealed record FanProfileRow(FanProfile Profile, string Name, string Summary, bool IsActive);

public sealed record CoolingRow(string Text, string Tint);

/// <summary>Uma ventoinha na lista. Atualizada no lugar, para a edição do nome não ser interrompida pela próxima leitura.</summary>
public sealed partial class FanRow(FanBoostViewModel owner, string id, string connector) : ObservableObject
{
    [ObservableProperty] private string _name = connector;
    [ObservableProperty] private string _rotation = "";
    [ObservableProperty] private string _control = "";
    [ObservableProperty] private string _state = "";
    [ObservableProperty] private string _tint = "Muted";
    [ObservableProperty] private string _response = "";
    [ObservableProperty] private bool _isOpen;
    [ObservableProperty] private bool _canManage;

    public string Id { get; } = id;
    public string Connector { get; } = connector;
    public string Hint => $"Conector informado pela placa-mãe: {Connector}. O lugar da ventoinha no gabinete só você sabe.";
    public IReadOnlyList<string> Suggestions => FanNames.Suggestions;

    public string Label
    {
        get => owner.Preference(Id).Label;
        set => owner.SavePreference(Id, f => f with { Label = value.Trim() });
    }

    public bool IsManaged
    {
        get => owner.Preference(Id).Managed && CanManage;
        set => owner.SavePreference(Id, f => f with { Managed = value });
    }

    [RelayCommand] private void Toggle() => IsOpen = !IsOpen;
    [RelayCommand] private void Suggest(string name) => Label = name;
    internal void Refresh() => OnPropertyChanged(string.Empty);
}

/// <summary>Seção Fan Boost do CPU Boost.</summary>
public sealed partial class FanBoostViewModel : PageViewModel
{
    private const string Missing = "Não disponível";
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private bool _visible, _loading;
    private string _board = "";
    private CoolingStatus? _status;
    private string? _bios;

    public FanBoostViewModel(AppServices services, IUserInterface ui) : base(services, ui)
    {
        Chart = new HistoryChart(services.CpuBoost.History, HistoryChart.CoolingMetrics);
        _turboDuration = Durations.FirstOrDefault(d => d.Value == Options.TurboMinutes) ?? Durations[1];
        Steps =
        [
            new(1, "Reinicie o PC e abra a BIOS", "O botão abaixo leva às opções de recuperação do Windows, de onde se chega à BIOS sem acertar a tecla."),
            new(2, "Abra o Smart Fan", "É o nome do controle de ventoinhas nas placas Gigabyte. Em outras marcas o nome muda: siga o manual da placa."),
            new(3, "Escolha CPU_FAN ou SYS_FAN", "CPU_FAN é o conector do cooler do processador. SYS_FAN são os das ventoinhas do gabinete."),
            new(4, "Escolha a velocidade", "Full Speed deixa sempre no máximo. Uma curva personalizada sobe com a temperatura e faz menos barulho no dia a dia."),
            new(5, "Confira o modo do conector", "PWM para ventoinhas de 4 pinos compatíveis. Voltage, ou DC, para as de 3 pinos. No modo errado, a ventoinha pode não mudar de velocidade."),
            new(6, "Salve e saia", "Se for uma bomba de water cooler, use a velocidade indicada pelo fabricante dela."),
        ];
    }

    private FanBoostService Fan => Services.FanBoost;
    private FanSettings Options => Services.Settings.Current.Fans;
    public HistoryChart Chart { get; }

    // Resumo
    [ObservableProperty] private string _temperature = Missing;
    [ObservableProperty] private string _temperatureTint = "Muted";
    [ObservableProperty] private string _temperatureNote = "";
    [ObservableProperty] private string _cooler = Missing;
    [ObservableProperty] private string _coolerNote = "";
    [ObservableProperty] private string _state = "Observando";
    [ObservableProperty] private string _stateTint = "Muted";
    [ObservableProperty] private string _stateNote = "";
    [ObservableProperty] private string _detected = Missing;
    [ObservableProperty] private string _detectedNote = "";
    [ObservableProperty] private string _message = "";

    // Turbo e perfis
    public IReadOnlyList<Choice<int>> Durations { get; } = [new("5 minutos", 5), new("15 minutos", 15), new("30 minutos", 30), new("1 hora", 60), new("Até desligar", 0)];
    [ObservableProperty] private Choice<int> _turboDuration;
    [ObservableProperty] private bool _isTurbo;
    [ObservableProperty] private string _turboNote = "";
    [ObservableProperty] private bool _isActive;
    [ObservableProperty] private IReadOnlyList<FanProfileRow> _profiles = [];
    [ObservableProperty] private IReadOnlyList<FanRow> _fans = [];
    [ObservableProperty] private IReadOnlyList<DialogLine> _readOnlyFans = [];
    [ObservableProperty] private bool _hasFans;

    // Diagnóstico
    [ObservableProperty] private IReadOnlyList<CoolingRow> _findings = [];
    private IReadOnlyList<FanConflicts.Conflict> _conflicts = [];

    // Curvas
    [ObservableProperty] private IReadOnlyList<Choice<string>> _curveFans = [];
    [ObservableProperty] private Choice<string>? _curveFan;
    [ObservableProperty] private FanCurve? _curve;
    [ObservableProperty] private FanRole _curveRole;
    [ObservableProperty] private string _curveProblem = "";
    /// <summary>Temperatura que comanda a curva aberta.</summary>
    [ObservableProperty] private double? _reference;
    [ObservableProperty] private double? _limit;
    public IReadOnlyList<Choice<FanSource>> Sources { get; } = [new("Processador", FanSource.Processor), new("Placa de vídeo", FanSource.Graphics), new("A mais quente das duas", FanSource.Hottest), new("Placa-mãe", FanSource.Board)];
    [ObservableProperty] private Choice<FanSource>? _source;
    [ObservableProperty] private IReadOnlyList<Choice<SavedFanProfile>> _saved = [];
    [ObservableProperty] private Choice<SavedFanProfile>? _savedProfile;
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(SaveProfileCommand))] private string _profileName = "";

    // Avançado
    [ObservableProperty] private bool _isAdvanced;
    [ObservableProperty] private IReadOnlyList<DialogLine> _hardware = [];
    public IReadOnlyList<Core.CpuBoost.GuideStep> Steps { get; }
    public IReadOnlyList<Choice<int>> Delays { get; } = [new("3 segundos", 3), new("8 segundos", 8), new("15 segundos", 15), new("30 segundos", 30)];
    public IReadOnlyList<Choice<int>> Keeps { get; } = [new("1 minuto", 1), new("3 minutos", 3), new("5 minutos", 5), new("10 minutos", 10)];

    public bool Smart
    {
        get => Options.Smart;
        set => Save(f => f with { Smart = value });
    }

    public bool GamingCooling
    {
        get => Options.GamingCooling;
        set => Save(f => f with { GamingCooling = value });
    }

    public Choice<int> Delay
    {
        get => Delays.FirstOrDefault(d => d.Value == Options.SlowDownSeconds) ?? Delays[1];
        set => Save(f => f with { SlowDownSeconds = value.Value });
    }

    public Choice<int> Keep
    {
        get => Keeps.FirstOrDefault(d => d.Value == Options.GamingMinutes) ?? Keeps[1];
        set => Save(f => f with { GamingMinutes = value.Value });
    }

    internal static string NameOf(FanProfile profile) => profile switch
    {
        FanProfile.Bios => "Padrão da BIOS", FanProfile.Silent => "Silencioso", FanProfile.Balanced => "Equilibrado", FanProfile.Performance => "Desempenho", FanProfile.Gaming => "Jogos", _ => "Personalizado",
    };

    private static string Describe(FanProfile profile) => profile switch
    {
        FanProfile.Bios => "Quem controla é a placa-mãe, como está na BIOS.", FanProfile.Silent => "Menos ruído em uso leve. Também acelera quando esquenta.", FanProfile.Balanced => "Bom para o dia a dia.",
        FanProfile.Performance => "Resposta mais forte ao calor em tarefas pesadas.", FanProfile.Gaming => "Ventilação reforçada para partidas longas.", _ => "Usa as suas curvas.",
    };

    public override void OnShown()
    {
        _visible = true;
        Fan.Changed += OnChanged;
        LoadSaved();
        _ = FindConflictsAsync();
        if (Services.Performance.Latest is { } latest) Show(latest);
    }

    public override void OnHidden()
    {
        _visible = false;
        Fan.Changed -= OnChanged;
    }

    internal void Identify(string board, string? bios)
    {
        (_board, _bios) = (board, bios);
        if (Services.Performance.Latest is { } latest) Show(latest);
    }

    internal FanPreference Preference(string id) => Options.Of(id);

    internal void SavePreference(string id, Func<FanPreference, FanPreference> change)
    {
        Save(f => f.With(change(f.Of(id))));
        if (Services.Performance.Latest is { } latest) Show(latest);
    }

    private void Save(Func<FanSettings, FanSettings> change)
    {
        Fan.Save(change);
        Try(Fan.Refresh);
    }

    private void Try(Action action)
    {
        try
        {
            action();
        }
        catch (InvalidOperationException e)
        {
            Ui.Notify(e.Message, NoticeKind.Warning);
        }
    }

    partial void OnTurboDurationChanged(Choice<int> value) => Fan.Save(f => f with { TurboMinutes = value.Value });

    // ---- Controle

    /// <summary>Explica uma vez o que muda, garante a leitura da temperatura e pede a autorização do Windows.</summary>
    private async Task<bool> OpenAsync()
    {
        if (Services.Settings.Current.SimulationMode)
        {
            Ui.Notify("Modo de simulação: nada foi alterado.");
            return false;
        }

        if (Fan.State == FanSessionState.Running) return true;
        if (!Options.Accepted)
        {
            if (!await Ui.ConfirmAsync(new("Controlar as ventoinhas pelo T9Boost?", "O T9Boost passa a definir a velocidade das ventoinhas da placa-mãe pela temperatura. Um processo pequeno roda como administrador só enquanto o controle estiver ativo.",
                [
                    new("Tem water cooler?", "Se a bomba estiver em um conector CPU_FAN ou SYS_FAN, desmarque-o na lista antes de aplicar um perfil"), new("Ao fechar o T9Boost", "As ventoinhas voltam para a BIOS"),
                    new("Se algo falhar", "Elas vão a 100%, nunca a uma velocidade baixa"), new("BIOS", "Nada é gravado nela"),
                ], "Continuar", Footnote: "Se você joga FACEIT, confira antes: ele já bloqueou versões antigas do driver de leitura PawnIO."))) return false;
            Fan.Save(f => f with { Accepted = true });
        }

        if (!CpuSensors.IsDriverInstalled)
        {
            await Services.CpuTemperature.ActivateAsync(Ui);
            if (!CpuSensors.IsDriverInstalled) return false;
        }

        FanSessionState state = default;
        if (!await RunAsync("Aguardando a autorização do Windows", async _ => state = await Fan.OpenAsync())) return false;
        if (state == FanSessionState.Declined) Ui.Notify("A autorização do Windows não foi concedida. Nada foi alterado.", NoticeKind.Warning);
        else if (state == FanSessionState.Failed) Ui.Notify(Fan.Error ?? "O controle das ventoinhas não respondeu.", NoticeKind.Error);
        return state == FanSessionState.Running;
    }

    [RelayCommand]
    private async Task Activate()
    {
        if (await OpenAsync()) Ui.Notify("Controle pronto. Escolha um perfil ou use o Turbo Cooling.", NoticeKind.Success);
    }

    [RelayCommand]
    private async Task Turbo()
    {
        if (Fan.Status is { IsTurbo: true })
        {
            Fan.EndTurbo();
            Ui.Notify($"Turbo Cooling desligado. Volta ao perfil {NameOf(Fan.Active)}.");
            return;
        }

        if (!await OpenAsync()) return;
        await RunAsync("Ligando o Turbo Cooling", async cancellation =>
        {
            var controlled = await Fan.TurboAsync(TurboDuration.Value, cancellation);
            if (controlled.Count == 0)
            {
                Fan.EndTurbo();
                Ui.Notify("Nenhuma ventoinha aceitou o comando. O Turbo Cooling não foi ligado. Use as orientações da BIOS, em Avançado.", NoticeKind.Error);
            }
            else Ui.Notify($"Turbo Cooling em 100%, conferido em {string.Join(", ", controlled.Select(Fan.NameOf))}. A rotação está sendo acompanhada.", NoticeKind.Success);
        });
    }

    [RelayCommand]
    private async Task Choose(FanProfileRow row)
    {
        if (IsBusy || row.IsActive) return;
        if (row.Profile == FanProfile.Bios)
        {
            await Restore();
            return;
        }

        await ApplyAsync(row.Profile);
    }

    private async Task ApplyAsync(FanProfile profile)
    {
        if (!await OpenAsync()) return;
        await RunAsync($"Aplicando o perfil {NameOf(profile)}", async cancellation =>
        {
            var controlled = await Fan.ApplyAsync(profile, cancellation);
            if (controlled.Count > 0) Ui.Notify($"Perfil {NameOf(profile)} em uso, conferido em {string.Join(", ", controlled.Select(Fan.NameOf))}.", NoticeKind.Success);
            else Ui.Notify("Nenhuma ventoinha aceitou o comando. Elas continuam com a BIOS.", NoticeKind.Error);
        });
    }

    [RelayCommand]
    private Task Restore() => Fan.State != FanSessionState.Running ? Task.CompletedTask : RunAsync("Devolvendo as ventoinhas à BIOS", async _ =>
    {
        var left = await Fan.RestoreAsync();
        if (left.Count == 0) Ui.Notify("Padrão restaurado. Quem controla as ventoinhas é a BIOS.", NoticeKind.Success);
        else Ui.Notify($"Sem confirmação de {string.Join(", ", left.Select(Fan.NameOf))}: ficou em 100%. Reiniciar o PC devolve o controle.", NoticeKind.Warning);
    });

    // ---- Diagnóstico

    [RelayCommand]
    private async Task Test()
    {
        if (!await OpenAsync()) return;
        await RunAsync("Testando as ventoinhas", async cancellation =>
        {
            await Fan.TestAsync(new Progress<(string Text, double Percent)>(p => (IsIndeterminate, ProgressText, Progress) = (false, p.Text, p.Percent)), cancellation);
            Ui.Notify("Teste concluído. O resultado está no diagnóstico.", NoticeKind.Success);
        });
        await FindConflictsAsync();
    }

    private async Task FindConflictsAsync()
    {
        try
        {
            _conflicts = await Task.Run(FanBoostService.Conflicts);
        }
        catch (InvalidOperationException e)
        {
            LocalLog.Error("Programas que controlam ventoinhas.", e);
        }

        if (_visible && Services.Performance.Latest is { } latest) Show(latest);
    }

    [RelayCommand]
    private async Task ExportReport()
    {
        if (Ui.PickSaveFile("Exportar relatório", $"T9Boost-refrigeracao-{DateTime.Now:yyyy-MM-dd-HHmm}.csv", "Planilha CSV (*.csv)|*.csv") is not { } file) return;
        await RunAsync("Exportando", async _ =>
        {
            await File.WriteAllTextAsync(file, Services.CpuBoost.History.ToCsv(Chart.Period.Value, DateTime.UtcNow), new UTF8Encoding(true));
            Ui.Notify("Relatório exportado.", NoticeKind.Success);
        });
    }

    // ---- Curvas

    partial void OnCurveFanChanged(Choice<string>? value) => LoadCurve();

    partial void OnCurveChanged(FanCurve? value) => CurveProblem = value?.Problem(CurveRole, Limit) ?? "";

    private void LoadCurve()
    {
        if (CurveFan is not { } fan || _status?.Fans.FirstOrDefault(f => f.Id == fan.Value) is not { } status) return;
        var own = Options.Of(fan.Value);
        CurveRole = FanNames.RoleOf(status.Name, own.Label);
        Curve = own.Curve ?? FanCurve.For(FanProfile.Custom, CurveRole, Limit);
        var source = own.Source ?? (CurveRole == FanRole.Processor ? FanSource.Processor : FanSource.Hottest);
        Source = Sources.First(s => s.Value == source);
    }

    private bool IsCurveSafe()
    {
        if (Curve is null || CurveFan is null) return false;
        CurveProblem = Curve.Problem(CurveRole, Limit) ?? "";
        return CurveProblem.Length == 0;
    }

    [RelayCommand]
    private async Task ApplyCurve()
    {
        if (!IsCurveSafe()) return;
        Fan.Save(f => f.With(f.Of(CurveFan!.Value) with { Curve = Curve, Source = Source?.Value }));
        await ApplyAsync(FanProfile.Custom);
    }

    [RelayCommand]
    private async Task ApplyCurveToAll()
    {
        if (!IsCurveSafe()) return;
        foreach (var fan in Options.Managed(_status?.Fans ?? []))
        {
            var role = FanNames.RoleOf(fan.Name, Options.Of(fan.Id).Label);
            if (Curve!.Problem(role, Limit) is { } problem)
            {
                Ui.Notify($"{Fan.NameOf(fan)}: {problem}", NoticeKind.Warning);
                return;
            }
        }

        Fan.Save(f => Options.Managed(_status?.Fans ?? []).Aggregate(f, (all, fan) => all.With(all.Of(fan.Id) with { Curve = Curve, Source = Source?.Value })));
        await ApplyAsync(FanProfile.Custom);
    }

    [RelayCommand]
    private void ResetCurve()
    {
        if (CurveFan is not { } fan) return;
        Fan.Save(f => f.With(f.Of(fan.Value) with { Curve = null, Source = null }));
        LoadCurve();
        Try(Fan.Refresh);
    }

    private bool CanSaveProfile() => ProfileName.Trim().Length > 0;

    private SavedFanProfile Snapshot(string name) => new(name, [.. Options.Managed(_status?.Fans ?? []).Select(f => Options.Of(f.Id)).Select(f => f with { Curve = f.Curve ?? FanCurve.For(FanProfile.Custom, FanNames.RoleOf(_status!.Fans.First(s => s.Id == f.Id).Name, f.Label), Limit) })], Options.Smart, Options.SlowDownSeconds);

    [RelayCommand(CanExecute = nameof(CanSaveProfile))]
    private void SaveProfile()
    {
        var profile = Snapshot(ProfileName.Trim());
        if (profile.Fans.Count == 0) return;
        Store(profile);
        ProfileName = "";
        Ui.Notify($"Perfil {profile.Name} salvo.", NoticeKind.Success);
    }

    private void Store(SavedFanProfile profile)
    {
        Fan.Save(f => f with { Saved = [.. f.Saved.Where(s => s.Name != profile.Name).TakeLast(19), profile] });
        LoadSaved();
        SavedProfile = Saved.FirstOrDefault(s => s.Label == profile.Name);
    }

    [RelayCommand]
    private async Task LoadProfile()
    {
        if (SavedProfile?.Value is not { } saved) return;
        // O arquivo guardado passa pela mesma conferência de um importado: a placa pode ter mudado.
        if (Check(FanProfileFile.Export(saved)) is not { } profile) return;
        Fan.Save(f => profile.Fans.Aggregate(f, (all, fan) => all.With(all.Of(fan.Id) with { Curve = fan.Curve, Source = fan.Source })) with { Smart = profile.Smart, SlowDownSeconds = profile.SlowDownSeconds });
        LoadCurve();
        await ApplyAsync(FanProfile.Custom);
    }

    [RelayCommand]
    private void DeleteProfile()
    {
        if (SavedProfile?.Value is not { } saved) return;
        Fan.Save(f => f with { Saved = [.. f.Saved.Where(s => s.Name != saved.Name)] });
        LoadSaved();
    }

    [RelayCommand]
    private async Task ExportProfile()
    {
        var profile = SavedProfile?.Value ?? Snapshot("Personalizado");
        if (profile.Fans.Count == 0 || Ui.PickSaveFile("Exportar perfil", $"Fan Boost - {string.Concat(profile.Name.Split(Path.GetInvalidFileNameChars()))}.json", "Perfil do Fan Boost (*.json)|*.json") is not { } file) return;
        await RunAsync("Exportando", async _ =>
        {
            await File.WriteAllTextAsync(file, FanProfileFile.Export(profile));
            Ui.Notify("Perfil exportado.", NoticeKind.Success);
        });
    }

    [RelayCommand]
    private async Task ImportProfile()
    {
        if (Ui.PickOpenFile("Importar perfil", "Perfil do Fan Boost (*.json)|*.json") is not { } file) return;
        string? text = null;
        if (!await RunAsync("Importando", async _ => text = new FileInfo(file).Length > FanProfileFile.MaximumLength ? "" : await File.ReadAllTextAsync(file)) || Check(text!) is not { } profile) return;
        Store(profile);
        Ui.Notify($"Perfil {profile.Name} importado. Use Carregar para aplicar.", NoticeKind.Success);
    }

    private SavedFanProfile? Check(string text)
    {
        try
        {
            return FanProfileFile.Import(text, (_status?.Fans ?? []).ToDictionary(f => f.Id, f => FanNames.RoleOf(f.Name, Options.Of(f.Id).Label)), Limit);
        }
        catch (InvalidDataException e)
        {
            Ui.Notify(e.Message, NoticeKind.Error);
            return null;
        }
    }

    private void LoadSaved()
    {
        Saved = [.. Options.Saved.Select(s => new Choice<SavedFanProfile>(s.Name, s))];
        SavedProfile = Saved.FirstOrDefault();
    }

    [RelayCommand] private void ToggleAdvanced() => IsAdvanced = !IsAdvanced;
    [RelayCommand] private void OpenFirmware() => Shell.OpenTool("ms-settings:recovery");

    // ---- Exibição

    private void OnChanged() => _dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
    {
        if (_visible && Services.Performance.Latest is { } latest) Show(latest);
    });

    private static string Rpm(double? value) => value is { } v ? $"{v.ToString("N0", Format.Culture)} RPM" : Missing;
    private static string TintOf(FindingKind kind) => kind switch { FindingKind.Good => "Good", FindingKind.Attention => "Warn", FindingKind.Hot => "Hot", FindingKind.Critical => "Bad", _ => "Muted" };

    internal void Show(PerformanceState state) => Show(state, Fan.Status);

    internal void Show(PerformanceState state, CoolingStatus? status)
    {
        _status = status;
        var s = state.Sample;
        Limit = s.CpuLimit?.Celsius;
        // O limite desenhado é o do processador: a marca só acompanha a temperatura que a curva usa.
        Reference = Source?.Value switch { FanSource.Graphics => s.GpuTemperature, FanSource.Board => s.BoardTemperature, FanSource.Hottest => s.GpuTemperature is { } gpu && s.CpuTemperature is { } cpu ? Math.Max(gpu, cpu) : s.CpuTemperature ?? s.GpuTemperature, _ => s.CpuTemperature };
        IsActive = status is not null;
        Temperature = s.CpuTemperature is { } t ? $"{t:0} °C" : Missing;
        TemperatureTint = s is { CpuTemperature: { } celsius, CpuLimit: { } known } ? TintOf(FanAdvisor.Classify(celsius, known.Celsius).Kind) : "Muted";
        TemperatureNote = state.Cpu.Maximum is { } max ? $"Máxima {max:0} °C  ·  uso {(s.CpuPercent is { } load ? Format.Percent(load) : "—")}{(s.CpuWatts is { } w ? $"  ·  {w:0} W" : "")}" : "Ative o controle para ler";
        var own = status?.Fans.FirstOrDefault(f => FanNames.RoleOf(f.Name) == FanRole.Processor);
        Cooler = Rpm(own?.Rpm ?? s.Fans.FirstOrDefault(f => f.IsProcessor)?.Rpm);
        CoolerNote = own?.Requested is { } requested ? $"Pedido {requested:0}%  ·  em vigor {(own.Percent is { } p ? $"{p:0}%" : "—")}" : own?.Percent is { } fixedPercent ? $"Controle da BIOS em {fixedPercent:0}%" : "Controle da BIOS";
        Detected = status is null ? s.Fans.Count > 0 ? $"{s.Fans.Count(f => f.Rpm > 0)} girando" : Missing : $"{status.Fans.Count(f => f.Rpm > 0)} girando";
        DetectedNote = status is null ? "Ative o controle para verificar os conectores" : $"{Options.Managed(status.Fans).Count} de {Format.Plural(status.Fans.Count, "conector controlável", "conectores controláveis")}";
        (State, StateTint, StateNote) = DescribeState(state, status);
        Message = status?.Stopped ?? (status is null && Fan.State == FanSessionState.Failed ? Fan.Error ?? "" : "");
        IsTurbo = status?.IsTurbo == true;
        TurboNote = status is { IsTurbo: true } turbo ? DescribeTurbo(turbo) : "Utilize a capacidade máxima de refrigeração disponível no seu computador.";
        var active = status?.Profile ?? FanProfile.Bios;
        if (Profiles.Count == 0 || Profiles.First(p => p.IsActive).Profile != active)
            Profiles = [.. new[] { FanProfile.Bios, FanProfile.Silent, FanProfile.Balanced, FanProfile.Performance, FanProfile.Gaming, FanProfile.Custom }.Select(p => new FanProfileRow(p, NameOf(p), Describe(p), p == active))];
        ShowFans(status);
        ReadOnlyFans = status is null ? [.. s.Fans.Select(f => new DialogLine(f.Name, Rpm(f.Rpm)))] : [];
        HasFans = Fans.Count + ReadOnlyFans.Count > 0;
        List<DialogLine> hardware =
        [
            new("Placa-mãe", _board.Length > 0 ? _board : Missing), new("BIOS", _bios ?? Missing), new("Controlador", status is { Chip.Length: > 0 } ? status.Chip : Missing), new("Temperatura da placa-mãe", s.BoardTemperature is { } b ? $"{b:0} °C" : Missing),
            new("Temperatura da placa de vídeo", s.GpuTemperature is { } g ? $"{g:0} °C" : Missing), new("Modo PWM ou tensão (DC)", "Definido na BIOS. O T9Boost não altera"),
        ];
        if (!Hardware.SequenceEqual(hardware)) Hardware = hardware;
        List<CoolingRow> found = [.. FanAdvisor.Evaluate(Fan.View() with { Status = status, Conflicts = _conflicts }).Select(f => new CoolingRow(f.Text, TintOf(f.Kind)))];
        if (!Findings.SequenceEqual(found)) Findings = found;
        Chart.Draw();
    }

    private (string, string, string) DescribeState(PerformanceState state, CoolingStatus? status)
    {
        if (status?.Fans.Any(f => f.State == FanState.Stopped) == true) return ("Ventoinha parada", "Bad", "Veja o diagnóstico abaixo");
        if (status?.IsOverwhelmed == true) return ("Insuficiente", "Bad", "Quente mesmo no máximo");
        if (state.Sample is not { CpuTemperature: { } celsius, CpuLimit: { } limit }) return (state.Sample.CpuTemperature is null ? "Sem leitura" : "Sem classificação", "Muted", state.Sample.CpuTemperature is null ? "" : "O limite deste modelo não é conhecido");
        var (kind, text) = FanAdvisor.Classify(celsius, limit.Celsius);
        return (text, TintOf(kind), status?.IsProtecting == true ? "Proteção ativa: ventoinhas em 100%" : $"Limite do processador: {limit.Celsius:0} °C");
    }

    private string DescribeTurbo(CoolingStatus status)
    {
        var left = status.TurboUntilUtc is { } until ? until - DateTime.UtcNow is var time && time > TimeSpan.Zero ? $"Faltam {time.ToString(time.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss", Format.Culture)}." : "Terminando." : "Ligado até você desligar.";
        var confirmed = status.Fans.Where(f => f is { State: FanState.Controlled, Requested: >= 99 }).ToList();
        return confirmed.Count == 0 ? "Aguardando a confirmação das ventoinhas." : $"{left} Em 100%: {string.Join(", ", confirmed.Select(Fan.NameOf))}.";
    }

    private void ShowFans(CoolingStatus? status)
    {
        var fans = status?.Fans ?? [];
        if (!Fans.Select(f => f.Id).SequenceEqual(fans.Select(f => f.Id))) Fans = [.. fans.Select(f => new FanRow(this, f.Id, f.Name))];
        foreach (var (row, fan) in Fans.Zip(fans))
        {
            var pump = FanNames.RoleOf(fan.Name, Options.Of(fan.Id).Label) == FanRole.Pump;
            var manage = fan.State != FanState.ReadOnly && !pump;
            row.Name = Fan.NameOf(fan);
            row.Rotation = Rpm(fan.Rpm);
            row.Control = fan.Requested is { } requested ? $"Pedido {requested:0}%  ·  em vigor {(fan.Percent is { } p ? $"{p:0}%" : "—")}" : fan.Percent is { } now ? $"Em vigor {now:0}%" : "";
            (row.State, row.Tint) = pump ? ("Bomba: somente monitoramento", "Muted") : Describe(fan);
            row.Response = fan.Response switch
            {
                FanResponse.Waiting => "Conferindo a resposta...", FanResponse.Rose => $"Respondeu: {Rpm(fan.RpmBefore)} → {Rpm(fan.Rpm)}", FanResponse.AlreadyFast => "Já estava perto do máximo", FanResponse.Flat => "Sem aumento de rotação após o comando", _ => "",
            };
            if (row.CanManage == manage) continue;
            row.CanManage = manage;
            row.Refresh();
        }

        var choices = Options.Managed(fans).Select(f => new Choice<string>(Fan.NameOf(f), f.Id)).ToList();
        if (_loading || CurveFans.SequenceEqual(choices)) return;
        _loading = true;
        var selected = CurveFan?.Value;
        CurveFans = choices;
        CurveFan = choices.FirstOrDefault(c => c.Value == selected) ?? choices.FirstOrDefault();
        _loading = false;
    }

    private static (string, string) Describe(FanStatus fan) => fan.State switch
    {
        FanState.Applying => ("Aplicando...", "Accent"), FanState.Controlled => ("Controlada pelo T9Boost", "Good"), FanState.ReadOnly => ("Detectada, somente monitoramento", "Muted"),
        FanState.NoRotation => ("0 RPM: conector vazio, ventoinha parada ou sem sinal", "Muted"), FanState.Stopped => ("Possivelmente parada", "Bad"), FanState.Refused => ("Não aceitou o controle: voltou para a BIOS", "Warn"),
        FanState.Unrestored => ("Em 100% até reiniciar o PC", "Warn"), _ => (fan.Rpm is null ? "Canal sem leitura de rotação" : "Controle da BIOS", "Muted"),
    };
}
