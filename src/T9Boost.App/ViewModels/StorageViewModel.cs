using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using T9Boost.App.Services;
using T9Boost.Core.Common;
using T9Boost.Core.Diagnostics;
using T9Boost.Core.Files;
using T9Boost.Core.Recovery;
using T9Boost.Windows;

namespace T9Boost.App.ViewModels;

public sealed record VolumeRow(VolumeInfo Volume)
{
    public string Name => $"{(Volume.Label.Length == 0 ? "Disco local" : Volume.Label)} ({Volume.Root.TrimEnd('\\')})";
    public string Detail => $"{Format.Bytes(Volume.Free)} livres de {Format.Bytes(Volume.Total)}";
    public double UsedPercent => 100 - Volume.FreePercent;
    public string Status => Volume.FreePercent < 5 ? "Bad" : Volume.FreePercent < 12 ? "Warn" : "Accent";
}

public sealed partial class LargeFileRow(LargeFile file, ProtectionVerdict verdict, Action changed) : ObservableObject
{
    [ObservableProperty] private bool _isSelected;
    public LargeFile File { get; } = file;
    public string Name => Path.GetFileName(File.Path);
    public string Size => Format.Bytes(File.Size);
    public string Modified => Format.Date(File.ModifiedUtc);
    public string CategoryLabel => FileKinds.Classify(File.Path).Label();
    public bool IsProtected => verdict.IsProtected;
    public bool CanSelect => !IsProtected;
    public string Protection => IsProtected ? $"Protegido: {verdict.Detail}" : "Pode ser movido ou excluído após confirmação";
    partial void OnIsSelectedChanged(bool value) => changed();
}

public sealed record UsageRow(string Name, string Detail, string Size, double Percent, string? Path = null);

public sealed partial class DuplicateRow(DuplicateFile file, DuplicateSet set) : ObservableObject
{
    [ObservableProperty] private bool _isSelected;
    public DuplicateFile File { get; } = file;
    public DuplicateSet Set { get; } = set;
    public string Dates => $"Criado em {Format.Date(File.CreatedUtc)}, modificado em {Format.Date(File.ModifiedUtc)}";

    partial void OnIsSelectedChanged(bool value)
    {
        // Pelo menos uma cópia de cada grupo sempre permanece.
        if (value && Set.Files.All(f => f.IsSelected)) IsSelected = false;
        Set.Changed();
    }
}

public sealed class DuplicateSet
{
    public DuplicateSet(DuplicateGroup group, Action changed)
    {
        (Group, Changed) = (group, changed);
        Files = [.. group.Files.OrderBy(f => f.CreatedUtc).Select(f => new DuplicateRow(f, this))];
    }

    public DuplicateGroup Group { get; }
    public Action Changed { get; }
    public IReadOnlyList<DuplicateRow> Files { get; }
    public string Title => Path.GetFileName(Files[0].File.Path);
    public string Detail => $"{Format.Count(Files.Count)} cópias idênticas de {Format.Bytes(Group.Size)}. Recuperável: {Format.Bytes(Group.RecoverableBytes)}";
}

public sealed partial class StorageViewModel : PageViewModel
{
    private StorageScanResult? _result;

    public StorageViewModel(AppServices services, IUserInterface ui, CleaningViewModel cleaning, OldFilesViewModel oldFiles) : base(services, ui)
    {
        (Cleaning, OldFiles) = (cleaning, oldFiles);
        // Uma limpeza ou exclusão muda o espaço livre mostrado no topo.
        cleaning.PropertyChanged += (_, e) => RefreshAfter(e.PropertyName, cleaning);
        oldFiles.PropertyChanged += (_, e) => RefreshAfter(e.PropertyName, oldFiles);
        void RefreshAfter(string? property, PageViewModel page)
        {
            if (property == nameof(IsBusy) && !page.IsBusy && !IsBusy) RefreshVolumes();
        }
    }

    public CleaningViewModel Cleaning { get; }
    public OldFilesViewModel OldFiles { get; }

    [ObservableProperty] private IReadOnlyList<VolumeRow> _volumes = [];
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(ScanCommand))] private VolumeRow? _selectedVolume;
    [ObservableProperty] private string _tab = "Free";
    [ObservableProperty] private bool _hasScan;
    [ObservableProperty] private string _scanSummary = "";
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(UpCommand)), NotifyPropertyChangedFor(nameof(NodePath))] private FolderNode? _node;
    [ObservableProperty] private IReadOnlyList<UsageRow> _folders = [];
    [ObservableProperty] private IReadOnlyList<LargeFileRow> _largeFiles = [];
    [ObservableProperty] private IReadOnlyList<UsageRow> _extensions = [];
    [ObservableProperty] private IReadOnlyList<UsageRow> _categories = [];
    [ObservableProperty] private IReadOnlyList<DuplicateSet> _duplicates = [];
    [ObservableProperty] private string _duplicateSummary = "";
    [ObservableProperty] private string _duplicateSelection = "Nada selecionado";
    [ObservableProperty] private string _largeSelection = "Nada selecionado";
    [ObservableProperty] private IReadOnlyList<double> _history = [];
    [ObservableProperty] private string _historyText = "";

    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(TransferLargeCommand)), NotifyCanExecuteChangedFor(nameof(QuarantineLargeCommand)), NotifyCanExecuteChangedFor(nameof(DeleteLargeCommand))] private bool _hasLargeSelection;
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(QuarantineDuplicatesCommand))] private bool _hasDuplicateSelection;

    public string NodePath => Node is null ? "" : $"{Node.FullPath}  ·  {Format.Bytes(Node.Size)}";

    public override void OnShown()
    {
        RefreshVolumes();
        Cleaning.OnShown();
    }

    private void RefreshVolumes()
    {
        var selected = SelectedVolume?.Volume.Root;
        Volumes = [.. HardwareProbe.Volumes().Select(v => new VolumeRow(v))];
        SelectedVolume = Volumes.FirstOrDefault(v => v.Volume.Root == selected) ?? Volumes.FirstOrDefault(v => v.Volume.IsSystem) ?? Volumes.FirstOrDefault();
    }

    partial void OnSelectedVolumeChanged(VolumeRow? value)
    {
        if (value is null) return;
        var points = Services.History.Storage(value.Volume.Root);
        History = [.. points.TakeLast(60).Select(p => 100.0 * (p.Total - p.Free) / Math.Max(1, p.Total))];
        HistoryText = points.Count < 2
            ? "O histórico começa hoje: um registro por dia de uso do T9Boost."
            : $"Desde {Format.Date(points[0].Day)}, o espaço livre mudou de {Format.Bytes(points[0].Free)} para {Format.Bytes(points[^1].Free)}.";
    }

    partial void OnNodeChanged(FolderNode? value) =>
        Folders = value is null ? [] : [.. value.Children.OrderByDescending(c => c.Size).Take(200).Select(c => new UsageRow(c.Name, Format.Plural(c.FileCount, "arquivo", "arquivos"), Format.Bytes(c.Size), Percent(c.Size, value.Size), c.FullPath))];

    [RelayCommand] private void ShowTab(string tab) => Tab = tab;
    [RelayCommand] private void ChooseCleaning() => Ui.Navigate("Cleaning");
    [RelayCommand] private void OpenInstalledApps() => _ = Shell.OpenTool("ms-settings:appsfeatures");

    /// <summary>Abre Arquivos antigos na categoria escolhida, onde ficam a seleção, a quarentena e a exclusão.</summary>
    [RelayCommand]
    private void ReviewUnused(CategoryFilter? category)
    {
        if (OldFiles.HasResults) OldFiles.ShowCategory(category?.Category);
        Ui.Navigate("OldFiles");
    }

    /// <summary>Procura arquivos sem uso em uma pasta do mapa e leva à lista para decidir o que fazer.</summary>
    [RelayCommand]
    private async Task FindUnused(string folder)
    {
        if (OldFiles.IsBusy)
        {
            Ui.Notify("Aguarde o fim da análise de arquivos antigos.", NoticeKind.Warning);
            return;
        }

        var verdict = await Task.Run(() => Services.CreatePolicy().BeginRevalidation().Check(folder));
        if (verdict.IsProtected)
        {
            await Ui.ConfirmAsync(new("Pasta protegida", $"{folder}\n{verdict.Detail}. O T9Boost não remove arquivos daqui, para não estragar o Windows, um programa ou um projeto.", [], "Entendi",
                Footnote: "Para programas e jogos que você não usa, desinstale em Liberar espaço > Ver programas instalados. Temporários são tratados em Limpeza.", Cancel: null));
            return;
        }

        Ui.Navigate("OldFiles");
        await OldFiles.ScanFolderAsync(folder);
    }

    private bool CanScan => SelectedVolume is not null;

    [RelayCommand(CanExecute = nameof(CanScan))]
    private Task Scan() => RunAsync("Preparando a análise", async cancellation =>
    {
        var volume = SelectedVolume!.Volume;
        using var progress = new UiProgress<ScanProgress>(ShowScan);
        _result = await new StorageScanner(Services.Platform, Services.Locations).ScanAsync(volume.Root, progress, Services.Guard.Gate, cancellation);
        var check = Services.CreatePolicy().BeginRevalidation();
        Node = _result.Root;
        LargeFiles = [.. await Task.Run(() => _result.LargestFiles.Select(f => new LargeFileRow(f, check.Check(f.Path), RefreshLarge)).ToList(), cancellation)];
        Extensions = [.. _result.Extensions.Take(100).Select(e => new UsageRow(e.Extension.Length == 0 ? "sem extensão" : e.Extension, $"{e.Category.Label()}  ·  {Format.Plural(e.Files, "arquivo", "arquivos")}", Format.Bytes(e.Size), Percent(e.Size, _result.Root.Size)))];
        Categories = [.. _result.Categories.Select(c => new UsageRow(c.Category.Label(), Format.Plural(c.Files, "arquivo", "arquivos"), Format.Bytes(c.Size), Percent(c.Size, _result.Root.Size)))];
        ScanSummary = $"{Format.Plural(_result.Root.FileCount, "arquivo", "arquivos")}, {Format.Bytes(_result.Root.Size)} em {Format.Duration(_result.Duration)}."
            + (_result.UnreadableDirectories > 0 ? $" {Format.Plural(_result.UnreadableDirectories, "pasta exige", "pastas exigem")} permissões que o T9Boost não solicita; o tamanho delas não aparece aqui." : "")
            + (_result.HardLinkedBytesIgnored > 0 ? $" {Format.Bytes(_result.HardLinkedBytesIgnored)} em hard links não foram contados duas vezes." : "");
        HasScan = true;
        RefreshLarge();
        // A análise do disco já entrega o que pode ser liberado, sem exigir outro clique. Uma seleção em andamento não é descartada.
        if (!Cleaning.IsBusy) _ = Cleaning.AnalyzeCommand.ExecuteAsync(null);
        if (!OldFiles.HasSelection && !OldFiles.IsBusy && OldFiles.Folders.Any(f => f.IsSelected)) _ = OldFiles.ScanCommand.ExecuteAsync(null);
    });

    [RelayCommand]
    private void OpenNode(FolderNode? node)
    {
        if (node is { Children.Count: > 0 }) Node = node;
    }

    private bool CanGoUp => Node?.Parent is not null;
    [RelayCommand(CanExecute = nameof(CanGoUp))] private void Up() => Node = Node?.Parent ?? Node;

    [RelayCommand]
    private void OpenFolder(UsageRow row) => OpenNode(Node?.Children.FirstOrDefault(c => c.Name == row.Name));

    [RelayCommand] private void ShowInFolder(string path) => _ = Shell.ShowInFolder(path);

    [RelayCommand(CanExecute = nameof(HasLargeSelection))]
    private async Task TransferLarge()
    {
        var selected = LargeFiles.Where(f => f.IsSelected).ToList();
        var other = Volumes.Where(v => v.Volume.Root != SelectedVolume!.Volume.Root).MaxBy(v => v.Volume.Free);
        if (Ui.PickFolder("Escolha a pasta de destino, de preferência em outro disco", other?.Volume.Root) is not { } destination) return;
        var simulate = Services.Settings.Current.SimulationMode;
        if (!await Ui.ConfirmAsync(new(simulate ? "Simular transferência" : "Transferir arquivos", $"{Format.Plural(selected.Count, "arquivo", "arquivos")}, {Format.Bytes(selected.Sum(f => f.File.Size))}, para {destination}.",
                [.. selected.Take(12).Select(f => new DialogLine(f.Name, f.Size))], simulate ? "Simular" : "Transferir",
                Footnote: "Cada cópia é verificada antes de o original ser removido. Aplicativos que apontam para o caminho antigo não encontrarão o arquivo; a transferência pode ser desfeita em T9Recovery."))) return;
        await OperateLargeAsync(simulate ? "Simulando" : "Transferindo", "Transferidos:", selected, (items, roots, progress, cancellation) =>
            Services.Files.TransferAsync(items, Services.CreatePolicy(), roots, destination, simulate, progress, cancellation));
    }

    [RelayCommand(CanExecute = nameof(HasLargeSelection))]
    private async Task QuarantineLarge()
    {
        var selected = LargeFiles.Where(f => f.IsSelected).ToList();
        var settings = Services.Settings.Current;
        var simulate = settings.SimulationMode;
        if (!await Ui.ConfirmAsync(new(simulate ? "Simular envio para a quarentena" : "Mover para a quarentena", $"{Format.Plural(selected.Count, "arquivo", "arquivos")}, {Format.Bytes(selected.Sum(f => f.File.Size))}.",
                [.. selected.Take(12).Select(f => new DialogLine(f.Name, f.Size))], simulate ? "Simular" : "Mover para a quarentena", Footnote: OldFiles.QuarantineHint))) return;
        await OperateLargeAsync(simulate ? "Simulando" : "Movendo para a quarentena", "Movidos para a quarentena:", selected, (items, roots, progress, cancellation) =>
            Services.Files.QuarantineAsync(items, Services.CreatePolicy(), roots, Services.QuarantineRoot, settings.QuarantineRetentionDays, settings.QuarantineLimitGb * (1L << 30), simulate, progress, cancellation));
    }

    [RelayCommand(CanExecute = nameof(HasLargeSelection))]
    private async Task DeleteLarge()
    {
        var selected = LargeFiles.Where(f => f.IsSelected).ToList();
        var simulate = Services.Settings.Current.SimulationMode;
        if (!await Ui.ConfirmAsync(new(simulate ? "Simular exclusão definitiva" : "Excluir definitivamente?", $"{Format.Plural(selected.Count, "arquivo", "arquivos")}, {Format.Bytes(selected.Sum(f => f.File.Size))}.",
                [.. selected.Take(12).Select(f => new DialogLine(f.Name, f.Size))], simulate ? "Simular" : "Excluir definitivamente", Danger: true,
                Footnote: "Esta lista mostra os maiores arquivos, inclusive os que você usa. Eles serão apagados sem passar pela quarentena nem pela Lixeira e não poderão ser recuperados."))) return;
        await OperateLargeAsync(simulate ? "Simulando" : "Excluindo definitivamente", "Excluídos definitivamente:", selected, (items, roots, progress, cancellation) =>
            Services.Files.DeleteAsync(items, Services.CreatePolicy(), roots, simulate, progress, cancellation));
    }

    private async Task OperateLargeAsync(string text, string success, List<LargeFileRow> selected,
        Func<IReadOnlyList<OperationItem>, IReadOnlyList<string>, IProgress<OperationProgress>, CancellationToken, Task<OperationReport>> operation)
    {
        OperationReport? report = null;
        await RunAsync(text, async cancellation =>
        {
            using var progress = new UiProgress<OperationProgress>(ShowOperation);
            report = await operation([.. selected.Select(f => new OperationItem(new(f.File.Path, f.File.Size, f.File.ModifiedUtc), f.CategoryLabel))], [_result!.Root.FullPath], progress, cancellation);
        });
        if (report is null) return;
        if (!report.Simulated) LargeFiles = [.. LargeFiles.Where(f => File.Exists(f.File.Path))];
        RefreshLarge();
        RefreshVolumes();
        await ReportAsync(report, success);
    }

    [RelayCommand]
    private Task FindDuplicates() => RunAsync("Procurando arquivos idênticos", async cancellation =>
    {
        var roots = Services.AuthorizedFolders;
        if (roots.Count == 0)
        {
            Ui.Notify("Escolha primeiro as pastas autorizadas em Arquivos antigos.", NoticeKind.Warning);
            return;
        }

        using var progress = new UiProgress<ScanProgress>(ShowScan);
        var result = await new DuplicateFinder(Services.CreatePolicy(), Services.Platform).FindAsync(roots, 1 << 20, progress, Services.Guard.Gate, cancellation);
        Duplicates = [.. result.Groups.OrderByDescending(g => g.RecoverableBytes).Select(g => new DuplicateSet(g, RefreshDuplicates))];
        DuplicateSummary = $"{Format.Plural(Duplicates.Count, "grupo", "grupos")} de arquivos idênticos nas pastas autorizadas, {Format.Bytes(result.RecoverableBytes)} em cópias repetidas. Comparação por conteúdo (SHA-256), a partir de 1 MB."
            + (result.HardLinksIgnored > 0 ? $" {Format.Plural(result.HardLinksIgnored, "hard link foi ignorado", "hard links foram ignorados")} por não ocupar espaço extra." : "");
        RefreshDuplicates();
    });

    /// <summary>Marca as cópias mais novas e mantém a mais antiga de cada grupo, que costuma ser a original.</summary>
    [RelayCommand]
    private void SelectCopies()
    {
        foreach (var set in Duplicates)
        {
            set.Files[0].IsSelected = false;
            foreach (var copy in set.Files.Skip(1)) copy.IsSelected = true;
        }
    }

    [RelayCommand]
    private void ClearCopies()
    {
        foreach (var file in Duplicates.SelectMany(s => s.Files)) file.IsSelected = false;
    }

    [RelayCommand(CanExecute = nameof(HasDuplicateSelection))]
    private async Task QuarantineDuplicates()
    {
        var selected = Duplicates.SelectMany(s => s.Files).Where(f => f.IsSelected).ToList();
        var settings = Services.Settings.Current;
        var simulate = settings.SimulationMode;
        if (!await Ui.ConfirmAsync(new(simulate ? "Simular envio para a quarentena" : "Mover cópias para a quarentena", $"{Format.Plural(selected.Count, "cópia", "cópias")}, {Format.Bytes(selected.Sum(f => f.File.Size))}. Uma cópia de cada arquivo permanece no lugar.",
                [.. selected.GroupBy(f => Path.GetDirectoryName(f.File.Path)!).OrderByDescending(g => g.Count()).Take(10).Select(g => new DialogLine(g.Key, Format.Plural(g.Count(), "cópia", "cópias")))], simulate ? "Simular" : "Mover para a quarentena",
                Footnote: $"Quarentena em {Services.QuarantineRoot}, por {settings.QuarantineRetentionDays} dias."))) return;
        OperationReport? report = null;
        await RunAsync(simulate ? "Simulando" : "Movendo para a quarentena", async cancellation =>
        {
            using var progress = new UiProgress<OperationProgress>(ShowOperation);
            report = await Services.Files.QuarantineAsync([.. selected.Select(f => new OperationItem(f.File.ToExpectation(), "Duplicata"))], Services.CreatePolicy(), Services.AuthorizedFolders,
                Services.QuarantineRoot, settings.QuarantineRetentionDays, settings.QuarantineLimitGb * (1L << 30), simulate, progress, cancellation);
        });
        if (report is null) return;
        if (!simulate)
            Duplicates = [.. Duplicates.Select(s => s.Group with { Files = [.. s.Group.Files.Where(f => File.Exists(f.Path))] }).Where(g => g.Files.Count > 1).Select(g => new DuplicateSet(g, RefreshDuplicates))];
        RefreshDuplicates();
        await ReportAsync(report, "Movidas para a quarentena:");
    }

    private void RefreshLarge()
    {
        var selected = LargeFiles.Where(f => f.IsSelected).ToList();
        HasLargeSelection = selected.Count > 0;
        LargeSelection = selected.Count == 0 ? "Nada selecionado" : $"{Format.Plural(selected.Count, "arquivo selecionado", "arquivos selecionados")}  ·  {Format.Bytes(selected.Sum(f => f.File.Size))}";
    }

    private void RefreshDuplicates()
    {
        var selected = Duplicates.SelectMany(s => s.Files).Where(f => f.IsSelected).ToList();
        HasDuplicateSelection = selected.Count > 0;
        DuplicateSelection = selected.Count == 0 ? "Nada selecionado" : $"{Format.Plural(selected.Count, "cópia selecionada", "cópias selecionadas")}  ·  {Format.Bytes(selected.Sum(f => f.File.Size))}";
    }

    private static double Percent(long part, long total) => total <= 0 ? 0 : 100.0 * part / total;
}
