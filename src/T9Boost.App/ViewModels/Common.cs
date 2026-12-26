using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using T9Boost.App.Services;
using T9Boost.Core.Common;
using T9Boost.Core.Files;
using T9Boost.Core.Recovery;

namespace T9Boost.App.ViewModels;

public enum NoticeKind
{
    Information,
    Success,
    Warning,
    Error,
}

public sealed record DialogLine(string Label, string Value);

/// <summary>Conteúdo de uma confirmação. Toda operação que altera arquivos passa por uma tela destas.</summary>
public sealed record DialogRequest(string Title, string Message, IReadOnlyList<DialogLine> Lines, string Confirm, bool Danger = false, string? Footnote = null, string? Cancel = "Cancelar", DialogOption? Option = null);

/// <summary>Uma escolha dentro da confirmação, com a consequência de cada lado sempre à vista.</summary>
public sealed partial class DialogOption(string label, bool isOn, string onNote, string offNote, bool offIsDanger = true) : ObservableObject
{
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Note)), NotifyPropertyChangedFor(nameof(IsDanger))] private bool _isOn = isOn;
    public string Label { get; } = label;
    public bool IsDanger => offIsDanger && !IsOn;
    public string Note => IsOn ? onNote : offNote;
}

public interface IUserInterface
{
    Task<bool> ConfirmAsync(DialogRequest request);
    void Notify(string message, NoticeKind kind = NoticeKind.Information);
    void Navigate(string page);
    string? PickFolder(string title, string? initial = null);
    string? PickExecutable(string title);
    string? PickSaveFile(string title, string fileName, string filter);
    string? PickOpenFile(string title, string filter);
    IReadOnlyList<string> PickOpenFiles(string title, string filter);
}

/// <summary>Base das páginas: carregamento sob demanda e operações longas com progresso e cancelamento.</summary>
public abstract partial class PageViewModel(AppServices services, IUserInterface ui) : ObservableObject
{
    private CancellationTokenSource? _cancellation;

    protected AppServices Services { get; } = services;
    protected IUserInterface Ui { get; } = ui;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsIdle)), NotifyCanExecuteChangedFor(nameof(CancelCommand))]
    private bool _isBusy;

    [ObservableProperty] private double _progress;
    [ObservableProperty] private bool _isIndeterminate = true;
    [ObservableProperty] private string _progressText = "";

    public bool IsIdle => !IsBusy;

    /// <summary>Chamado sempre que a página fica visível.</summary>
    public virtual void OnShown()
    {
    }

    /// <summary>Chamado ao sair da página, para interromper monitoramentos.</summary>
    public virtual void OnHidden()
    {
    }

    [RelayCommand(CanExecute = nameof(IsBusy))]
    private void Cancel()
    {
        ProgressText = "Cancelando...";
        _cancellation?.Cancel();
    }

    /// <summary>Executa uma operação por vez. Cancelamento não é erro; qualquer outra falha é registrada e mostrada.</summary>
    protected async Task<bool> RunAsync(string text, Func<CancellationToken, Task> work)
    {
        if (IsBusy) return false;
        using var cancellation = _cancellation = new CancellationTokenSource();
        (IsBusy, IsIndeterminate, Progress, ProgressText) = (true, true, 0, text);
        try
        {
            await work(cancellation.Token);
            return true;
        }
        catch (OperationCanceledException)
        {
            Ui.Notify("Operação cancelada.");
            return false;
        }
        catch (Exception e)
        {
            LocalLog.Error($"{GetType().Name}: {text}", e);
            Ui.Notify(e is Core.Updates.UpdateException or ArgumentException or Windows.ElevationDeclinedException or Windows.Glass.GlassException ? e.Message : $"Não foi possível concluir: {e.Message}", NoticeKind.Error);
            return false;
        }
        finally
        {
            _cancellation = null;
            IsBusy = false;
        }
    }

    protected void ShowOperation(OperationProgress p)
    {
        IsIndeterminate = false;
        Progress = p.TotalBytes > 0 ? 100.0 * p.Bytes / p.TotalBytes : p.Total == 0 ? 100 : 100.0 * p.Done / p.Total;
        ProgressText = $"{Format.Count(p.Done)} de {Format.Count(p.Total)} — {Format.Bytes(p.Bytes)} de {Format.Bytes(p.TotalBytes)}";
    }

    protected void ShowScan(ScanProgress p) =>
        ProgressText = Services.Guard.RunningGame is { } game ? $"Análise pausada: {game} em execução" : $"{Format.Count(p.Files)} arquivos analisados  ·  {p.CurrentDirectory}";

    /// <summary>Resume o resultado sem esconder falhas.</summary>
    protected async Task ReportAsync(OperationReport report, string success)
    {
        var kind = report.Status switch { SessionStatus.Completed => NoticeKind.Success, SessionStatus.Failed => NoticeKind.Error, _ => NoticeKind.Warning };
        var summary = report.Completed == 0 ? "Nenhum arquivo foi alterado." : $"{(report.Simulated ? "Simulação: " : "")}{success} {Format.Plural(report.Completed, "item", "itens")}, {Format.Bytes(report.Bytes)}.";
        if (!report.HasFailures)
        {
            Ui.Notify(summary, kind);
            return;
        }

        var groups = report.Failures.GroupBy(f => f.Message).OrderByDescending(g => g.Count()).Take(8).Select(g => new DialogLine(g.Key, Format.Count(g.Count()))).ToList();
        await Ui.ConfirmAsync(new(report.Completed == 0 ? "Nada foi alterado" : "Concluído com ressalvas",
            summary + $" {Format.Plural(report.Failures.Count, "item permaneceu", "itens permaneceram")} no lugar original.", groups, "Entendi", Footnote: "A lista completa está em Histórico.", Cancel: null));
    }
}

/// <summary>Escolha com rótulo para listas suspensas.</summary>
public sealed record Choice<T>(string Label, T Value)
{
    public override string ToString() => Label;
}
