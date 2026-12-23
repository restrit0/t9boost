using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using T9Boost.App.Services;
using T9Boost.Core.Cleaning;
using T9Boost.Core.Common;
using T9Boost.Windows;

namespace T9Boost.App.ViewModels;

public sealed partial class RuleRow(CleaningRule rule, bool selected, Action changed) : ObservableObject
{
    [ObservableProperty] private bool _isSelected = selected;
    [ObservableProperty] private string _size = "";
    [ObservableProperty] private string? _note;
    [ObservableProperty] private bool _isBlocked;
    [ObservableProperty] private bool _isEmpty;
    [ObservableProperty] private RuleAnalysis? _analysis;

    public CleaningRule Rule { get; } = rule;
    public bool IsOptional => Rule.Risk == CleaningRisk.Optional;

    partial void OnIsSelectedChanged(bool value) => changed();

    partial void OnAnalysisChanged(RuleAnalysis? value)
    {
        if (value is null) return;
        IsBlocked = value.Blocked is not null;
        IsEmpty = value is { SizeUnknown: false, Files: 0 };
        Size = value.SizeUnknown ? "A verificar" : value.Files == 0 ? "Nada a limpar" : Format.Bytes(value.Bytes);
        Note = value.Blocked ?? (value.SizeUnknown ? "O tamanho só é conhecido após a autorização de administrador" : value.Files > 0 ? Format.Plural(value.Files, "arquivo", "arquivos") : null);
    }
}

public sealed record RuleGroup(string Title, string Glyph, IReadOnlyList<RuleRow> Rules);

public sealed partial class CleaningViewModel : PageViewModel
{
    private readonly List<RuleRow> _rows;

    public CleaningViewModel(AppServices services, IUserInterface ui) : base(services, ui)
    {
        var selection = CleaningCatalog.InitialSelection(services.Settings.Current.CleaningRules, services.Settings.Current.CleaningRulesRevision);
        _rows = [.. CleaningCatalog.All.Select(r => new RuleRow(r, selection.Contains(r.Id), OnSelectionChanged))];
        Groups =
        [
            Group("Windows", "\uE770", CleaningGroup.Windows),
            Group("Aplicativos", "\uE71D", CleaningGroup.Applications),
            Group("Desenvolvimento", "\uE943", CleaningGroup.Development),
            Group("Lixeira", "\uE74D", CleaningGroup.RecycleBin),
        ];
        RuleGroup Group(string title, string glyph, CleaningGroup group) => new(title, glyph, [.. _rows.Where(r => r.Rule.Group == group)]);
    }

    public IReadOnlyList<RuleGroup> Groups { get; }
    public ObservableCollection<DialogLine> Results { get; } = [];

    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(ExecuteCommand)), NotifyCanExecuteChangedFor(nameof(SimulateCommand))]
    private bool _isAnalyzed;

    [ObservableProperty] private string _total = "—";
    [ObservableProperty] private string _totalDetail = "Analise para ver o que pode ser limpo.";
    [ObservableProperty] private string? _resultTitle;

    /// <summary>Regras com algo a limpar neste computador, das maiores para as menores.</summary>
    [ObservableProperty] private IReadOnlyList<RuleRow> _available = [];

    public override void OnShown()
    {
        if (!IsAnalyzed && !IsBusy) _ = Analyze();
    }

    [RelayCommand]
    private Task Analyze() => RunAsync("Analisando arquivos descartáveis", async cancellation =>
    {
        ResultTitle = null;
        using var progress = new UiProgress<RuleAnalysis>(a => ProgressText = $"Analisando: {a.Rule.Name}");
        foreach (var analysis in await Services.Cleaning.AnalyzeAsync(Services.Guard.Gate, progress, cancellation))
            _rows.First(r => r.Rule.Id == analysis.Rule.Id).Analysis = analysis;
        IsAnalyzed = true;
        Available = [.. _rows.Where(r => r.Analysis is { } a && (a.Files > 0 || a.SizeUnknown)).OrderByDescending(r => r.Analysis!.Bytes)];
        UpdateTotal();
    });

    private bool CanExecute => IsAnalyzed;

    [RelayCommand(CanExecute = nameof(CanExecute))] private Task Execute() => ExecuteAsync(Services.Settings.Current.SimulationMode);
    [RelayCommand(CanExecute = nameof(CanExecute))] private Task Simulate() => ExecuteAsync(true);

    private async Task ExecuteAsync(bool simulate)
    {
        var selected = _rows.Where(r => r.IsSelected && r.Analysis?.CanRun == true).ToList();
        if (selected.Count == 0)
        {
            Ui.Notify("Nenhum item selecionado tem algo a limpar.");
            return;
        }

        if (!simulate)
        {
            var blocked = _rows.Count(r => r is { IsSelected: true, IsBlocked: true });
            var elevated = selected.Any(r => r.Rule.RequiresElevation);
            var notes = new[]
            {
                "Estes arquivos são descartáveis e serão excluídos sem passar pela quarentena.",
                blocked > 0 ? $"{Format.Plural(blocked, "item será ignorado porque o aplicativo está aberto", "itens serão ignorados porque os aplicativos estão abertos")}." : null,
                elevated ? "O Windows pedirá autorização de administrador para os itens do sistema." : null,
            };
            var confirmed = await Ui.ConfirmAsync(new("Confirmar limpeza", $"{Total} em {Format.Plural(selected.Sum(r => r.Analysis!.Files), "arquivo", "arquivos")}.",
                [.. selected.Select(r => new DialogLine(r.Rule.Name, r.Size))], "Limpar agora", Danger: selected.Any(r => r.Rule.Id == "bin.empty"), Footnote: string.Join(" ", notes.OfType<string>())));
            if (!confirmed) return;
        }

        CleaningReport? report = null;
        await RunAsync(simulate ? "Simulando" : "Limpando", async cancellation =>
        {
            using var progress = new UiProgress<string>(p => ProgressText = p);
            report = await Services.Cleaning.ExecuteAsync([.. selected.Select(r => r.Rule)], simulate, Services.Guard.Gate, progress, cancellation);
        });
        if (report is null) return;
        Results.Clear();
        foreach (var r in report.Results)
            Results.Add(new(CleaningCatalog.Find(r.RuleId)!.Name, r.Message ?? $"{Format.Bytes(r.Bytes)} em {Format.Plural(r.Removed, "arquivo", "arquivos")}{(r.Skipped > 0 ? $"; {Format.Plural(r.Skipped, "ignorado por estar em uso", "ignorados por estarem em uso")}" : "")}"));
        ResultTitle = simulate
            ? $"Simulação: {Format.Bytes(report.Bytes)} em {Format.Plural(report.Files, "arquivo", "arquivos")} seriam removidos. Nada foi alterado."
            : $"{Format.Bytes(report.Bytes)} removidos em {Format.Duration(report.Duration)}. O espaço livre mudou em {(report.MeasuredFreeSpaceGain >= 0 ? "+" : "")}{Format.Bytes(report.MeasuredFreeSpaceGain)}."
                + (report.Skipped > 0 ? $" {Format.Plural(report.Skipped, "arquivo está em uso e ficou", "arquivos estão em uso e ficaram")}: feche os programas ou reinicie o computador e limpe de novo." : "");
        if (!simulate)
        {
            var keep = ResultTitle;
            await Analyze();
            ResultTitle = keep;
        }
    }

    private void OnSelectionChanged()
    {
        Services.Settings.Update(s => s with
        {
            CleaningRules = [.. _rows.Where(r => r.IsSelected).Select(r => r.Rule.Id)], CleaningRulesRevision = CleaningCatalog.SelectionRevision,
        });
        UpdateTotal();
    }

    private void UpdateTotal()
    {
        if (!IsAnalyzed) return;
        var runnable = _rows.Where(r => r.IsSelected && r.Analysis?.CanRun == true).ToList();
        Total = Format.Bytes(runnable.Sum(r => r.Analysis!.Bytes));
        var unknown = runnable.Count(r => r.Analysis!.SizeUnknown);
        TotalDetail = $"{Format.Plural(runnable.Sum(r => r.Analysis!.Files), "arquivo selecionado", "arquivos selecionados")}{(unknown > 0 ? $", mais {Format.Plural(unknown, "item do sistema a verificar", "itens do sistema a verificar")}" : "")}.";
    }
}
