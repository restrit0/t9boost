using System.IO;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using T9Boost.App.Services;
using T9Boost.Core.Analysis;
using T9Boost.Core.Cleaning;
using T9Boost.Core.Common;
using T9Boost.Core.Diagnostics;
using T9Boost.Core.Files;
using T9Boost.Core.Programs;
using T9Boost.Core.Recovery;
using T9Boost.Windows;

namespace T9Boost.App.ViewModels;

public sealed partial class Toggle(string name, bool on) : ObservableObject
{
    [ObservableProperty] private bool _isOn = on;
    public string Name { get; } = name;
}

/// <summary>Central de análise: reúne o que os motores existentes encontram e resolve tudo na mesma página.</summary>
public sealed partial class AnalysisViewModel : PageViewModel
{
    private const int Preview = 6;
    private static readonly string System = Path.GetPathRoot(Environment.SystemDirectory)!;
    private static readonly Choice<string> AllKinds = new("Todos os tipos", "");

    private readonly DiagnosticsViewModel _diagnostics;
    private readonly StartupManager _startup;
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly IReadOnlyList<SectionRow> _sections;
    private List<ResultRow> _all = [];
    private IReadOnlyList<string> _roots = [];
    private PauseGate _gate = PauseGate.AlwaysOpen;
    private DateTime _started;
    private bool _updating;

    public AnalysisViewModel(AppServices services, IUserInterface ui, DiagnosticsViewModel diagnostics, OldFilesViewModel oldFiles) : base(services, ui)
    {
        (_diagnostics, OldFiles) = (diagnostics, oldFiles);
        _startup = new(services.Changes);
        _sections = [.. Enum.GetValues<AnalysisCategory>().Select(c => new SectionRow(c, this))];
        Categories = [.. _sections.Select(s => new Toggle(s.Title, true))];
        Volumes = [.. HardwareProbe.Volumes().Select(v => new Toggle(v.Root, true))];
        Sizes = [new("Qualquer tamanho", 0L), .. new[] { 100L << 20, 500L << 20, 1L << 30, 5L << 30, 10L << 30, 50L << 30 }.Select(s => new Choice<long>($"Acima de {(s < 1L << 30 ? $"{s >> 20} MB" : $"{s >> 30} GB")}", s))];
        Ages = [new("Qualquer data", 0), new("Parado há 30 dias", 30), new("Parado há 60 dias", 60), new("Parado há 90 dias", 90), new("Parado há 5 meses", 150), new("Parado há 1 ano", 365)];
        Orders = [new("Maiores primeiro", "Size"), new("Mais antigos primeiro", "Age"), new("Nome", "Name")];
        KeepRules = [new("Manter a melhor organizada", KeepRule.BestPlace), new("Manter a mais recente", KeepRule.Newest), new("Manter a mais antiga", KeepRule.Oldest)];
        (_minimumSize, _age, _order, _keep, _kind) = (Sizes[0], Ages[0], Orders[0], KeepRules[0], AllKinds);
        _clock.Tick += (_, _) => Elapsed = Format.Duration(DateTime.UtcNow - _started);
    }

    public OldFilesViewModel OldFiles { get; }
    public IReadOnlyList<Toggle> Categories { get; }
    public IReadOnlyList<Toggle> Volumes { get; }
    public RowList Rows { get; } = [];
    public IReadOnlyList<Choice<long>> Sizes { get; }
    public IReadOnlyList<Choice<int>> Ages { get; }
    public IReadOnlyList<Choice<string>> Orders { get; }
    public IReadOnlyList<Choice<KeepRule>> KeepRules { get; }

    [ObservableProperty] private IReadOnlyList<Choice<string>> _kinds = [AllKinds];
    [ObservableProperty] private string _search = "";
    [ObservableProperty] private Choice<long> _minimumSize;
    [ObservableProperty] private Choice<int> _age;
    [ObservableProperty] private Choice<string> _order;
    [ObservableProperty] private Choice<string> _kind;
    [ObservableProperty] private Choice<KeepRule> _keep;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsStart)), NotifyPropertyChangedFor(nameof(IsRunning)), NotifyPropertyChangedFor(nameof(IsResults))] private bool _hasResults;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsStart)), NotifyPropertyChangedFor(nameof(IsRunning)), NotifyPropertyChangedFor(nameof(IsResults))] private bool _isAnalyzing;
    [ObservableProperty] private bool _isCustomizing;

    [ObservableProperty] private bool _isPaused;
    [ObservableProperty] private string _elapsed = "";
    [ObservableProperty] private string _stepText = "";
    [ObservableProperty] private string _filesSeen = "0";
    [ObservableProperty] private string _spaceFound = Format.Bytes(0);
    [ObservableProperty] private string _itemsFound = "0";

    [ObservableProperty] private string _headline = "";
    [ObservableProperty] private string _recoverable = "";
    [ObservableProperty] private string _highlights = "";
    [ObservableProperty] private string _scope = "";
    [ObservableProperty] private string? _reportTitle;
    [ObservableProperty] private IReadOnlyList<DialogLine> _report = [];
    [ObservableProperty] private string? _ignoredText;

    [ObservableProperty] private bool _hasSelection;
    [ObservableProperty] private string _selectionText = "Nada selecionado";
    [ObservableProperty] private string _executeLabel = "";
    [ObservableProperty] private bool _canTransferSelection;

    public bool IsStart => !HasResults && !IsAnalyzing;
    public bool IsRunning => IsAnalyzing;
    public bool IsResults => HasResults && !IsAnalyzing;

    public override void OnShown() => ShowIgnored();

    partial void OnSearchChanged(string value) => Refresh();
    partial void OnMinimumSizeChanged(Choice<long> value) => Refresh();
    partial void OnAgeChanged(Choice<int> value) => Refresh();
    partial void OnOrderChanged(Choice<string> value) => Refresh();
    partial void OnKindChanged(Choice<string> value) => Refresh();

    partial void OnKeepChanged(Choice<KeepRule> value)
    {
        // A nova regra vale para os grupos que já têm cópias marcadas.
        foreach (var group in Copies(_all).Where(g => g.Any(r => r.IsSelected))) SelectCopies(group);
        OnSelectionChanged();
    }

    // Análise

    [RelayCommand] public Task Complete() => StartAsync(true);
    [RelayCommand] private Task Quick() => StartAsync(false);
    [RelayCommand] private void Customize() => (HasResults, IsCustomizing) = (false, true);
    [RelayCommand] private void CloseCustomize() => (IsCustomizing, HasResults) = (false, _all.Count > 0);

    [RelayCommand]
    private Task Custom()
    {
        var categories = _sections.Where((_, i) => Categories[i].IsOn).Select(s => s.Category).ToHashSet();
        var folders = OldFiles.Folders.Where(f => f.IsSelected).Select(f => f.Path).ToList();
        if (categories.Count == 0)
        {
            Ui.Notify("Marque ao menos uma categoria.", NoticeKind.Warning);
            return Task.CompletedTask;
        }

        if (OldFiles.ReadPeriod() is not { } cutoff) return Task.CompletedTask;
        return AnalyzeAsync(new() { Categories = categories, Folders = folders, Volumes = [.. Volumes.Where(v => v.IsOn).Select(v => v.Name)], CutoffUtc = cutoff, CleaningRules = CleaningSelection() });
    }

    private Task StartAsync(bool complete)
    {
        var volumes = HardwareProbe.Volumes();
        var folders = Services.AuthorizedFolders;
        if (complete) folders = [.. Services.Locations.PersonalFolders.Select(f => f.Path).Where(Directory.Exists), .. folders, .. volumes.Where(v => !v.IsSystem).Select(v => v.Root)];
        return AnalyzeAsync(new()
        {
            Categories = complete ? Enum.GetValues<AnalysisCategory>().ToHashSet() : [AnalysisCategory.Cleaning, AnalysisCategory.OldFiles, AnalysisCategory.Programs, AnalysisCategory.Startup, AnalysisCategory.Memory, AnalysisCategory.Health],
            Folders = OldFileScanner.Deduplicate(folders), Volumes = complete ? [.. volumes.Select(v => v.Root)] : [], CutoffUtc = Services.Settings.Current.CutoffUtc(DateTime.UtcNow), CleaningRules = CleaningSelection(),
        });
    }

    private IReadOnlySet<string> CleaningSelection() => CleaningCatalog.InitialSelection(Services.Settings.Current.CleaningRules, Services.Settings.Current.CleaningRulesRevision).ToHashSet();

    public async Task AnalyzeAsync(AnalysisRequest request)
    {
        if (IsBusy) return;
        AnalysisOutcome? outcome = null;
        _gate = new(Services.Guard.Gate);
        _started = DateTime.UtcNow;
        (IsAnalyzing, IsPaused, IsCustomizing, ReportTitle, Elapsed, StepText, FilesSeen, SpaceFound, ItemsFound) = (true, false, false, null, "", "", "0", Format.Bytes(0), "0");
        _clock.Start();
        try
        {
            await RunAsync("Analisando seu computador...", async cancellation =>
            {
                using var progress = new UiProgress<AnalysisProgress>(ShowProgress);
                outcome = await Task.Run(() => new PcAnalyzer(Services.Locations, Services.Platform, Services.Cleaning, Services.Hardware, Services.Monitor)
                    .RunAsync(request, Services.CreatePolicy(), _gate, progress, cancellation), cancellation);
            });
        }
        finally
        {
            _clock.Stop();
            IsAnalyzing = false;
        }

        if (outcome is null) return;
        if (outcome.Snapshot is { } snapshot) _diagnostics.Use(snapshot);
        var ignored = Services.Settings.Current.IgnoredItems.ToHashSet(PathGuard.Comparer);
        _roots = outcome.Roots;
        _all = [.. outcome.Result.Items.Where(i => !ignored.Contains(i.Id)).Select(i => new ResultRow(i, this))];
        foreach (var section in _sections) (section.ShowAll, section.IsExpanded) = (false, true);
        Scope = $"{Format.Plural(outcome.Files, "arquivo verificado", "arquivos verificados")} em {Format.Duration(outcome.Duration)}."
            + (outcome.Unavailable.Count > 0 ? $" Não concluído: {string.Join("; ", outcome.Unavailable.Select(u => u.ToLower(Format.Culture)))}." : "");
        HasResults = true;
        Rebuild();
    }

    [RelayCommand]
    private void TogglePause()
    {
        IsPaused = !IsPaused;
        if (IsPaused) _gate.Pause();
        else _gate.Resume();
        ProgressText = IsPaused ? "Análise pausada" : "Continuando...";
    }

    private void ShowProgress(AnalysisProgress p)
    {
        (IsIndeterminate, Progress) = (p.Fraction is null, (p.Fraction ?? 0) * 100);
        ProgressText = IsPaused ? "Análise pausada" : Services.Guard.RunningGame is { } game ? $"Análise pausada: {game} em execução" : p.Message;
        StepText = $"Etapa {p.Step} de {p.Steps}{(p.Fraction is { } f ? $"  ·  {Format.Percent(f * 100)}" : "")}";
        (FilesSeen, SpaceFound, ItemsFound) = (Format.Count(p.Files), Format.Bytes(p.Recoverable), Format.Count(p.Found));
    }

    // Lista

    /// <summary>Refaz os totais do resumo e os tipos disponíveis; necessário quando itens entram ou saem.</summary>
    private void Rebuild()
    {
        // Quando sobra uma só, porque as outras saíram ou foram ignoradas, ela deixa de ser cópia.
        var single = Copies(_all).Where(g => g.Count == 1).Select(g => g[0]).ToHashSet();
        _all.RemoveAll(single.Contains);
        var totals = AnalysisResult.Sum([.. _all.Select(r => r.Item)], _all.Any(r => r.CanTransfer) ? System : null);
        Headline = totals.HasAnything ? "Encontramos oportunidades para melhorar seu PC!" : "Seu PC está em ordem.";
        Recoverable = Format.Bytes(totals.Recoverable);
        Highlights = AnalysisResult.Describe(totals, canTransfer: true);
        var previous = Kind?.Value;
        _updating = true;
        Kinds = [AllKinds, .. _all.Where(r => r.Item.File is not null).GroupBy(r => r.Item.Kind).OrderByDescending(g => g.Sum(r => r.Item.Size)).Select(g => new Choice<string>($"{g.Key} ({Format.Count(g.Count())})", g.Key))];
        Kind = Kinds.FirstOrDefault(k => k.Value == previous) ?? AllKinds;
        _updating = false;
        ShowIgnored();
        Refresh();
    }

    private bool Matches(ResultRow row)
    {
        var item = row.Item;
        return (Search.Length == 0 || item.Name.Contains(Search, StringComparison.CurrentCultureIgnoreCase) || item.Location.Contains(Search, StringComparison.CurrentCultureIgnoreCase))
            && item.Size >= MinimumSize.Value && (Kind is null || Kind.Value.Length == 0 || item.File is not null && item.Kind == Kind.Value)
            && (Age.Value == 0 || item.LastEvidenceUtc is { } last && last < DateTime.UtcNow.AddDays(-Age.Value));
    }

    private void Refresh()
    {
        if (_updating) return;
        var rows = new List<object>();
        foreach (var section in _sections)
        {
            var items = _all.Where(r => r.Item.Category == section.Category && Matches(r)).ToList();
            if (items.Count == 0) continue;
            if (section.HasCopies) items = [.. items.GroupBy(r => r.Item.Group!.Sha256).SelectMany(g => g)];
            else if (Order.Value == "Name") items = [.. items.OrderBy(r => r.Item.Name, StringComparer.CurrentCultureIgnoreCase)];
            else if (Order.Value == "Age") items = [.. items.OrderBy(r => r.Item.LastEvidenceUtc ?? DateTime.MaxValue)];
            section.Summary = Summarize(section.Category, items);
            section.CanSelect = items.Any(r => r.CanSelect);
            rows.Add(section);
            if (!section.IsExpanded) continue;

            var shown = 0;
            string? group = null;
            foreach (var row in items)
            {
                // Um conjunto de cópias nunca é cortado ao meio.
                var starts = section.HasCopies && row.Item.Group!.Sha256 != group;
                if (!section.ShowAll && shown >= Preview && (starts || !section.HasCopies)) break;
                if (starts)
                {
                    group = row.Item.Group!.Sha256;
                    var copies = items.Count(r => r.Item.Group!.Sha256 == group);
                    rows.Add(new CopiesRow($"{Format.Plural(copies, "arquivo idêntico", "arquivos idênticos")}  ·  libera {Format.Bytes((copies - 1) * row.Item.Size)} mantendo um"));
                }

                rows.Add(row);
                shown++;
            }

            if (shown < items.Count) rows.Add(new MoreRow(section, $"Ver todos ({Format.Count(items.Count)})"));
            else if (section.ShowAll && items.Count > Preview) rows.Add(new MoreRow(section, "Mostrar menos"));
        }

        Rows.Show(rows);
        OnSelectionChanged();
    }

    private static string Summarize(AnalysisCategory category, List<ResultRow> rows)
    {
        var size = rows.Sum(r => r.Item.Size);
        var count = Format.Plural(rows.Count, "item", "itens");
        var recoverable = AnalysisResult.Recoverable(rows.Select(r => r.Item));
        return category switch
        {
            AnalysisCategory.Startup or AnalysisCategory.Health => count,
            AnalysisCategory.Memory => $"{count}  ·  {Format.Bytes(size)} em uso",
            AnalysisCategory.Programs => $"{count}  ·  {Format.Bytes(size)}  ·  {Format.Plural(rows.Count(r => r.Item.IsOpportunity), "pouco utilizado", "pouco utilizados")}",
            AnalysisCategory.LargeFiles => $"{count}  ·  {Format.Bytes(size)} ocupados",
            _ => $"{count}  ·  {Format.Bytes(size)} ocupados  ·  {Format.Bytes(recoverable)} recuperáveis",
        };
    }

    [RelayCommand]
    private void ToggleSection(SectionRow section)
    {
        section.IsExpanded = !section.IsExpanded;
        Refresh();
    }

    [RelayCommand]
    private void ToggleAllSections()
    {
        var expand = _sections.Any(s => !s.IsExpanded);
        foreach (var section in _sections) section.IsExpanded = expand;
        Refresh();
    }

    [RelayCommand]
    private void More(MoreRow row)
    {
        row.Section.ShowAll = !row.Section.ShowAll;
        Refresh();
    }

    [RelayCommand] private static void ToggleDetails(ResultRow row) => row.IsExpanded = !row.IsExpanded;

    // Seleção

    private IEnumerable<ResultRow> Visible(AnalysisCategory category) => _all.Where(r => r.Item.Category == category && Matches(r));

    private static IEnumerable<List<ResultRow>> Copies(IEnumerable<ResultRow> rows) => rows.Where(r => r.Item.Group is not null).GroupBy(r => r.Item.Group!.Sha256).Select(g => g.ToList());

    /// <summary>A última cópia de um conjunto nunca pode ser marcada.</summary>
    internal bool MaySelect(ResultRow row)
    {
        if (!row.CanSelect) return false;
        if (row.Item.Group is not { } group || _all.Any(r => r != row && r.Item.Group?.Sha256 == group.Sha256 && !r.IsSelected)) return true;
        Ui.Notify("Uma das cópias precisa ficar. Desmarque outra antes de marcar esta.", NoticeKind.Warning);
        return false;
    }

    private void SelectCopies(List<ResultRow> group)
    {
        var keep = DuplicateKeeper.Keep(group[0].Item.Group! with { Files = [.. group.Select(r => (DuplicateFile)r.Item.Source)] }, Keep.Value).Path;
        foreach (var row in group) row.SetSilently(row.Item.Id != keep);
    }

    internal void SelectSection(SectionRow section, bool select)
    {
        var rows = Visible(section.Category).ToList();
        if (select && section.HasCopies) SelectAllCopies(rows);
        else foreach (var row in rows) row.SetSilently(select);
        OnSelectionChanged();
    }

    /// <summary>As cópias escondidas pelo filtro também contam na escolha de qual manter, mas não são marcadas.</summary>
    private void SelectAllCopies(List<ResultRow> visible)
    {
        var allowed = visible.ToHashSet();
        var wanted = allowed.Select(r => r.Item.Group!.Sha256).ToHashSet();
        foreach (var group in Copies(_all).Where(g => wanted.Contains(g[0].Item.Group!.Sha256)))
        {
            SelectCopies(group);
            foreach (var row in group.Where(r => !allowed.Contains(r))) row.SetSilently(false);
        }
    }

    /// <summary>Programas e inicialização ficam de fora: são decisões individuais, disponíveis na própria categoria.</summary>
    [RelayCommand]
    private void SelectAll()
    {
        foreach (var section in _sections.Where(s => s.Category is AnalysisCategory.Cleaning or AnalysisCategory.OldFiles or AnalysisCategory.Duplicates or AnalysisCategory.Development or AnalysisCategory.LargeFiles))
        {
            var rows = Visible(section.Category).ToList();
            if (section.HasCopies) SelectAllCopies(rows);
            else foreach (var row in rows) row.SetSilently(true);
        }

        OnSelectionChanged();
    }

    [RelayCommand]
    private void SelectNone()
    {
        foreach (var row in _all) row.SetSilently(false);
        OnSelectionChanged();
    }

    [RelayCommand]
    private void SelectSafe()
    {
        foreach (var row in _all) row.SetSilently(row.Item.Safety == SafetyClass.Safe);
        OnSelectionChanged();
    }

    [RelayCommand]
    private void Invert()
    {
        foreach (var row in _all.Where(r => r.Item.Group is null && Matches(r))) row.SetSilently(!row.IsSelected);
        foreach (var group in Copies(_all.Where(Matches)))
        {
            foreach (var row in group) row.SetSilently(!row.IsSelected);
            if (group.All(r => r.IsSelected)) SelectCopies(group);
        }

        // Com cópias escondidas pelo filtro, o conjunto inteiro poderia acabar marcado.
        foreach (var group in Copies(_all).Where(g => g.All(r => r.IsSelected))) SelectCopies(group);
        OnSelectionChanged();
    }

    internal void OnSelectionChanged()
    {
        var selected = _all.Where(r => r.IsSelected).ToList();
        foreach (var section in _sections)
        {
            var rows = Visible(section.Category).Where(r => r.CanSelect).ToList();
            var marked = rows.Where(r => r.IsSelected).ToList();
            var full = section.HasCopies ? rows.Count - Copies(rows).Count() : rows.Count;
            section.ShowState(marked.Count == 0 ? false : marked.Count >= full ? true : null, marked.Count == 0 ? "" : $"{Format.Plural(marked.Count, "marcado", "marcados")}  ·  {Format.Bytes(marked.Sum(r => r.Item.Size))}");
        }

        HasSelection = selected.Count > 0;
        var space = selected.Where(r => r.Item.Category != AnalysisCategory.Startup).Sum(r => r.Item.Size);
        var programs = selected.Count(r => r.Item.Category == AnalysisCategory.Programs);
        SelectionText = selected.Count == 0 ? "Nada selecionado" : $"{Format.Plural(selected.Count, "item selecionado", "itens selecionados")}{(space > 0 ? $"  ·  {Format.Bytes(space)}" : "")}{(programs > 0 ? $"  ·  {Format.Plural(programs, "programa", "programas")}" : "")}";
        CanTransferSelection = selected.Count > 0 && selected.All(r => r.CanTransfer);
        ExecuteLabel = selected.Select(r => r.Item.Category switch { AnalysisCategory.Cleaning => "Limpar", AnalysisCategory.Programs => "Desinstalar", AnalysisCategory.Startup => "Não abrir sozinhos", _ => "Apagar" }).Distinct().ToList() switch
        {
            [] => "", [var only] => selected.Count > 1 && only != "Não abrir sozinhos" ? only + " selecionados" : only, _ => "Revisar e executar",
        };
    }

    // Ações

    [RelayCommand] private static void Open(ResultRow row) => _ = Shell.OpenFile(row.Item.Id);
    [RelayCommand] private static void Show(ResultRow row) => _ = row.Item.Source is ProgramAssessment { Program.Location: { } folder } ? Shell.OpenFile(folder) : Shell.ShowInFolder(row.Item.Id);
    [RelayCommand] private Task Execute() => ExecuteAsync([.. _all.Where(r => r.IsSelected)]);
    [RelayCommand] private Task Transfer() => TransferAsync([.. _all.Where(r => r.IsSelected)]);
    [RelayCommand] private Task TransferOne(ResultRow row) => TransferAsync([row]);
    [RelayCommand] private void Ignore() => Exclude([.. _all.Where(r => r.IsSelected)]);
    [RelayCommand] private void IgnoreOne(ResultRow row) => Exclude([row]);

    [RelayCommand]
    private void Protect(ResultRow row)
    {
        Services.Exclusions.Add(row.Item.Id, ExclusionKind.Protect);
        Remove([row]);
        Ui.Notify("Protegido. O T9Boost não vai mais sugerir nem alterar este item. A lista fica em Configurações.", NoticeKind.Success);
    }

    private void Exclude(IReadOnlyList<ResultRow> rows)
    {
        Services.Settings.Update(s => s with { IgnoredItems = [.. s.IgnoredItems.Union(rows.Select(r => r.Item.Id), PathGuard.Comparer)] });
        Remove(rows);
        Ui.Notify($"{Format.Plural(rows.Count, "item será ignorado", "itens serão ignorados")} nas próximas análises.", NoticeKind.Success);
    }

    [RelayCommand]
    private void ForgetIgnored()
    {
        Services.Settings.Update(s => s with { IgnoredItems = [] });
        ShowIgnored();
        Ui.Notify("Os itens ignorados voltam a aparecer na próxima análise.");
    }

    private void ShowIgnored() => IgnoredText = Services.Settings.Current.IgnoredItems.Count is > 0 and var count ? $"Voltar a mostrar {Format.Plural(count, "ignorado", "ignorados")}" : null;

    [RelayCommand]
    private async Task Act(ResultRow row)
    {
        switch (row.Item.Source)
        {
            case AppUsage { Path: { } path } app:
                if (!await Ui.ConfirmAsync(new($"Fechar {app.Name}?", "O T9Boost pedirá ao programa que feche as janelas, como se você clicasse no X.", [new("Memória em uso", Format.Bytes(app.PrivateBytes))], "Pedir para fechar",
                        Footnote: "Se houver trabalho não salvo, o próprio programa pergunta o que fazer. O encerramento nunca é forçado."))) return;
                if (Shell.RequestClose(path) == 0) Ui.Notify($"{app.Name} não tem janela aberta e não foi alterado.", NoticeKind.Warning);
                else
                {
                    Remove([row]);
                    Ui.Notify($"Pedido enviado a {app.Name}.", NoticeKind.Success);
                }

                break;
            case Finding finding: _diagnostics.ActCommand.Execute(finding); break;
            case StartupEntry { PerUser: false }: _ = Shell.OpenTool("ms-settings:startupapps"); break;
            default:
                if (row.Item.Group is null || MaySelect(row)) await ExecuteAsync([row]);
                break;
        }
    }

    private async Task TransferAsync(List<ResultRow> rows)
    {
        rows = [.. rows.Where(r => r.CanTransfer)];
        var other = HardwareProbe.Volumes().Where(v => !v.IsSystem).MaxBy(v => v.Free);
        if (rows.Count == 0 || Ui.PickFolder("Escolha a pasta de destino, de preferência em outro disco", other?.Root) is not { } destination) return;
        await TransferToAsync(rows, destination);
    }

    internal async Task TransferToAsync(List<ResultRow> rows, string destination)
    {
        var simulate = Services.Settings.Current.SimulationMode;
        var bytes = rows.Sum(r => r.Item.Size);
        var free = HardwareProbe.Volumes().FirstOrDefault(v => PathGuard.IsInside(destination, v.Root))?.Free;
        var lines = Largest(rows);
        if (free is { } available) lines.Insert(0, new("Espaço livre no destino", Format.Bytes(available)));
        if (!await Ui.ConfirmAsync(new(simulate ? "Simular transferência" : "Transferir arquivos", $"{Format.Plural(rows.Count, "arquivo", "arquivos")}, {Format.Bytes(bytes)}, para {destination}.", lines, simulate ? "Simular" : "Transferir",
                Footnote: (Services.Platform.AreOnSameVolume(rows[0].Item.Id, destination) ? "O destino está no mesmo disco: a transferência não libera espaço. " : "")
                    + "Cada cópia é conferida antes de o original ser removido. Dá para desfazer em T9Recovery."))) return;
        OperationReport? report = null;
        await RunAsync(simulate ? "Simulando" : "Transferindo", async cancellation =>
        {
            using var progress = new UiProgress<OperationProgress>(ShowOperation);
            report = await Services.Files.TransferAsync(Operations(rows), Services.CreatePolicy(), _roots, destination, simulate, progress, cancellation);
        });
        if (report is null) return;
        if (!report.Simulated) Remove([.. rows.Where(r => !Path.Exists(r.Item.Id))]);
        await ReportAsync(report, "Transferidos:");
    }

    private static List<OperationItem> Operations(IEnumerable<ResultRow> rows) => [.. rows.Select(r => new OperationItem(r.Item.File!, r.Item.Kind))];

    private static List<DialogLine> Largest(IEnumerable<ResultRow> rows) => [.. rows.OrderByDescending(r => r.Item.Size).Take(6).Select(r => new DialogLine(r.Item.Name, r.Size))];

    private void Remove(IReadOnlyCollection<ResultRow> rows)
    {
        var gone = rows.ToHashSet();
        _all.RemoveAll(gone.Contains);
        Rebuild();
    }

    /// <summary>Uma única confirmação para tudo o que foi escolhido; cada parte segue pelo mecanismo próprio e o resultado é um só.</summary>
    private async Task ExecuteAsync(List<ResultRow> rows)
    {
        if (rows.Count == 0) return;
        var settings = Services.Settings.Current;
        var simulate = settings.SimulationMode;
        var rules = rows.Where(r => r.Item.Source is CleaningRule).ToList();
        var files = rows.Where(r => r.Item.File is not null).ToList();
        var residues = rows.Where(r => r.Item.Source is DevelopmentResidue).ToList();
        var programs = rows.Where(r => r.Item.Source is ProgramAssessment).ToList();
        var startup = rows.Where(r => r.Item.Source is StartupEntry).ToList();

        var option = files.Count == 0 ? null : new DialogOption($"Guardar os arquivos na quarentena por {settings.QuarantineRetentionDays} dias", settings.KeepInQuarantine,
            PathGuard.IsInside(Services.QuarantineRoot, System) ? "Dá para recuperar, mas a quarentena fica no disco do Windows: o espaço dele só é liberado quando ela for esvaziada." : $"Dá para recuperar pelo T9Recovery. Os arquivos vão para {Services.QuarantineRoot}.",
            "Os arquivos serão apagados de vez. Não será possível recuperá-los, nem pelo T9Recovery nem pela Lixeira.");
        var lines = new List<DialogLine>();
        void Add(List<ResultRow> part, string label)
        {
            if (part.Count == 0) return;
            var size = part.Sum(r => r.Item.Size);
            lines.Add(new(label, size > 0 ? $"{Format.Plural(part.Count, "item", "itens")}  ·  {Format.Bytes(size)}" : Format.Plural(part.Count, "item", "itens")));
        }

        Add(rules, "Limpar temporários e caches");
        foreach (var category in files.GroupBy(r => r.Item.Category)) Add([.. category], "Apagar: " + AnalysisResult.Title(category.Key).ToLower(Format.Culture));
        Add(residues, "Apagar: resíduos de desenvolvimento");
        Add(programs, "Desinstalar programas");
        Add(startup, "Deixar de abrir com o Windows");
        if (rows.Count > 1) lines.AddRange(Largest(rows.Where(r => r.Item.Size > 0)).Take(5).Select(l => l with { Label = "Maior: " + l.Label }));
        var hidden = rows.Count(r => r.IsSelected && !Matches(r));
        var notes = new[]
        {
            rules.Any(r => ((CleaningRule)r.Item.Source).RequiresElevation) ? "O Windows pedirá autorização de administrador para a limpeza do sistema." : null,
            rules.Any(r => ((CleaningRule)r.Item.Source).Method == CleaningMethod.RecycleBin) ? "O que está na Lixeira não poderá ser recuperado." : null,
            residues.Count > 0 ? "Dependências e builds saem de vez; o código dos projetos não é tocado." : null,
            programs.Count > 0 ? "O desinstalador oficial de cada programa será aberto, um por vez." : null,
            hidden > 0 ? $"{Format.Plural(hidden, "item selecionado não aparece", "itens selecionados não aparecem")} na lista por causa do filtro." : null,
        };
        if (!await Ui.ConfirmAsync(new(simulate ? "Simular ações" : rows.Count == 1 ? $"{rows[0].ActLabel}: {rows[0].Item.Name}?" : "Confirmar ações", simulate ? "Nada será alterado." : $"{Format.Plural(rows.Count, "item", "itens")}, {Format.Bytes(rows.Sum(r => r.Item.Size))}.", lines,
                simulate ? "Simular" : "Confirmar", Danger: rules.Any(r => ((CleaningRule)r.Item.Source).Method == CleaningMethod.RecycleBin) || residues.Count > 0 || programs.Count > 0, Footnote: string.Join(" ", notes.OfType<string>()) is { Length: > 0 } text ? text : null, Option: option))) return;
        if (option is not null) Services.Settings.Update(s => s with { KeepInQuarantine = option.IsOn });

        var done = new HashSet<ResultRow>();
        var results = new List<DialogLine>();
        var before = FreeSpace();
        var watch = global::System.Diagnostics.Stopwatch.StartNew();
        var kept = 0;
        await RunAsync(simulate ? "Simulando" : "Executando", async cancellation =>
        {
            if (rules.Count > 0)
            {
                using var progress = new UiProgress<string>(p => ProgressText = "Limpando: " + p);
                var report = await Services.Cleaning.ExecuteAsync([.. rules.Select(r => (CleaningRule)r.Item.Source)], simulate, Services.Guard.Gate, progress, cancellation);
                results.Add(new("Temporários e caches", $"{Format.Bytes(report.Bytes)} em {Format.Plural(report.Files, "arquivo", "arquivos")}{(report.Skipped > 0 ? $"; {Format.Plural(report.Skipped, "em uso ficou", "em uso ficaram")}" : "")}"));
                foreach (var problem in report.Results.Where(r => r.Message is not null)) results.Add(new(CleaningCatalog.Find(problem.RuleId)!.Name, problem.Message!));
                var cleaned = report.Results.Where(r => r is { Failed: false, Message: null }).Select(r => r.RuleId).ToHashSet();
                done.UnionWith(rules.Where(r => cleaned.Contains(((CleaningRule)r.Item.Source).Id)));
            }

            if (files.Count > 0)
            {
                // O disco pode ter mudado desde a análise: se a cópia que ficaria sumiu, nenhuma daquele conjunto é apagada.
                var removing = files.Select(r => r.Item.Id).ToHashSet(PathGuard.Comparer);
                var safe = await Task.Run(() => files.GroupBy(r => r.Item.Group).Where(g => g.Key is null || DuplicateKeeper.KeepsOne(g.Key, removing)).SelectMany(g => g).ToList(), cancellation);
                if (safe.Count < files.Count) results.Add(new("Cópias mantidas", $"{Format.Count(files.Count - safe.Count)}: a outra cópia não está mais disponível"));
                using var progress = new UiProgress<OperationProgress>(ShowOperation);
                var report = option!.IsOn
                    ? await Services.Files.QuarantineAsync(Operations(safe), Services.CreatePolicy(), _roots, Services.QuarantineRoot, settings.QuarantineRetentionDays, settings.QuarantineLimitGb * (1L << 30), simulate, progress, cancellation)
                    : await Services.Files.DeleteAsync(Operations(safe), Services.CreatePolicy(), _roots, simulate, progress, cancellation);
                Report(report, option.IsOn ? "Guardados na quarentena" : "Apagados de vez");
                done.UnionWith(safe.Where(r => !Path.Exists(r.Item.Id)));
            }

            if (residues.Count > 0)
            {
                using var progress = new UiProgress<OperationProgress>(ShowOperation);
                Report(await Services.Files.DeleteResiduesAsync([.. residues.Select(r => (DevelopmentResidue)r.Item.Source)], Services.CreatePolicy(), _roots, simulate, progress, cancellation), "Resíduos de desenvolvimento");
                done.UnionWith(residues.Where(r => !Directory.Exists(r.Item.Id)));
            }

            if (startup.Count > 0) results.Add(new("Deixaram de abrir sozinhos", Format.Plural(Disable(startup, simulate, done), "programa", "programas") + ". Dá para desfazer em T9Recovery"));
            foreach (var row in programs)
            {
                cancellation.ThrowIfCancellationRequested();
                (IsIndeterminate, ProgressText) = (true, $"Desinstalando {row.Item.Name}. Siga a janela do desinstalador.");
                results.Add(new(row.Item.Name, await UninstallAsync(row, simulate, done, cancellation)));
            }

            void Report(OperationReport report, string label)
            {
                kept += report.Failures.Count;
                results.Add(new(label, $"{Format.Plural(report.Completed, "item", "itens")}  ·  {Format.Bytes(report.Bytes)}"));
                foreach (var group in report.Failures.GroupBy(f => f.Message).OrderByDescending(g => g.Count()).Take(4)) results.Add(new("Permaneceu: " + group.Key, Format.Plural(group.Count(), "item", "itens")));
            }
        });

        if (results.Count == 0) return;
        var after = FreeSpace();
        if (!simulate)
            results.AddRange(after.Where(a => before.TryGetValue(a.Key, out var old) && Math.Abs(a.Value - old) >= 1 << 20).Select(a => new DialogLine($"Espaço livre em {a.Key}", $"{Format.Bytes(before[a.Key])} → {Format.Bytes(a.Value)}")));
        results.Add(new("Duração", Format.Duration(watch.Elapsed)));
        ReportTitle = simulate ? "Simulação concluída. Nada foi alterado." : done.Count == 0 ? "Nada foi alterado" : done.Count == rows.Count && kept == 0 ? "Seu PC foi otimizado!" : "Concluído com ressalvas";
        Report = results;
        if (!simulate) Remove(done);
    }

    private static Dictionary<string, long> FreeSpace() => HardwareProbe.Volumes().ToDictionary(v => v.Root, v => v.Free);

    private int Disable(List<ResultRow> rows, bool simulate, HashSet<ResultRow> done)
    {
        if (simulate) return rows.Count;
        var session = Services.Journal.BeginSession(OperationKind.Adjust, "Programas que deixaram de abrir com o Windows", false);
        done.UnionWith(rows.Where(r => _startup.Disable((StartupEntry)r.Item.Source)));
        var changed = rows.Count(done.Contains);
        Services.Journal.EndSession(session, changed == rows.Count ? SessionStatus.Completed : changed == 0 ? SessionStatus.Failed : SessionStatus.CompletedWithFailures, changed, rows.Count - changed, 0, 0,
            string.Join('\n', rows.Select(r => $"{r.Item.Name}: {(done.Contains(r) ? "desativado" : "não foi possível alterar")}")));
        return changed;
    }

    private async Task<string> UninstallAsync(ResultRow row, bool simulate, HashSet<ResultRow> done, CancellationToken cancellation)
    {
        if (simulate) return "Seria desinstalado";
        var program = ((ProgramAssessment)row.Item.Source).Program;
        var session = Services.Journal.BeginSession(OperationKind.Uninstall, program.Name, false);
        UninstallResult result;
        try
        {
            result = await Task.Run(() => InstalledPrograms.UninstallAsync(program, cancellation), cancellation);
        }
        catch (OperationCanceledException)
        {
            Services.Journal.EndSession(session, SessionStatus.Cancelled, 0, 0, 0, 0, "O T9Boost parou de acompanhar o desinstalador.");
            throw;
        }

        // O tamanho informado pelo programa é uma estimativa; por isso não entra no espaço liberado do histórico.
        Services.Journal.EndSession(session, result.Removed ? SessionStatus.Completed : SessionStatus.Failed, result.Removed ? 1 : 0, result.Removed ? 0 : 1, row.Item.Size, 0, result.Message ?? "Removido pelo desinstalador oficial.");
        if (result.Removed) done.Add(row);
        return result.Message ?? "Desinstalado";
    }

    [RelayCommand] private void DismissReport() => ReportTitle = null;
}
