using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using T9Boost.App.Services;
using T9Boost.Core.Common;
using T9Boost.Core.Files;

namespace T9Boost.App.ViewModels;

public sealed partial class NavItem(string key, string title, string glyph, Func<PageViewModel> create) : ObservableObject
{
    private PageViewModel? _page;
    [ObservableProperty] private bool _isSelected;
    public string Key { get; } = key;
    public string Title { get; } = title;
    public string Glyph { get; } = glyph;
    public PageViewModel Page => _page ??= create();
    public bool IsBusy => _page?.IsBusy == true;
}

public sealed record NavGroup(string Title, IReadOnlyList<NavItem> Items);

public sealed partial class OnboardingViewModel : ObservableObject
{
    private readonly AppServices _services;
    private readonly IUserInterface _ui;
    private readonly Action _finished;

    public OnboardingViewModel(AppServices services, IUserInterface ui, Action finished)
    {
        (_services, _ui, _finished) = (services, ui, finished);
        Folders = [.. services.Locations.PersonalFolders.Select(f => new FolderChoice(f.Name, f.Path, f.Name is "Downloads" or "Área de Trabalho" or "Vídeos", () => { }))];
        _quarantine = services.SuggestedQuarantine();
    }

    public IReadOnlyList<FolderChoice> Folders { get; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(QuarantineNote))] private string _quarantine;

    public string QuarantineNote => PathGuard.IsInside(Quarantine, Path.GetPathRoot(Environment.SystemDirectory)!)
        ? "Esta pasta fica no disco do Windows. Mover arquivos para a quarentena não libera espaço nele até a exclusão definitiva."
        : "Fica em outro disco: mover arquivos para a quarentena libera espaço no disco do Windows na hora.";

    [RelayCommand]
    private void ChooseQuarantine()
    {
        if (_ui.PickFolder("Escolha onde a quarentena ficará", Quarantine) is { } picked) Quarantine = picked;
    }

    [RelayCommand]
    private void Finish()
    {
        if (!SettingsViewModel.TrySetQuarantine(_services, _ui, Quarantine)) return;
        _services.Settings.Update(s => s with { OnboardingCompleted = true, AuthorizedFolders = [.. Folders.Where(f => f.IsSelected).Select(f => f.Path)] });
        _finished();
    }
}

public sealed partial class MainViewModel : ObservableObject, IUserInterface
{
    private readonly AppServices _services;
    private readonly DispatcherTimer _noticeTimer = new() { Interval = TimeSpan.FromSeconds(6) };
    private TaskCompletionSource<bool>? _answer;
    private NavItem _selected;

    public MainViewModel(AppServices services)
    {
        _services = services;
        var diagnostics = new DiagnosticsViewModel(services, this);
        Groups =
        [
            new("APLICATIVO", [new("Home", "Início", "\uE80F", () => new HomeViewModel(services, this, diagnostics, () => (AnalysisViewModel)PageOf("Analysis"))),
                new("Analysis", "Análise do PC", "\uE773", () => new AnalysisViewModel(services, this, diagnostics, (OldFilesViewModel)PageOf("OldFiles"))), new("Diagnostics", "Diagnóstico do PC", "\uE9D9", () => diagnostics)]),
            new("OTIMIZAÇÕES",
            [
                new("Cleaning", "Limpeza", "\uEA99", () => new CleaningViewModel(services, this)), new("OldFiles", "Arquivos antigos", "\uE81C", () => new OldFilesViewModel(services, this)),
                new("Storage", "Armazenamento", "\uEDA2", () => new StorageViewModel(services, this, (CleaningViewModel)PageOf("Cleaning"), (OldFilesViewModel)PageOf("OldFiles"))), new("Memory", "Memória RAM", "\uE964", () => new MemoryViewModel(services, this)),
                new("Performance", "Desempenho", "\uEC4A", () => new PerformanceViewModel(services, this)), new("CpuBoost", "CPU Boost", "\uE945", () => new CpuBoostViewModel(services, this)),
                new("GpuBoost", "GPU Boost", "\uE9E9", () => new GpuBoostViewModel(services, this)), new("Cs2Boost", "CS2 Boost", "\uE7FC", () => new Cs2BoostViewModel(services, this)),
                new("Hardware", "Hardware", "\uE950", () => new HardwareViewModel(services, this)),
            ]),
            new("PERSONALIZAÇÃO", [new("Glass", "Aparência", "\uE771", () => new PersonalizationViewModel(services, this))]),
            new("SEGURANÇA",
            [
                new("Quarantine", "Quarentena", "\uE7B8", () => new QuarantineViewModel(services, this)), new("Recovery", "T9Recovery", "\uE7A7", () => new RecoveryViewModel(services, this)),
                new("History", "Histórico", "\uE8A1", () => new HistoryViewModel(services, this)),
            ]),
            new("SISTEMA",
            [
                new("Settings", "Configurações", "\uE713", () => new SettingsViewModel(services, this)), new("Updates", "Atualizações", "\uE895", () => new UpdatesViewModel(services, this)),
                new("About", "Sobre", "\uE946", () => new AboutViewModel(services, this)),
            ]),
        ];
        Items = [.. Groups.SelectMany(g => g.Items)];
        _selected = Items[0];
        _selected.IsSelected = true;
        _page = _selected.Page;
        _isSidebarCollapsed = services.Settings.Current.SidebarCollapsed;
        _isSimulating = services.Settings.Current.SimulationMode;
        services.Settings.Changed += s => IsSimulating = s.SimulationMode;
        var dispatcher = Dispatcher.CurrentDispatcher;
        services.Guard.Changed += game => dispatcher.BeginInvoke(() => RunningGame = game);
        services.Glass.Announced += (message, kind) => dispatcher.BeginInvoke(() => Notify(message, kind));
        _runningGame = services.Guard.RunningGame;
        _noticeTimer.Tick += (_, _) => DismissNotice();
        if (!services.Settings.Current.OnboardingCompleted) _onboarding = new OnboardingViewModel(services, this, () => Onboarding = null);
    }

    public IReadOnlyList<NavGroup> Groups { get; }
    public IReadOnlyList<NavItem> Items { get; }

    /// <summary>A página é criada no primeiro uso, depois da primeira configuração, e é sempre a mesma instância do menu.</summary>
    private PageViewModel PageOf(string key) => Items.First(i => i.Key == key).Page;

    [ObservableProperty] private PageViewModel _page;
    [ObservableProperty] private bool _isSidebarCollapsed;
    [ObservableProperty] private bool _isSimulating;
    [ObservableProperty] private string? _runningGame;
    [ObservableProperty] private DialogRequest? _dialog;
    [ObservableProperty] private string? _notice;
    [ObservableProperty] private string _noticeStatus = "Accent";
    [ObservableProperty] private OnboardingViewModel? _onboarding;

    /// <summary>Com a janela oculta, avisos vão para a bandeja do sistema.</summary>
    public Func<string, bool>? NotifyOutside { get; set; }

    public bool IsAnyBusy => Items.Any(i => i.IsBusy);
    public UpdatesViewModel Updates => (UpdatesViewModel)Items.First(i => i.Key == "Updates").Page;

    /// <summary>Texto exibido enquanto uma operação interrompida é resolvida; até lá nada mais pode ser iniciado.</summary>
    [ObservableProperty] private string? _recovering;

    public void Start() => Page.OnShown();
    public void Stop() => Page.OnHidden();

    [RelayCommand]
    private void Select(NavItem item)
    {
        if (item == _selected) return;
        _selected.IsSelected = false;
        Page.OnHidden();
        _selected = item;
        item.IsSelected = true;
        Page = item.Page;
        Page.OnShown();
    }

    [RelayCommand]
    private void ToggleSidebar()
    {
        IsSidebarCollapsed = !IsSidebarCollapsed;
        _services.Settings.Update(s => s with { SidebarCollapsed = IsSidebarCollapsed });
    }

    /// <summary>Em janelas estreitas o menu se recolhe para dar espaço ao conteúdo, sem mudar a preferência salva.</summary>
    public void AdaptSidebar(bool narrow) => IsSidebarCollapsed = narrow || _services.Settings.Current.SidebarCollapsed;

    [RelayCommand] private void StopSimulation() => _services.Settings.Update(s => s with { SimulationMode = false });
    [RelayCommand] private void Answer(string confirmed) => _answer?.TrySetResult(confirmed == "true");

    [RelayCommand]
    private void DismissNotice()
    {
        _noticeTimer.Stop();
        Notice = null;
    }

    public void Navigate(string page)
    {
        if (Items.FirstOrDefault(i => i.Key == page) is { } item) Select(item);
        else LocalLog.Warn($"Página desconhecida: {page}");
    }

    public async Task<bool> ConfirmAsync(DialogRequest request)
    {
        while (_answer is { } previous) await previous.Task;
        _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Dialog = request;
        try
        {
            return await _answer.Task;
        }
        finally
        {
            Dialog = null;
            _answer = null;
        }
    }

    public void Notify(string message, NoticeKind kind = NoticeKind.Information)
    {
        if (NotifyOutside?.Invoke(message) == true) return;
        NoticeStatus = kind switch { NoticeKind.Success => "Good", NoticeKind.Warning => "Warn", NoticeKind.Error => "Bad", _ => "Accent" };
        Notice = message;
        _noticeTimer.Stop();
        _noticeTimer.Start();
    }

    public string? PickExecutable(string title) => PickOpenFile(title, "Programas (*.exe)|*.exe");

    public string? PickOpenFile(string title, string filter)
    {
        var dialog = new OpenFileDialog { Title = title, Filter = filter, CheckFileExists = true };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public IReadOnlyList<string> PickOpenFiles(string title, string filter)
    {
        var dialog = new OpenFileDialog { Title = title, Filter = filter, CheckFileExists = true, Multiselect = true };
        return dialog.ShowDialog() == true ? dialog.FileNames : [];
    }

    public string? PickFolder(string title, string? initial = null)
    {
        var dialog = new OpenFolderDialog { Title = title };
        while (initial is not null && !Directory.Exists(initial)) initial = Path.GetDirectoryName(initial);
        if (initial is not null) dialog.InitialDirectory = initial;
        return dialog.ShowDialog() == true ? dialog.FolderName : null;
    }

    public string? PickSaveFile(string title, string fileName, string filter)
    {
        var dialog = new SaveFileDialog { Title = title, FileName = fileName, Filter = filter, InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }
}
