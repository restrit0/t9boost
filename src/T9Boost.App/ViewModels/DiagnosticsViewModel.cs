using System.IO;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using T9Boost.App.Services;
using T9Boost.Core.Common;
using T9Boost.Core.Diagnostics;
using T9Boost.Windows;

namespace T9Boost.App.ViewModels;

public sealed record FindingRow(Finding Finding)
{
    public string Status => Finding.Severity switch { Severity.Critical => "Bad", Severity.Attention => "Warn", _ => "Accent" };
    public string SeverityLabel => Finding.Severity switch { Severity.Critical => "Crítico", Severity.Attention => "Atenção", _ => "Informação" };
    public string Glyph => Finding.Severity switch { Severity.Critical => "\uEA39", Severity.Attention => "\uE7BA", _ => "\uE946" };
    public string CertaintyLabel => Finding.Certainty == Certainty.Confirmed ? "Confirmado" : "Possível causa";
    public string PenaltyLabel => Finding.Penalty > 0 ? $"−{Finding.Penalty} pontos" : "Não reduz a nota";
}

public sealed partial class DiagnosticsViewModel(AppServices services, IUserInterface ui) : PageViewModel(services, ui)
{
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasReport)), NotifyPropertyChangedFor(nameof(NoFindings)), NotifyCanExecuteChangedFor(nameof(ExportCommand))]
    private DiagnosticReport? _report;

    [ObservableProperty] private double _score;
    [ObservableProperty] private string _scoreText = "—";
    [ObservableProperty] private string _scoreLabel = "Calculando";
    [ObservableProperty] private string _scoreStatus = "Accent";
    [ObservableProperty] private string _summary = "O primeiro diagnóstico está sendo feito.";
    [ObservableProperty] private IReadOnlyList<FindingRow> _findings = [];
    [ObservableProperty] private IReadOnlyList<FindingRow> _priorities = [];

    public HardwareInventory? Hardware { get; private set; }
    public bool HasReport => Report is not null;
    public bool NoFindings => Report is { Findings.Count: 0 };

    public Task RunQuickAsync() => RunCoreAsync(TimeSpan.FromSeconds(3));

    [RelayCommand] private Task Run() => RunCoreAsync(TimeSpan.FromSeconds(12));

    [RelayCommand]
    private void Act(Finding finding)
    {
        if (finding.Action is null) return;
        if (finding.Action.StartsWith("ms-", StringComparison.Ordinal) || finding.Action.EndsWith(".msc", StringComparison.Ordinal)) Shell.OpenTool(finding.Action);
        else Ui.Navigate(finding.Action);
    }

    [RelayCommand(CanExecute = nameof(HasReport))]
    private void Export()
    {
        if (Ui.PickSaveFile("Exportar diagnóstico", $"T9Boost-diagnostico-{DateTime.Now:yyyy-MM-dd-HHmm}.md", "Markdown (*.md)|*.md") is not { } file) return;
        File.WriteAllText(file, ToMarkdown(Report!));
        Ui.Notify("Relatório exportado.", NoticeKind.Success);
    }

    private async Task RunCoreAsync(TimeSpan window)
    {
        await RunAsync("Preparando", async cancellation =>
        {
            using var progress = new UiProgress<(double Fraction, string Step)>(p => (IsIndeterminate, Progress, ProgressText) = (false, p.Fraction * 100, p.Step));
            var snapshot = await new DiagnosticCollector(Services.Hardware, Services.Monitor).CollectAsync(window, progress, cancellation);
            Use(snapshot);
        });
        if (Report is null) (ScoreLabel, Summary) = ("Indisponível", "O diagnóstico não foi concluído. Tente novamente.");
    }

    /// <summary>Aproveita uma coleta já feita, em vez de medir tudo outra vez.</summary>
    public void Use(SystemSnapshot snapshot)
    {
        Hardware = snapshot.Hardware;
        Show(DiagnosticEngine.Evaluate(snapshot, DateTime.UtcNow));
    }

    private void Show(DiagnosticReport report)
    {
        Report = report;
        Findings = [.. report.Findings.Select(f => new FindingRow(f))];
        Priorities = [.. Findings.Where(f => f.Finding.Severity != Severity.Information).Take(3)];
        Score = report.Score;
        ScoreText = report.Score.ToString(Format.Culture);
        ScoreLabel = report.ScoreLabel;
        ScoreStatus = report.Score >= 75 ? "Good" : report.Score >= 50 ? "Warn" : "Bad";
        var confirmed = report.Findings.Count(f => f is { Certainty: Certainty.Confirmed, Severity: not Severity.Information });
        var possible = report.Findings.Count(f => f is { Certainty: Certainty.Possible, Severity: not Severity.Information });
        Summary = confirmed + possible == 0 ? "Nenhum problema encontrado."
            : string.Join(" e ", new[] { confirmed > 0 ? Format.Plural(confirmed, "problema confirmado", "problemas confirmados") : null, possible > 0 ? Format.Plural(possible, "possível causa a verificar", "possíveis causas a verificar") : null }.OfType<string>()) + ".";
        Services.History.RecordHealth(report.Score, confirmed);
    }

    private string ToMarkdown(DiagnosticReport report)
    {
        var text = new StringBuilder().AppendLine("# Diagnóstico do T9Boost").AppendLine()
            .AppendLine($"- Data: {Format.DateTime(report.TakenUtc)}").AppendLine($"- Versão do T9Boost: {AppServices.Version}").AppendLine($"- Saúde: {report.Score}/100 ({report.ScoreLabel})").AppendLine();
        foreach (var row in Findings)
            text.AppendLine($"## {row.Finding.Title}").AppendLine().AppendLine($"- Gravidade: {row.SeverityLabel}").AppendLine($"- Confiança: {row.CertaintyLabel}").AppendLine($"- Efeito na nota: {row.PenaltyLabel}")
                .AppendLine($"- Evidência: {row.Finding.Evidence}").AppendLine($"- Impacto: {row.Finding.Impact}").AppendLine($"- Recomendação: {row.Finding.Recommendation}").AppendLine();
        text.AppendLine("## Verificado sem problemas").AppendLine();
        foreach (var item in report.Verified) text.AppendLine($"- {item}");
        text.AppendLine().AppendLine("## Não foi possível verificar").AppendLine();
        foreach (var item in report.Unavailable) text.AppendLine($"- {item}");
        return text.ToString();
    }
}
