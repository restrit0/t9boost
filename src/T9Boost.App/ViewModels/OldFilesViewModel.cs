using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using T9Boost.App.Services;
using T9Boost.Core.Common;
using T9Boost.Core.Files;
using T9Boost.Core.Recovery;
using T9Boost.Windows;

namespace T9Boost.App.ViewModels;

public sealed partial class FolderChoice(string name, string path, bool selected, Action changed) : ObservableObject
{
    [ObservableProperty] private bool _isSelected = selected;
    public string Name { get; } = name;
    public string Path { get; } = path;
    partial void OnIsSelectedChanged(bool value) => changed();
}

public sealed class FileRow(OldFileCandidate file, OldFilesViewModel owner) : ObservableObject
{
    private bool _isSelected;
    private ImageSource? _thumbnail;
    private bool _requested;

    public OldFileCandidate File { get; } = file;
    public string Size => File.Category == FileCategory.EmptyFolder ? "—" : Format.Bytes(File.Size);
    public string Created => Format.Date(File.CreatedUtc);
    public string Modified => Format.Date(File.ModifiedUtc);
    public string Accessed => File.AccessedUtc is null ? "Não registrado" : Format.Date(File.AccessedUtc);
    public string Inactivity => Format.Age(File.LastEvidenceUtc, DateTime.UtcNow);
    public string CategoryLabel => File.Category.Label();
    public string ConfidenceLabel => File.Confidence switch { EvidenceConfidence.High => "Alta", EvidenceConfidence.Medium => "Média", _ => "Baixa" };

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (!SetProperty(ref _isSelected, value)) return;
            owner.OnRowSelectionChanged(this);
        }
    }

    /// <summary>Altera sem notificar o total a cada linha; usado pela seleção em massa.</summary>
    public void SetSelectedSilently(bool value) => SetProperty(ref _isSelected, value, nameof(IsSelected));

    public ImageSource? Thumbnail
    {
        get
        {
            if (_requested) return _thumbnail;
            _requested = true;
            _thumbnail = Thumbnails.Request(File.Path, image =>
            {
                _thumbnail = image;
                OnPropertyChanged();
            });
            return _thumbnail;
        }
    }
}

public sealed record CategoryFilter(FileCategory? Category, string Label, int Count, long Bytes)
{
    public string Detail => $"{Format.Count(Count)}  ·  {Format.Bytes(Bytes)}";
}

public sealed partial class OldFilesViewModel : PageViewModel
{
    private List<FileRow> _all = [];
    private IReadOnlyList<string> _scannedRoots = [];
    private string _sort = "Size";
    private bool _descending = true;
    private bool _updatingFilters;

    public OldFilesViewModel(AppServices services, IUserInterface ui) : base(services, ui)
    {
        var settings = services.Settings.Current;
        // Primeira utilização: sugere as pastas pessoais comuns, mas nada é analisado sem o clique do usuário.
        foreach (var folder in services.Locations.PersonalFolders)
            Folders.Add(new(folder.Name, folder.Path, settings.AuthorizedFolders.Count == 0 ? folder.Name is "Downloads" or "Área de Trabalho" or "Vídeos" : settings.AuthorizedFolders.Contains(folder.Path, PathGuard.Comparer), SaveFolders));
        foreach (var custom in settings.AuthorizedFolders.Where(f => Folders.All(k => !PathGuard.Comparer.Equals(k.Path, f)))) Folders.Add(new(CustomName(custom), custom, true, SaveFolders));

        Periods = [new("30 dias", (0, 30)), new("60 dias", (0, 60)), new("90 dias", (0, 90)), new("5 meses", (5, 0)), new("180 dias", (0, 180)), new("365 dias", (0, 365)), new("Personalizado", (0, -1))];
        _period = Periods.FirstOrDefault(p => settings.InactivityDays > 0 ? p.Value.Days == settings.InactivityDays : p.Value.Months == settings.InactivityMonths) ?? Periods[^1];
        _customDays = Math.Max(1, settings.InactivityDays > 0 ? settings.InactivityDays : 150).ToString(Format.Culture);
        Sizes = [new("Qualquer tamanho", 0L), new("Acima de 10 MB", 10L << 20), new("Acima de 100 MB", 100L << 20), new("Acima de 1 GB", 1L << 30)];
        _minimumSize = Sizes[0];
        _extension = AllExtensions;
    }

    private static readonly Choice<string> AllExtensions = new("Todas as extensões", "");

    public ObservableCollection<FolderChoice> Folders { get; } = [];
    public IReadOnlyList<Choice<(int Months, int Days)>> Periods { get; }
    public IReadOnlyList<Choice<long>> Sizes { get; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsCustomPeriod))] private Choice<(int Months, int Days)> _period;
    [ObservableProperty] private string _customDays;
    [ObservableProperty] private Choice<long> _minimumSize;
    [ObservableProperty] private Choice<string> _extension;
    [ObservableProperty] private IReadOnlyList<Choice<string>> _extensions = [AllExtensions];
    [ObservableProperty] private string _search = "";
    [ObservableProperty] private IReadOnlyList<CategoryFilter> _categories = [];
    [ObservableProperty] private CategoryFilter? _category;
    [ObservableProperty] private IReadOnlyList<FileRow> _rows = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasFocused))] private FileRow? _focused;
    [ObservableProperty] private bool _hasResults;
    [ObservableProperty] private string _total = "—";
    [ObservableProperty] private string _totalDetail = "Ainda não analisado.";

    /// <summary>Categorias que mais ocupam espaço, para o resumo do Armazenamento.</summary>
    [ObservableProperty] private IReadOnlyList<CategoryFilter> _topCategories = [];
    [ObservableProperty] private string _scanSummary = "";
    [ObservableProperty] private string _protectedSummary = "";
    [ObservableProperty] private bool? _allVisibleSelected = false;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasSelection)), NotifyCanExecuteChangedFor(nameof(QuarantineCommand)), NotifyCanExecuteChangedFor(nameof(TransferCommand)), NotifyCanExecuteChangedFor(nameof(DeleteCommand)), NotifyCanExecuteChangedFor(nameof(IgnoreSelectedCommand))]
    private int _selectedCount;

    [ObservableProperty] private string _selectionText = "Nada selecionado";

    public bool HasSelection => SelectedCount > 0;
    public bool HasFocused => Focused is not null;
    public bool IsCustomPeriod => Period.Value.Days < 0;

    public string QuarantineHint
    {
        get
        {
            var root = Services.QuarantineRoot;
            var system = Path.GetPathRoot(Environment.SystemDirectory)!;
            return PathGuard.IsInside(root, system)
                ? $"A quarentena está em {system}, o mesmo disco do Windows: mover arquivos para lá não libera espaço. Escolha outra unidade em Configurações ou use Transferir."
                : $"Quarentena em {root}, por {Services.Settings.Current.QuarantineRetentionDays} dias. Tudo pode ser restaurado.";
        }
    }

    public override void OnShown() => OnPropertyChanged(nameof(QuarantineHint));

    partial void OnMinimumSizeChanged(Choice<long> value) => ApplyFilter();
    partial void OnExtensionChanged(Choice<string> value) => ApplyFilter();
    partial void OnSearchChanged(string value) => ApplyFilter();

    partial void OnCategoryChanged(CategoryFilter? value)
    {
        if (_updatingFilters) return;
        RebuildExtensions();
        ApplyFilter();
    }

    partial void OnAllVisibleSelectedChanged(bool? value)
    {
        if (value is not { } select || _updatingFilters) return;
        foreach (var row in Rows) row.SetSelectedSilently(select);
        RefreshSelection();
    }

    [RelayCommand]
    private void AddFolder()
    {
        if (Ui.PickFolder("Escolha uma pasta ou unidade para analisar") is not { } picked) return;
        var path = Services.Platform.ResolveFinalPath(picked) ?? picked;
        var verdict = Services.CreatePolicy().CheckDirectoryLocation(path);
        if (verdict.IsProtected)
        {
            Ui.Notify($"Esta pasta é protegida: {verdict.Detail.ToLower(Format.Culture)}.", NoticeKind.Warning);
            return;
        }

        if (Folders.FirstOrDefault(f => PathGuard.Comparer.Equals(f.Path, path)) is { } existing) existing.IsSelected = true;
        else Folders.Add(new(CustomName(path), path, true, SaveFolders));
        SaveFolders();
    }

    [RelayCommand]
    private Task Scan()
    {
        var roots = Folders.Where(f => f.IsSelected).Select(f => f.Path).ToList();
        if (roots.Count == 0)
        {
            Ui.Notify("Marque ao menos uma pasta para analisar.", NoticeKind.Warning);
            return Task.CompletedTask;
        }

        SaveFolders();
        return ScanAsync(roots, "");
    }

    /// <summary>Análise avulsa de uma pasta escolhida no Armazenamento. Não altera as pastas autorizadas.</summary>
    public Task ScanFolderAsync(string folder) => ScanAsync([folder], $"Somente em {folder}. ");

    public void ShowCategory(FileCategory? category)
    {
        (MinimumSize, Search) = (Sizes[0], "");
        Category = Categories.FirstOrDefault(c => c.Category == category) ?? Categories.FirstOrDefault();
    }

    /// <summary>Valida e guarda o período escolhido. Nulo quando o valor personalizado é inválido.</summary>
    public DateTime? ReadPeriod()
    {
        var custom = 0;
        if (IsCustomPeriod && (!int.TryParse(CustomDays, out custom) || custom is < 1 or > 36500))
        {
            Ui.Notify("Informe o período personalizado em dias, a partir de 1.", NoticeKind.Warning);
            return null;
        }

        var (months, days) = IsCustomPeriod ? (0, custom) : Period.Value;
        Services.Settings.Update(s => s with { InactivityMonths = months > 0 ? months : s.InactivityMonths, InactivityDays = days });
        return Services.Settings.Current.CutoffUtc(DateTime.UtcNow);
    }

    private Task ScanAsync(IReadOnlyList<string> roots, string scope) => RunAsync("Preparando a análise", async cancellation =>
    {
        if (ReadPeriod() is not { } cutoff) return;
        var reliable = WindowsLocations.IsLastAccessReliable();
        var recent = await RecentFiles.ReadAsync();
        using var progress = new UiProgress<ScanProgress>(ShowScan);
        var result = await new OldFileScanner(Services.CreatePolicy(), Services.Platform).ScanAsync(new OldFileScanOptions
        {
            Roots = roots, CutoffUtc = cutoff, LastAccessReliable = reliable, RecentUsage = recent,
        }, progress, Services.Guard.Gate, cancellation);

        _scannedRoots = roots;
        _all = [.. result.Candidates.Select(c => new FileRow(c, this))];
        HasResults = true;
        ScanSummary = $"{scope}{Format.Plural(_all.Count, "candidato", "candidatos")} entre {Format.Plural(result.FilesAnalyzed, "arquivo analisado", "arquivos analisados")} em {Format.Duration(result.Duration)}."
            + (result.UnreadableDirectories > 0 ? $" {Format.Plural(result.UnreadableDirectories, "pasta não pôde", "pastas não puderam")} ser lida(s)." : "")
            + (reliable ? "" : " O Windows não registra o último acesso neste computador; por isso a confiança é menor.");
        ProtectedSummary = result.ProtectedItems.Count == 0 ? "" : "Protegidos e fora da lista: " + string.Join(", ", result.ProtectedItems.OrderByDescending(p => p.Value).Select(p => $"{Label(p.Key)} ({Format.Count(p.Value)})")) + ".";
        RebuildCategories();
    });

    [RelayCommand]
    private void Sort(string column)
    {
        _descending = _sort == column ? !_descending : column is "Size" or "Inactivity";
        _sort = column;
        ApplyFilter();
    }

    public (string Column, bool Descending) CurrentSort => (_sort, _descending);

    [RelayCommand] private void Open(FileRow row) => _ = Shell.OpenFile(row.File.Path);
    [RelayCommand] private void ShowInFolder(FileRow row) => _ = Shell.ShowInFolder(row.File.Path);

    [RelayCommand]
    private void Protect(FileRow row)
    {
        Services.Exclusions.Add(row.File.Path, ExclusionKind.Protect);
        RemoveRows(r => r == row);
        Ui.Notify("Arquivo protegido. Ele não aparecerá mais nas análises.", NoticeKind.Success);
    }

    [RelayCommand]
    private void ProtectFolder(FileRow row)
    {
        var folder = row.File.Directory;
        Services.Exclusions.Add(folder, ExclusionKind.Protect);
        RemoveRows(r => PathGuard.IsInside(r.File.Path, folder));
        Ui.Notify($"Pasta protegida: {folder}", NoticeKind.Success);
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void IgnoreSelected()
    {
        var selected = _all.Where(r => r.IsSelected).ToHashSet();
        foreach (var row in selected) Services.Exclusions.Add(row.File.Path, ExclusionKind.Ignore);
        RemoveRows(selected.Contains);
        Ui.Notify($"{Format.Plural(selected.Count, "item será ignorado", "itens serão ignorados")} nas próximas análises.", NoticeKind.Success);
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task Quarantine()
    {
        var selected = _all.Where(r => r.IsSelected).ToList();
        var simulate = Services.Settings.Current.SimulationMode;
        if (!await Ui.ConfirmAsync(new(simulate ? "Simular envio para a quarentena" : "Mover para a quarentena", $"{Format.Plural(selected.Count, "item", "itens")}, {Format.Bytes(selected.Sum(r => r.File.Size))}.",
                Summarize(selected), simulate ? "Simular" : "Mover para a quarentena", Footnote: QuarantineHint))) return;
        await OperateAsync(simulate ? "Simulando" : "Movendo para a quarentena", "Movidos para a quarentena:", selected, (items, progress, cancellation) =>
            Services.Files.QuarantineAsync(items, Services.CreatePolicy(), _scannedRoots, Services.QuarantineRoot, Services.Settings.Current.QuarantineRetentionDays,
                Services.Settings.Current.QuarantineLimitGb * (1L << 30), simulate, progress, cancellation));
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task Transfer()
    {
        var selected = _all.Where(r => r.IsSelected && r.File.Category != FileCategory.EmptyFolder).ToList();
        var other = HardwareProbe.Volumes().Where(v => !v.IsSystem).MaxBy(v => v.Free);
        if (selected.Count == 0 || Ui.PickFolder("Escolha a pasta de destino, de preferência em outro disco", other?.Root) is not { } destination) return;
        var simulate = Services.Settings.Current.SimulationMode;
        var same = Services.Platform.AreOnSameVolume(selected[0].File.Path, destination);
        if (!await Ui.ConfirmAsync(new(simulate ? "Simular transferência" : "Transferir arquivos", $"{Format.Plural(selected.Count, "arquivo", "arquivos")}, {Format.Bytes(selected.Sum(r => r.File.Size))}, para {destination}.",
                Summarize(selected), simulate ? "Simular" : "Transferir",
                Footnote: (same ? "O destino está no mesmo disco: a transferência não libera espaço. " : "") + "Cada cópia é verificada antes de o original ser removido. A transferência pode ser desfeita em T9Recovery."))) return;
        await OperateAsync(simulate ? "Simulando" : "Transferindo", "Transferidos:", selected, (items, progress, cancellation) =>
            Services.Files.TransferAsync(items, Services.CreatePolicy(), _scannedRoots, destination, simulate, progress, cancellation));
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task Delete()
    {
        var selected = _all.Where(r => r.IsSelected).ToList();
        var simulate = Services.Settings.Current.SimulationMode;
        // A seleção vale também para o que um filtro esconde; antes de algo irreversível isso precisa ficar explícito.
        var visible = Rows.ToHashSet();
        var hidden = selected.Count(r => !visible.Contains(r));
        var warning = hidden == 0 ? "" : $" Atenção: {Format.Plural(hidden, "item selecionado não aparece", "itens selecionados não aparecem")} na lista por causa do filtro atual.";
        if (!await Ui.ConfirmAsync(new(simulate ? "Simular exclusão definitiva" : "Excluir definitivamente?",
                $"{Format.Plural(selected.Count, "item", "itens")}, {Format.Bytes(selected.Sum(r => r.File.Size))}.{warning}", Summarize(selected), simulate ? "Simular" : "Excluir definitivamente", Danger: true,
                Footnote: "Os arquivos serão apagados do computador, sem passar pela quarentena nem pela Lixeira. Não será possível recuperá-los, nem pelo T9Recovery."))) return;
        await OperateAsync(simulate ? "Simulando" : "Excluindo definitivamente", "Excluídos definitivamente:", selected, (items, progress, cancellation) =>
            Services.Files.DeleteAsync(items, Services.CreatePolicy(), _scannedRoots, simulate, progress, cancellation));
    }

    internal void OnRowSelectionChanged(FileRow row)
    {
        RefreshSelection();
        Focused = row;
    }

    private async Task OperateAsync(string text, string success, List<FileRow> selected, Func<IReadOnlyList<OperationItem>, IProgress<OperationProgress>, CancellationToken, Task<OperationReport>> operation)
    {
        OperationReport? report = null;
        await RunAsync(text, async cancellation =>
        {
            using var progress = new UiProgress<OperationProgress>(ShowOperation);
            report = await operation([.. selected.Select(r => new OperationItem(r.File.ToExpectation(), r.File.Category.Label()))], progress, cancellation);
        });
        if (report is null) return;
        if (!report.Simulated)
        {
            var gone = selected.Where(r => !Path.Exists(r.File.Path)).ToHashSet();
            RemoveRows(gone.Contains);
        }

        await ReportAsync(report, success);
    }

    private void SaveFolders() => Services.Settings.Update(s => s with { AuthorizedFolders = [.. Folders.Where(f => f.IsSelected).Select(f => f.Path)] });

    private void RemoveRows(Func<FileRow, bool> predicate)
    {
        _all.RemoveAll(r => predicate(r));
        if (Focused is not null && predicate(Focused)) Focused = null;
        RebuildCategories();
    }

    private void RebuildCategories()
    {
        var previous = Category?.Category;
        _updatingFilters = true;
        Categories = [new(null, "Todos", _all.Count, _all.Sum(r => r.File.Size)),
            .. _all.GroupBy(r => r.File.Category).Select(g => new CategoryFilter(g.Key, g.Key.Label(), g.Count(), g.Sum(r => r.File.Size))).OrderByDescending(c => c.Bytes)];
        Category = Categories.FirstOrDefault(c => c.Category == previous) ?? Categories[0];
        TopCategories = [.. Categories.Skip(1).Take(5)];
        Total = Format.Bytes(Categories[0].Bytes);
        TotalDetail = _all.Count == 0 ? "Nenhum arquivo sem uso no período escolhido."
            : $"{Format.Plural(_all.Count, "arquivo", "arquivos")} sem uso há {(IsCustomPeriod ? $"{CustomDays} dias" : Period.Label)} em {(_scannedRoots.Count == 1 ? _scannedRoots[0] : $"{_scannedRoots.Count} pastas")}.";
        _updatingFilters = false;
        RebuildExtensions();
        ApplyFilter();
    }

    private void RebuildExtensions()
    {
        var previous = Extension?.Value ?? "";
        _updatingFilters = true;
        Extensions = [AllExtensions, .. _all.Where(InCategory).Where(r => r.File.Extension.Length > 0).GroupBy(r => r.File.Extension).OrderByDescending(g => g.Count()).Take(60).Select(g => new Choice<string>($"{g.Key} ({Format.Count(g.Count())})", g.Key))];
        Extension = Extensions.FirstOrDefault(e => e.Value == previous) ?? AllExtensions;
        _updatingFilters = false;
    }

    private bool InCategory(FileRow row) => Category?.Category is null || row.File.Category == Category.Category;

    private void ApplyFilter()
    {
        if (_updatingFilters) return;
        var extension = Extension?.Value ?? "";
        var filtered = _all.Where(r => InCategory(r) && r.File.Size >= MinimumSize.Value && (extension.Length == 0 || r.File.Extension == extension)
            && (Search.Length == 0 || r.File.Path.Contains(Search, StringComparison.CurrentCultureIgnoreCase)));
        Rows = (_sort, _descending) switch
        {
            ("Name", false) => [.. filtered.OrderBy(r => r.File.Name, StringComparer.CurrentCultureIgnoreCase)],
            ("Name", true) => [.. filtered.OrderByDescending(r => r.File.Name, StringComparer.CurrentCultureIgnoreCase)],
            ("Created", false) => [.. filtered.OrderBy(r => r.File.CreatedUtc)],
            ("Created", true) => [.. filtered.OrderByDescending(r => r.File.CreatedUtc)],
            ("Modified", false) => [.. filtered.OrderBy(r => r.File.ModifiedUtc)],
            ("Modified", true) => [.. filtered.OrderByDescending(r => r.File.ModifiedUtc)],
            ("Inactivity", false) => [.. filtered.OrderByDescending(r => r.File.LastEvidenceUtc)],
            ("Inactivity", true) => [.. filtered.OrderBy(r => r.File.LastEvidenceUtc)],
            (_, false) => [.. filtered.OrderBy(r => r.File.Size)],
            _ => [.. filtered.OrderByDescending(r => r.File.Size)],
        };
        RefreshSelection();
    }

    private void RefreshSelection()
    {
        var selected = _all.Where(r => r.IsSelected).ToList();
        SelectedCount = selected.Count;
        SelectionText = selected.Count == 0 ? "Nada selecionado" : $"{Format.Plural(selected.Count, "item selecionado", "itens selecionados")}  ·  {Format.Bytes(selected.Sum(r => r.File.Size))}";
        var visible = Rows.Count(r => r.IsSelected);
        _updatingFilters = true;
        AllVisibleSelected = visible == 0 ? false : visible == Rows.Count ? true : null;
        _updatingFilters = false;
    }

    private static List<DialogLine> Summarize(List<FileRow> rows)
    {
        var lines = rows.GroupBy(r => r.CategoryLabel).OrderByDescending(g => g.Sum(r => r.File.Size)).Select(g => new DialogLine(g.Key, $"{Format.Count(g.Count())}  ·  {Format.Bytes(g.Sum(r => r.File.Size))}")).ToList();
        lines.AddRange(rows.OrderByDescending(r => r.File.Size).Take(5).Select(r => new DialogLine("Maior: " + r.File.Name, Format.Bytes(r.File.Size))));
        return lines;
    }

    private static string CustomName(string path) => Path.GetPathRoot(path) == path ? $"Unidade {path}" : Path.GetFileName(path);

    internal static string Label(ProtectionReason reason) => reason switch
    {
        ProtectionReason.System => "sistema", ProtectionReason.Application => "aplicativos", ProtectionReason.Game => "jogos", ProtectionReason.Project => "projetos",
        ProtectionReason.CreativeProject => "projetos de criação", ProtectionReason.Credential => "credenciais", ProtectionReason.Database => "bancos de dados",
        ProtectionReason.Configuration => "configurações", ProtectionReason.Fiscal => "fiscais e contratos", ProtectionReason.Backup => "backups", ProtectionReason.Cloud => "nuvem",
        ProtectionReason.Encrypted => "criptografados", ProtectionReason.Link => "links", ProtectionReason.UserProtected => "protegidos por você", ProtectionReason.UserIgnored => "ignorados por você",
        ProtectionReason.Quarantine => "quarentena", _ => "não verificáveis",
    };
}
