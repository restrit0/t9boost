using System.IO;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using T9Boost.App.Services;
using T9Boost.Core.Common;
using T9Boost.Core.Files;
using T9Boost.Core.Recovery;
using T9Boost.Windows;

namespace T9Boost.App.ViewModels;

public sealed record HistoryRow(Session Session)
{
    public string Kind => Session.Kind switch
    {
        OperationKind.Quarantine => "Quarentena", OperationKind.Transfer => "Transferência", OperationKind.Clean => "Limpeza", OperationKind.Restore => "Restauração", OperationKind.Uninstall => "Desinstalação", OperationKind.Adjust => "Ajuste", _ => "Exclusão definitiva",
    };

    public string Glyph => Session.Kind switch { OperationKind.Quarantine => "\uE7B8", OperationKind.Transfer => "\uE8AB", OperationKind.Clean => "\uEA99", OperationKind.Restore => "\uE7A7", OperationKind.Uninstall => "\uE71D", OperationKind.Adjust => "\uE713", _ => "\uE74D" };
    public string Title => (Session.Simulated ? "Simulação: " : "") + Session.Title;
    public string When => Format.DateTime(Session.StartedUtc);
    public string Summary => $"{Format.Plural(Session.Completed, "item", "itens")}  ·  {Format.Bytes(Session.Bytes)}{(Session.Failed > 0 ? $"  ·  {Format.Plural(Session.Failed, "falha", "falhas")}" : "")}";
    public string Status => Session.Status switch
    {
        SessionStatus.Completed => "Concluída", SessionStatus.CompletedWithFailures => "Concluída com ressalvas", SessionStatus.Failed => "Falhou", SessionStatus.Cancelled => "Cancelada",
        SessionStatus.Interrupted => "Interrompida", _ => "Em andamento",
    };

    public string StatusColor => Session.Status switch { SessionStatus.Completed => "Good", SessionStatus.Failed => "Bad", SessionStatus.Running => "Accent", _ => "Warn" };
    public bool IsReversibleKind => Session is { Simulated: false, Kind: OperationKind.Quarantine or OperationKind.Transfer };
}

public sealed partial class ItemRow(JournalItem item, Action changed) : ObservableObject
{
    [ObservableProperty] private bool _isSelected;
    public JournalItem Item { get; } = item;
    public string Name => Path.GetFileName(Item.Source);
    public string Size => Item.IsEmptyFolder ? "—" : Format.Bytes(Item.Size);
    public string Moved => Format.Date(Item.CreatedUtc);
    public string Expires => Item.ExpiresUtc is { } e ? e <= DateTime.UtcNow ? "Prazo encerrado" : $"{Format.Date(e)}" : "—";
    public bool CanRestore => Item.State == ItemState.Completed && Item.Kind is OperationKind.Quarantine or OperationKind.Transfer;
    public string State => Item.State switch
    {
        ItemState.Completed => Item.Kind switch { OperationKind.Quarantine => "Em quarentena", OperationKind.Transfer => "Transferido", _ => "Concluído" },
        ItemState.Reverted => "Restaurado", ItemState.Failed => Item.Error ?? "Falhou", ItemState.Pending => "Pendente", _ => "Excluído definitivamente",
    };

    partial void OnIsSelectedChanged(bool value) => changed();
}

/// <summary>Restauração compartilhada entre Quarentena e T9Recovery.</summary>
public abstract class RestoringViewModel(AppServices services, IUserInterface ui) : PageViewModel(services, ui)
{
    protected async Task RestoreAsync(IReadOnlyList<JournalItem> items)
    {
        if (items.Count == 0) return;
        var simulate = Services.Settings.Current.SimulationMode;
        var occupied = items.Count(i => !i.IsEmptyFolder && Path.Exists(i.Source));
        if (!await Ui.ConfirmAsync(new(simulate ? "Simular restauração" : "Restaurar para o local original", $"{Format.Plural(items.Count, "item", "itens")}, {Format.Bytes(items.Sum(i => i.Size))}.",
                [.. items.GroupBy(i => Path.GetDirectoryName(i.Source) ?? i.Source).OrderByDescending(g => g.Count()).Take(10).Select(g => new DialogLine(g.Key, Format.Plural(g.Count(), "item", "itens")))], simulate ? "Simular" : "Restaurar",
                Footnote: occupied > 0 ? $"{Format.Plural(occupied, "local original já tem outro arquivo", "locais originais já têm outros arquivos")}. Nada será sobrescrito: o item restaurado receberá outro nome." : "Nenhum arquivo existente será sobrescrito."))) return;
        OperationReport? report = null;
        await RunAsync(simulate ? "Simulando" : "Restaurando", async cancellation =>
        {
            using var progress = new UiProgress<OperationProgress>(ShowOperation);
            report = await Services.Files.RestoreAsync(items, ConflictPolicy.Rename, simulate, progress, cancellation);
        });
        Reload();
        if (report is not null) await ReportAsync(report, "Restaurados:");
    }

    protected abstract void Reload();
}

public sealed partial class QuarantineViewModel(AppServices services, IUserInterface ui) : RestoringViewModel(services, ui)
{
    private List<ItemRow> _all = [];

    [ObservableProperty] private IReadOnlyList<ItemRow> _rows = [];
    [ObservableProperty] private string _search = "";
    [ObservableProperty] private string _total = "";
    [ObservableProperty] private string _location = "";
    [ObservableProperty] private string _expiration = "";
    [ObservableProperty] private bool _isEmpty = true;
    [ObservableProperty] private string _selectionText = "Nada selecionado";

    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(RestoreCommand)), NotifyCanExecuteChangedFor(nameof(PurgeCommand))]
    private bool _hasSelection;

    public override void OnShown() => Reload();

    partial void OnSearchChanged(string value) => Filter();

    protected override void Reload()
    {
        _all = [.. Services.Journal.Items(OperationKind.Quarantine, ItemState.Completed).OrderByDescending(i => i.CreatedUtc).Select(i => new ItemRow(i, RefreshSelection))];
        IsEmpty = _all.Count == 0;
        Total = $"{Format.Plural(_all.Count, "item", "itens")}, {Format.Bytes(_all.Sum(r => r.Item.Size))}";
        Location = Services.QuarantineRoot;
        var settings = Services.Settings.Current;
        var expired = Services.Files.ExpiredQuarantine(DateTime.UtcNow).Count;
        var soon = _all.Count(r => r.Item.ExpiresUtc is { } e && e > DateTime.UtcNow && e < DateTime.UtcNow.AddDays(5));
        Expiration = expired > 0 ? $"{Format.Plural(expired, "item passou", "itens passaram")} do prazo de retenção." + (settings.PurgeExpiredAutomatically ? "" : " Nada é excluído sem o seu comando.")
            : soon > 0 ? $"{Format.Plural(soon, "item vence", "itens vencem")} nos próximos cinco dias."
            : $"Retenção de {settings.QuarantineRetentionDays} dias. " + (settings.PurgeExpiredAutomatically ? "Ao fim do prazo, a exclusão é automática." : "Ao fim do prazo, o T9Boost avisa e espera a sua decisão.");
        Filter();
    }

    [RelayCommand]
    private void SelectAll()
    {
        var select = !Rows.All(r => r.IsSelected);
        foreach (var row in Rows) row.IsSelected = select;
    }

    [RelayCommand]
    private void SelectExpired()
    {
        foreach (var row in _all) row.IsSelected = row.Item.ExpiresUtc is { } e && e <= DateTime.UtcNow;
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task Restore() => RestoreAsync([.. _all.Where(r => r.IsSelected).Select(r => r.Item)]);

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task Purge()
    {
        var items = _all.Where(r => r.IsSelected).Select(r => r.Item).ToList();
        var simulate = Services.Settings.Current.SimulationMode;
        if (!await Ui.ConfirmAsync(new(simulate ? "Simular exclusão definitiva" : "Excluir definitivamente?", $"{Format.Plural(items.Count, "item", "itens")}, {Format.Bytes(items.Sum(i => i.Size))}. Esta ação não pode ser desfeita, nem pelo T9Recovery.",
                [.. items.OrderByDescending(i => i.Size).Take(8).Select(i => new DialogLine(Path.GetFileName(i.Source), Format.Bytes(i.Size)))], simulate ? "Simular" : "Excluir definitivamente", Danger: true))) return;
        OperationReport? report = null;
        await RunAsync(simulate ? "Simulando" : "Excluindo", async cancellation =>
        {
            using var progress = new UiProgress<OperationProgress>(ShowOperation);
            report = await Services.Files.PurgeAsync(items, simulate, progress, cancellation);
        });
        Reload();
        if (report is not null) await ReportAsync(report, "Excluídos:");
    }

    [RelayCommand] private void OpenSettings() => Ui.Navigate("Settings");

    private void Filter()
    {
        Rows = Search.Length == 0 ? [.. _all] : [.. _all.Where(r => r.Item.Source.Contains(Search, StringComparison.CurrentCultureIgnoreCase))];
        RefreshSelection();
    }

    private void RefreshSelection()
    {
        var selected = _all.Where(r => r.IsSelected).ToList();
        HasSelection = selected.Count > 0;
        SelectionText = selected.Count == 0 ? "Nada selecionado" : $"{Format.Plural(selected.Count, "item selecionado", "itens selecionados")}  ·  {Format.Bytes(selected.Sum(r => r.Item.Size))}";
    }
}

/// <summary>Um ajuste em vigor, descrito pelo efeito que ele tem.</summary>
public sealed record ChangeRow(SettingChange Change)
{
    public string Title => Change.Kind switch
    {
        ChangeKind.Glass => "Windows Glass: aparência do Windows alterada",
        ChangeKind.Driver => $"{Change.Name}: driver da temperatura do processador instalado",
        ChangeKind.SensorTask => "Leitor de temperatura: abre como administrador sem o aviso do Windows",
        ChangeKind.Power => $"CPU Boost: {Change.Name}",
        ChangeKind.Cs2 => $"CS2 Boost: {Change.Name}",
        ChangeKind.Gpu => $"GPU Boost: {Change.Name}. Antes: {Core.GpuBoost.GpuLimitManager.OriginalOf(Change).Describe()}",
        ChangeKind.Cursor => $"Cursor do mouse: {Change.Name}",
        ChangeKind.Icons => $"Ícones do Windows: {Change.Name}",
        ChangeKind.Fans => "Fan Boost: ventoinhas sob controle do T9Boost",
        ChangeKind.Theme => $"{Change.Name} do Windows",
        _ => $"{Change.Name}: não abre mais com o Windows",
    };
}

public sealed partial class RecoveryViewModel(AppServices services, IUserInterface ui) : RestoringViewModel(services, ui)
{
    [ObservableProperty] private IReadOnlyList<HistoryRow> _sessions = [];
    [ObservableProperty] private HistoryRow? _selected;
    [ObservableProperty] private IReadOnlyList<ItemRow> _items = [];
    [ObservableProperty] private string _detail = "";
    [ObservableProperty] private bool _isEmpty = true;

    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(RestoreSessionCommand))] private bool _canRestoreSession;
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(RestoreSelectedCommand))] private bool _canRestoreSelected;

    /// <summary>Ajustes em vigor que podem voltar ao valor original.</summary>
    [ObservableProperty] private IReadOnlyList<ChangeRow> _changes = [];

    public override void OnShown() => Reload();

    [RelayCommand]
    private async Task Revert(ChangeRow row)
    {
        var change = row.Change;
        if (change.Kind == ChangeKind.Glass)
        {
            await RunAsync("Restaurando a aparência original...", async _ =>
            {
                await Services.Glass.DisableAsync();
                Ui.Notify("Aparência original restaurada.", NoticeKind.Success);
            });
            Reload();
            return;
        }

        if (change.Kind == ChangeKind.Driver)
        {
            await RunAsync("Removendo o leitor de temperatura...", _ => Services.CpuTemperature.RemoveAsync(Ui));
            Reload();
            return;
        }

        if (change.Kind == ChangeKind.SensorTask)
        {
            await RunAsync("Restaurando o aviso do Windows...", _ => Services.CpuTemperature.RestorePromptAsync(Ui));
            Reload();
            return;
        }

        if (change.Kind == ChangeKind.Power)
        {
            await RunAsync("Restaurando o plano de energia...", async cancellation =>
            {
                var name = await Services.CpuBoost.Profiles.RestoreAsync(cancellation);
                Services.Journal.RecordAdjustment("CPU Boost: ajuste desfeito", $"Em uso: {name}.");
                Ui.Notify($"Plano de energia restaurado: {name}.", NoticeKind.Success);
            });
            Reload();
            return;
        }

        if (change.Kind == ChangeKind.Cs2)
        {
            await RunAsync("Desfazendo o ajuste do CS2...", async _ => Cs2BoostViewModel.Report(await Services.Cs2Boost.RevertAsync(change), Ui));
            Reload();
            return;
        }

        if (change.Kind == ChangeKind.Gpu)
        {
            await RunAsync("Devolvendo o limite de FPS original...", async _ => GpuBoostViewModel.Report(await Services.GpuBoost.RestoreAsync(), Ui));
            Reload();
            return;
        }

        if (change.Kind == ChangeKind.Cursor)
        {
            await RunAsync("Restaurando o cursor original...", async _ =>
            {
                await Task.Run(Services.Cursors.Restore);
                Services.Settings.Update(s => s with { Cursor = new() });
                Ui.Notify("Cursor original restaurado.", NoticeKind.Success);
            });
            Reload();
            return;
        }

        if (change.Kind == ChangeKind.Icons)
        {
            await RunAsync("Restaurando os ícones originais...", async _ =>
            {
                await Services.IconSwitch.RestoreAsync();
                Ui.Notify("Ícones originais restaurados.", NoticeKind.Success);
            });
            Reload();
            return;
        }

        if (change.Kind == ChangeKind.Theme)
        {
            if (Windows.Glass.WindowsInterface.RestoreTheme(change, Services.Changes)) Ui.Notify("Tema anterior do Windows restaurado.", NoticeKind.Success);
            else Ui.Notify("O Windows não confirmou a troca. Ajuste em Configurações do Windows > Personalização > Cores.", NoticeKind.Error);
            Reload();
            return;
        }

        if (change.Kind == ChangeKind.Fans)
        {
            await RunAsync("Devolvendo as ventoinhas à BIOS...", async _ =>
            {
                if (Services.FanBoost.State != Windows.Fans.FanSessionState.Running) Ui.Notify("O controle já foi encerrado. Reinicie o PC para garantir o padrão da BIOS.", NoticeKind.Warning);
                else if ((await Services.FanBoost.RestoreAsync()).Count > 0) Ui.Notify("Nem todas confirmaram a devolução e ficaram em 100%. Reiniciar o PC resolve.", NoticeKind.Warning);
                else Ui.Notify("Ventoinhas de volta ao controle da BIOS.", NoticeKind.Success);
            });
            Reload();
            return;
        }

        if (new StartupManager(Services.Changes).Revert(change)) Ui.Notify($"{change.Name} volta a abrir com o Windows.", NoticeKind.Success);
        else Ui.Notify("Não foi possível desfazer. Ajuste em Configurações do Windows > Aplicativos > Inicialização.", NoticeKind.Error);
        Reload();
    }

    protected override void Reload()
    {
        Changes = [.. Services.Changes.Active().Select(c => new ChangeRow(c))];
        var previous = Selected?.Session.Id;
        // As linhas são comparadas por valor: sem limpar, reselecionar a mesma operação não atualizaria a situação dos itens.
        Selected = null;
        Sessions = [.. Services.Journal.Sessions().Where(s => !s.Simulated).Select(s => new HistoryRow(s))];
        IsEmpty = Sessions.Count == 0;
        Selected = Sessions.FirstOrDefault(s => s.Session.Id == previous) ?? Sessions.FirstOrDefault();
    }

    partial void OnSelectedChanged(HistoryRow? value)
    {
        Items = value is null ? [] : [.. Services.Journal.SessionItems(value.Session.Id).Select(i => new ItemRow(i, Refresh))];
        var restorable = Items.Count(i => i.CanRestore);
        Detail = value?.Session.Kind switch
        {
            null => "",
            OperationKind.Clean => "Não reversível: a limpeza remove apenas arquivos descartáveis, que os aplicativos recriam quando precisam.",
            OperationKind.Purge => "Não reversível: os itens foram excluídos definitivamente por decisão sua.",
            OperationKind.Uninstall => "Não reversível: para ter o programa de volta, é preciso instalar de novo.",
            OperationKind.Adjust => "Cada ajuste em vigor pode ser desfeito na lista acima.",
            OperationKind.Restore => "Restauração concluída. Os arquivos estão no local original.",
            _ when restorable > 0 => $"Reversível: {Format.Plural(restorable, "item pode voltar", "itens podem voltar")} ao local original.",
            _ => "Todos os itens desta operação já foram restaurados ou excluídos definitivamente.",
        };
        Refresh();
    }

    [RelayCommand(CanExecute = nameof(CanRestoreSession))]
    private Task RestoreSession() => RestoreAsync([.. Items.Where(i => i.CanRestore).Select(i => i.Item)]);

    [RelayCommand(CanExecute = nameof(CanRestoreSelected))]
    private Task RestoreSelected() => RestoreAsync([.. Items.Where(i => i is { CanRestore: true, IsSelected: true }).Select(i => i.Item)]);

    [RelayCommand]
    private Task Reindex() => RunAsync("Verificando a pasta de quarentena", async _ =>
    {
        var interrupted = 0;
        var found = await Task.Run(() =>
        {
            interrupted = Services.Files.RecoverInterrupted();
            return Services.Files.ReindexQuarantine(Services.QuarantineRoot, Services.Settings.Current.QuarantineRetentionDays);
        });
        Reload();
        Ui.Notify(found + interrupted == 0 ? "Tudo certo: nenhuma operação pendente e nenhum arquivo fora do registro."
            : $"{Format.Plural(found, "arquivo recolocado", "arquivos recolocados")} no registro e {Format.Plural(interrupted, "operação interrompida resolvida", "operações interrompidas resolvidas")}.", NoticeKind.Success);
    });

    private void Refresh()
    {
        CanRestoreSession = Items.Any(i => i.CanRestore);
        CanRestoreSelected = Items.Any(i => i is { CanRestore: true, IsSelected: true });
    }
}

public sealed partial class HistoryViewModel(AppServices services, IUserInterface ui) : PageViewModel(services, ui)
{
    [ObservableProperty] private IReadOnlyList<HistoryRow> _sessions = [];
    [ObservableProperty] private HistoryRow? _selected;
    [ObservableProperty] private string _details = "";
    [ObservableProperty] private IReadOnlyList<double> _health = [];
    [ObservableProperty] private string _healthText = "";
    [ObservableProperty] private bool _isEmpty = true;

    public override void OnShown()
    {
        Sessions = [.. Services.Journal.Sessions().Select(s => new HistoryRow(s))];
        IsEmpty = Sessions.Count == 0;
        Selected = Sessions.FirstOrDefault();
        var health = Services.History.Health(60).OrderBy(h => h.TakenUtc).ToList();
        Health = [.. health.Select(h => (double)h.Score)];
        HealthText = health.Count switch
        {
            0 => "Nenhum diagnóstico registrado.",
            1 => $"Um diagnóstico registrado, com nota {health[0].Score}.",
            _ => $"{Format.Count(health.Count)} diagnósticos desde {Format.Date(health[0].TakenUtc)}. Última nota: {health[^1].Score}.",
        };
    }

    partial void OnSelectedChanged(HistoryRow? value) => Details = value is null ? "" : value.Session.Details.Length == 0 ? "Sem ocorrências." : value.Session.Details;

    [RelayCommand]
    private void Export()
    {
        if (Ui.PickSaveFile("Exportar histórico", $"T9Boost-historico-{DateTime.Now:yyyy-MM-dd}.csv", "Planilha CSV (*.csv)|*.csv") is not { } file) return;
        var text = new StringBuilder("Início;Fim;Operação;Descrição;Simulação;Situação;Itens;Falhas;Bytes;Bytes liberados\r\n");
        foreach (var row in Sessions)
            text.Append(string.Join(';', new[]
            {
                Format.DateTime(row.Session.StartedUtc), Format.DateTime(row.Session.FinishedUtc), row.Kind, row.Session.Title, row.Session.Simulated ? "Sim" : "Não", row.Status,
                row.Session.Completed.ToString(Format.Culture), row.Session.Failed.ToString(Format.Culture), row.Session.Bytes.ToString(Format.Culture), row.Session.FreedBytes.ToString(Format.Culture),
            }.Select(Cell))).Append("\r\n");
        File.WriteAllText(file, text.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        Ui.Notify("Histórico exportado.", NoticeKind.Success);
    }

    // Aspas, e apóstrofo em valores que uma planilha interpretaria como fórmula.
    private static string Cell(string value) => $"\"{(value.Length > 0 && "=+-@".Contains(value[0]) ? "'" : "")}{value.Replace("\"", "\"\"")}\"";
}
