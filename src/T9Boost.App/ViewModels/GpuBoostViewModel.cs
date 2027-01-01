using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using T9Boost.App.Services;
using T9Boost.Core.Common;
using T9Boost.Core.CpuBoost;
using T9Boost.Core.GpuBoost;
using T9Boost.Windows;

namespace T9Boost.App.ViewModels;

public sealed record GpuMetricRow(string Name, string BeforeText, string AfterText, string ChangeText, bool? IsBetter);

public sealed partial class GpuBoostViewModel(AppServices services, IUserInterface ui) : PageViewModel(services, ui)
{
    private const string Missing = "—";
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private bool _visible, _loading;
    private int _shownTarget;

    private GpuBoostService Boost => Services.GpuBoost;

    [ObservableProperty] private string _card = "Procurando a placa de vídeo...";

    /// <summary>Por que não dá para usar aqui; nulo quando dá.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanUse))] private string? _problem;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanUse))] private bool _isChecked;
    [ObservableProperty] private string? _framesNotice;
    [ObservableProperty] private bool _isEnabled;
    [ObservableProperty] private double _target = ControlOptions.DefaultTarget;
    [ObservableProperty] private string _gpu = Missing;
    [ObservableProperty] private string _fps = Missing;
    [ObservableProperty] private string _limit = "Nenhum";
    [ObservableProperty] private string _limitNote = "";
    [ObservableProperty] private string _status = "Desligado";
    [ObservableProperty] private string _statusTint = "Muted";
    [ObservableProperty] private string _detail = "";
    [ObservableProperty] private string _result = "";

    /// <summary>O comando do próprio jogo que faz o limite valer agora; vazio quando não há o que fazer.</summary>
    [ObservableProperty] private string _command = "";
    [ObservableProperty] private string _adviceText = "";
    [ObservableProperty] private string _adviceNote = "";
    [ObservableProperty] private IReadOnlyList<GpuMetricRow> _comparison = [];
    [ObservableProperty] private string _comparisonNote = "";
    [ObservableProperty] private string _stability = "";
    [ObservableProperty] private IReadOnlyList<DialogLine> _network = [];
    [ObservableProperty] private IReadOnlyList<DialogLine> _checks = [];

    public static double LowestTarget => ControlOptions.LowestTarget;
    public static double HighestTarget => ControlOptions.HighestTarget;
    public bool CanUse => IsChecked && Problem is null;

    public override void OnShown()
    {
        _visible = true;
        Services.Performance.Updated += OnUpdated;
        Services.FrameSession.Changed += OnChanged;
        Boost.Changed += OnChanged;
        Services.Performance.AddViewer();
        if (Services.Performance.Latest is { } latest) Show(latest);
        Show();
        _ = IdentifyAsync();
    }

    public override void OnHidden()
    {
        _visible = false;
        Services.Performance.Updated -= OnUpdated;
        Services.FrameSession.Changed -= OnChanged;
        Boost.Changed -= OnChanged;
        Services.Performance.RemoveViewer();
    }

    private void OnUpdated(PerformanceState state) => _dispatcher.BeginInvoke(() => Show(state));
    private void OnChanged() => _dispatcher.BeginInvoke(Show);

    /// <summary>O driver e o jogo só são procurados quando a página abre, ou com o módulo ligado.</summary>
    internal async Task IdentifyAsync()
    {
        try
        {
            Problem = await Task.Run(() => Boost.Problem);
            var gpus = (await Services.Cs2Boost.HardwareAsync()).Gpus;
            var gpu = gpus.FirstOrDefault(Core.Cs2.Cs2Advisor.IsNvidia) ?? gpus.FirstOrDefault();
            Card = gpu is null ? "Placa de vídeo não identificada" : $"{gpu.Name}{(gpu.DriverVersion is { } driver ? $"  ·  driver {driver}" : "")}";
        }
        catch (Exception e)
        {
            LocalLog.Error("GPU Boost: página.", e);
            Problem = "Não foi possível conferir a placa de vídeo. Os detalhes estão no registro local.";
        }

        IsChecked = true;
    }

    internal void Show(PerformanceState state)
    {
        if (!_visible) return;
        // Em segundo plano o CS2 reduz o próprio ritmo: o que interessa é o que ele fazia à frente.
        var away = Boost.State.Away;
        Gpu = (away?.Gpu ?? Boost.Usage(state)) is { } gpu ? $"{gpu:0}%" : Missing;
        Fps = (away?.Fps ?? (state.Activity is null ? null : state.Frames.Current)) is { } fps ? $"{fps:0}" : Missing;
        FramesNotice = state.Access switch { FpsAccess.Ready => null, FpsAccess.Missing => "O medidor de quadros não está nesta instalação. Reinstale o T9Boost.", FpsAccess.Starting => "Responda ao aviso do Windows para medir o FPS.", _ => "O controle precisa medir o FPS do jogo. Permita uma vez." };
    }

    internal void Show()
    {
        if (!_visible) return;
        var (state, settings) = (Boost.State, Boost.Settings);
        _loading = true;
        IsEnabled = settings.Enabled;
        // A partida atualiza a página o tempo todo: o seletor não pode saltar da mão de quem o arrasta.
        if (_shownTarget != settings.Target) Target = _shownTarget = settings.Target;
        _loading = false;
        (Status, StatusTint, Detail) = (state.Status, state.Tint, state.Detail);
        Limit = state.Limit > 0 ? $"{state.Limit} FPS" : "Nenhum";
        LimitNote = state.Prepared > 0 ? $"{state.Prepared} FPS na próxima abertura" : "";
        ShowAdvice(state);
        var s = state.Stability;
        Stability = s?.Summary ?? "Com o GPU Boost ligado e o CS2 aberto, aparece aqui se uma travada vem da rede ou da imagem.";
        Network = s is null ? [] :
        [
            new("Resposta do roteador", s.RouterMs is { } ms ? $"{ms:0.0} ms" : "Não responde"), new("Variação", s.RouterJitter is { } jitter ? $"{jitter:0.0} ms" : Missing),
            new("Perda de pacotes até o roteador", s.RouterLoss is { } loss ? $"{loss:0.#}%" : Missing), new("Resposta do provedor", s.ProviderMs is { } far ? $"{far:0.0} ms, variação de {s.ProviderJitter ?? 0:0.0} ms" : "Não responde"),
            new("Drivers do Windows (DPC e interrupções)", s.DriverPercent is { } drivers ? $"{drivers:0.0}% do núcleo mais ocupado" : "Indisponível"),
        ];
        ShowComparison(settings.Comparison);
    }

    private void ShowAdvice(GpuBoostState state)
    {
        if (state.Advice == 0)
        {
            Command = "";
            return;
        }

        if (Command.Length == 0)
        {
            var original = double.TryParse(Services.Cs2Boost.FpsLimit(), System.Globalization.CultureInfo.InvariantCulture, out var fps) && (int)fps != state.Advice ? (int)fps : 0;
            AdviceNote = $"Se o console não abrir, ative-o nas configurações do CS2. Para desfazer, digite fps_max {original}{(original == 0 ? ", que deixa sem limite" : "")}.";
        }

        AdviceText = state.ReopeningHelps
            ? $"O CS2 já estava aberto quando o limite foi calculado, e o seu driver não o muda no jogo aberto. Ao terminar a partida, feche e abra o CS2: ele volta com o limite. Para valer agora, digite este comando no console do jogo."
            : "O driver da NVIDIA aceitou o limite, mas o CS2 não obedeceu nem ao abrir com ele. Use o limite do próprio jogo: digite este comando no console dele.";
        Command = $"fps_max {state.Advice}";
    }

    private void ShowComparison(GpuComparison? c)
    {
        if (c is null)
        {
            (Comparison, ComparisonNote) = ([], "");
            return;
        }

        var (a, b) = (c.Before, c.After);
        Comparison =
        [
            Row("FPS médio", a.Fps, b.Fps, "0", null), Row("1% low", a.Low1, b.Low1, "0", true), Row("Tempo dos quadros mais lentos (P99)", a.P99Ms, b.P99Ms, "0.0 ms", false), Row("Variação entre quadros", a.StepMs, b.StepMs, "0.00 ms", false),
            Row("Uso da placa", a.Gpu, b.Gpu, "0'%'", null), Row("Resposta do roteador", a.RouterMs, b.RouterMs, "0.0 ms", null), Row("Perda até o roteador", a.RouterLoss, b.RouterLoss, "0.#'%'", null),
        ];
        ComparisonNote = $"{c.Summary} Medido em {Format.DateTime(c.MeasuredUtc)}, uma vez de cada lado.";
    }

    /// <param name="higherIsBetter">Nulo quando a diferença, sozinha, não é boa nem ruim.</param>
    private static GpuMetricRow Row(string name, double? before, double? after, string format, bool? higherIsBetter)
    {
        var change = before is > 0 && after is not null ? (after - before) / before * 100 : null;
        // Uma diferença pequena se confunde com a variação normal entre duas medidas.
        bool? better = higherIsBetter is { } higher && change is { } c && Math.Abs(c) >= 5 ? c > 0 == higher : null;
        return new(name, before?.ToString(format, Format.Culture) ?? Missing, after?.ToString(format, Format.Culture) ?? Missing, change is { } shown ? $"{shown:+0.0;-0.0;0}%" : Missing, better);
    }

    partial void OnIsEnabledChanged(bool value)
    {
        if (!_loading) _ = Boost.SetEnabledAsync(value);
    }

    partial void OnTargetChanged(double value)
    {
        if (!_loading) _ = Boost.SetTargetAsync((int)Math.Round(value));
    }

    [RelayCommand]
    private Task Permit() => OverlaySettingsViewModel.RequestFramesAsync(Services, Ui);

    [RelayCommand]
    private void OpenGame()
    {
        if (!Shell.OpenTool("steam://rungameid/730")) Ui.Notify("A Steam não respondeu. Abra o jogo por ela.", NoticeKind.Warning);
    }

    [RelayCommand]
    private Task Calibrate() => RunAsync("Preparando", async cancellation =>
    {
        var progress = new Progress<TestProgress>(p => (IsIndeterminate, Progress, ProgressText) = (p.Percent <= 0, p.Percent, p.Phase));
        Result = await Boost.CalibrateAsync(progress, cancellation);
        Ui.Notify("Calibração concluída.", NoticeKind.Success);
    });

    [RelayCommand]
    private Task Restore() => RunAsync("Devolvendo o limite de FPS original...", async _ =>
    {
        Report(await Boost.RestoreAsync(), Ui);
        Result = "";
    });

    internal static void Report(LimitOutcome outcome, IUserInterface ui) =>
        ui.Notify(outcome == LimitOutcome.Done ? "Limite de FPS original restaurado." : "O limite havia sido mudado fora do T9Boost, e a sua escolha ficou.", outcome == LimitOutcome.Done ? NoticeKind.Success : NoticeKind.Warning);

    [RelayCommand]
    private Task Validate() => RunAsync("Conferindo a placa, o driver e a rede", async cancellation =>
        Checks = [.. (await Boost.ValidateAsync(cancellation)).Select(c => new DialogLine($"{(c.Passed switch { true => "OK", false => "Falhou", _ => "Pendente" })}  ·  {c.Name}", c.Detail))]);

    [RelayCommand]
    private void CopyChecks() => Copy(string.Join("\r\n", Checks.Select(c => $"{c.Label}: {c.Value}").Prepend($"T9Boost {AppServices.Version}, GPU Boost")), "Resultado copiado.");

    [RelayCommand]
    private void CopyLimit() => Copy(Command, "Comando copiado. Cole no console do CS2 e aperte Enter.");

    private void Copy(string text, string done)
    {
        try
        {
            System.Windows.Clipboard.SetText(text);
            Ui.Notify(done, NoticeKind.Success);
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            Ui.Notify("A área de transferência está em uso por outro programa. Tente de novo.", NoticeKind.Warning);
        }
    }
}
