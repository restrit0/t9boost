using System.Diagnostics;
using System.IO;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using T9Boost.App.Services;
using T9Boost.Core.Common;
using T9Boost.Core.Files;
using T9Boost.Core.Persistence;
using T9Boost.Core.Updates;
using T9Boost.Windows;

namespace T9Boost.App.ViewModels;

public sealed record ExclusionRow(UserExclusion Exclusion)
{
    public string Kind => Exclusion.Kind == ExclusionKind.Protect ? "Protegido" : "Ignorado";
}

public sealed partial class SettingsViewModel(AppServices services, IUserInterface ui) : PageViewModel(services, ui)
{
    private AppSettings S => Services.Settings.Current;

    public OverlaySettingsViewModel Overlay { get; } = new(services, ui);

    public bool LightTheme { get => S.LightTheme; set => Set(s => s with { LightTheme = value }); }
    public bool MinimizeToTray { get => S.MinimizeToTray; set => Set(s => s with { MinimizeToTray = value }); }
    public bool SimulationMode { get => S.SimulationMode; set => Set(s => s with { SimulationMode = value }); }
    public bool IncludePreReleases { get => S.IncludePreReleases; set => Set(s => s with { IncludePreReleases = value }); }
    public string QuarantineRoot => Services.QuarantineRoot;

    public bool StartsWithWindows
    {
        get => Shell.StartsWithWindows;
        set
        {
            Shell.StartsWithWindows = value;
            OnPropertyChanged();
            Overlay.RefreshStartup();
        }
    }

    public IReadOnlyList<Choice<int>> Retentions { get; } = [new("7 dias", 7), new("15 dias", 15), new("30 dias", 30), new("60 dias", 60), new("90 dias", 90)];
    public Choice<int> Retention
    {
        get => Retentions.FirstOrDefault(r => r.Value == S.QuarantineRetentionDays) ?? Retentions[2];
        set => Set(s => s with { QuarantineRetentionDays = value.Value });
    }

    public IReadOnlyList<Choice<int>> Limits { get; } = [new("50 GB", 50), new("100 GB", 100), new("200 GB", 200), new("500 GB", 500), new("Sem limite", 0)];
    public Choice<int> Limit
    {
        get => Limits.FirstOrDefault(r => r.Value == S.QuarantineLimitGb) ?? Limits[2];
        set => Set(s => s with { QuarantineLimitGb = value.Value });
    }

    public IReadOnlyList<Choice<UpdateMode>> UpdateModes { get; } =
        [new("Verificar somente quando eu pedir", UpdateMode.Manual), new("Avisar quando houver versão nova", UpdateMode.Notify), new("Baixar automaticamente e avisar", UpdateMode.Download)];
    public Choice<UpdateMode> SelectedUpdateMode
    {
        get => UpdateModes.First(m => m.Value == S.UpdateMode);
        set => Set(s => s with { UpdateMode = value.Value });
    }

    public bool PurgeExpiredAutomatically
    {
        get => S.PurgeExpiredAutomatically;
        set => _ = ChangePurgeAsync(value);
    }

    [ObservableProperty] private IReadOnlyList<ExclusionRow> _exclusions = [];
    [ObservableProperty] private bool _hasExclusions;

    public override void OnShown()
    {
        OnPropertyChanged(string.Empty);
        LoadExclusions();
        Overlay.OnShown();
        Overlay.PropertyChanged += OnPanelOption;
    }

    public override void OnHidden()
    {
        Overlay.PropertyChanged -= OnPanelOption;
        Overlay.OnHidden();
    }

    /// <summary>Abrir o painel com o Windows liga também a inicialização do T9Boost, mostrada nesta mesma página.</summary>
    private void OnPanelOption(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(OverlaySettingsViewModel.OpenWithWindows)) OnPropertyChanged(nameof(StartsWithWindows));
    }

    [RelayCommand]
    private void ChooseQuarantine()
    {
        if (Ui.PickFolder("Escolha onde a quarentena ficará", Services.SuggestedQuarantine()) is not { } picked) return;
        TrySetQuarantine(Services, Ui, picked);
        OnPropertyChanged(nameof(QuarantineRoot));
    }

    /// <summary>Usa uma subpasta própria, nunca a pasta escolhida diretamente, e só salva depois de conseguir prepará-la.</summary>
    internal static bool TrySetQuarantine(AppServices services, IUserInterface ui, string picked)
    {
        const string folder = "T9Boost Quarentena";
        var root = Path.GetFileName(Path.TrimEndingDirectorySeparator(picked)) == folder || PathGuard.Comparer.Equals(picked, services.Paths.LocalQuarantine) ? picked : Path.Combine(picked, folder);
        try
        {
            if (PathGuard.IsInside(root, services.Locations.WindowsDirectory)) throw new IOException("A pasta do Windows não pode ser usada.");
            services.Files.PrepareQuarantine(root);
            services.Settings.Update(s => s with { QuarantineRoot = root });
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            LocalLog.Error("Preparação da quarentena.", e);
            ui.Notify($"Não foi possível usar esta pasta: {e.Message}", NoticeKind.Error);
            return false;
        }
    }

    [RelayCommand]
    private void AddProtected()
    {
        if (Ui.PickFolder("Escolha uma pasta para proteger") is not { } folder) return;
        Services.Exclusions.Add(folder, ExclusionKind.Protect);
        LoadExclusions();
    }

    [RelayCommand]
    private void RemoveExclusion(ExclusionRow row)
    {
        Services.Exclusions.Remove(row.Exclusion.Path);
        LoadExclusions();
    }

    [RelayCommand]
    private void OpenLogs()
    {
        Directory.CreateDirectory(Services.Paths.LogDirectory);
        _ = Shell.OpenFile(Services.Paths.LogDirectory);
    }

    private void LoadExclusions()
    {
        Exclusions = [.. Services.Exclusions.All().Select(e => new ExclusionRow(e))];
        HasExclusions = Exclusions.Count > 0;
    }

    private async Task ChangePurgeAsync(bool enable)
    {
        if (!enable || await Ui.ConfirmAsync(new("Excluir automaticamente ao fim do prazo?", $"Itens que completarem {S.QuarantineRetentionDays} dias na quarentena serão excluídos definitivamente quando o T9Boost abrir. Não será possível recuperá-los.",
                [], "Ativar exclusão automática", Danger: true, Footnote: "O T9Boost avisa cinco dias antes. Sem esta opção, nada é excluído sem o seu comando.")))
            Services.Settings.Update(s => s with { PurgeExpiredAutomatically = enable });
        OnPropertyChanged(nameof(PurgeExpiredAutomatically));
    }

    private void Set(Func<AppSettings, AppSettings> change, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        Services.Settings.Update(change);
        OnPropertyChanged(name);
    }
}

public sealed partial class UpdatesViewModel(AppServices services, IUserInterface ui) : PageViewModel(services, ui)
{
    [ObservableProperty] private string _status = "Ainda não verificado nesta sessão.";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasUpdate)), NotifyCanExecuteChangedFor(nameof(InstallCommand))] private ReleaseInfo? _available;
    [ObservableProperty] private IReadOnlyList<ReleaseInfo> _versions = [];

    public bool HasUpdate => Available is not null;
    public string Current { get; } = AppServices.Version.ToString();

    [RelayCommand]
    private Task Check() => RunAsync("Consultando o GitHub", async cancellation =>
    {
        Available = await Services.Updates.CheckAsync(Services.Settings.Current.IncludePreReleases, cancellation);
        Status = Available is null ? $"Você está na versão mais recente. Verificado em {Format.DateTime(DateTime.UtcNow)}." : $"Versão {Available.Version} disponível, publicada em {Format.Date(Available.PublishedUtc)}.";
    });

    [RelayCommand]
    private Task ListVersions() => RunAsync("Consultando o GitHub", async cancellation =>
        Versions = [.. (await Services.Updates.ListAsync(cancellation)).Where(r => r.Version != AppServices.Version)]);

    [RelayCommand(CanExecute = nameof(HasUpdate))] private Task Install() => InstallAsync(Available!);

    [RelayCommand] private Task InstallVersion(ReleaseInfo release) => InstallAsync(release);

    [RelayCommand]
    private void Skip()
    {
        Services.Settings.Update(s => s with { SkippedVersion = Available?.Version.ToString() });
        Ui.Notify("Esta versão não será mais anunciada.");
    }

    /// <summary>Verificação em segundo plano, conforme a configuração. Falhas de rede não incomodam o usuário.</summary>
    public async Task CheckQuietlyAsync(CancellationToken cancellation)
    {
        var settings = Services.Settings.Current;
        if (settings.UpdateMode == UpdateMode.Manual || Services.Guard.RunningGame is not null || IsBusy) return;
        try
        {
            var release = await Services.Updates.CheckAsync(settings.IncludePreReleases, cancellation);
            if (release is null || release.Version.ToString() == settings.SkippedVersion) return;
            if (settings.UpdateMode == UpdateMode.Download) (await Services.Updates.DownloadAsync(release, null, cancellation)).Dispose();
            Available = release;
            Status = $"Versão {release.Version} disponível, publicada em {Format.Date(release.PublishedUtc)}.";
            Ui.Notify($"T9Boost {release.Version} disponível em Atualizações.");
        }
        catch (Exception e) when (e is UpdateException or OperationCanceledException or IOException)
        {
            LocalLog.Info($"Verificação de atualização não concluída: {e.Message}");
        }
    }

    private async Task InstallAsync(ReleaseInfo release)
    {
        var older = release.Version.CompareTo(AppServices.Version) < 0;
        if (!await Ui.ConfirmAsync(new(older ? $"Voltar para a versão {release.Version}?" : $"Instalar a versão {release.Version}?", Services.Guard.RunningGame is { } game
                    ? $"{game} continua aberto. O T9Boost fecha, atualiza e volta na bandeja, sem abrir janela sobre o jogo. O painel e a medição de FPS param por alguns segundos."
                    : "O T9Boost será fechado, atualizado e aberto novamente. Configurações, histórico e quarentena são preservados.",
                [new("Versão instalada", Current), new("Nova versão", release.Version.ToString())], older ? "Voltar versão" : "Baixar e instalar",
                Footnote: "O instalador só é executado se a assinatura da publicação for válida. O Windows pedirá autorização de administrador."))) return;
        await RunAsync("Verificando a autenticidade", async cancellation =>
        {
            using var progress = new UiProgress<double>(p => (IsIndeterminate, Progress, ProgressText) = (false, p * 100, $"Baixando a versão {release.Version}: {Format.Percent(p * 100)}"));
            using var installer = await Services.Updates.DownloadAsync(release, progress, cancellation);
            IsIndeterminate = true;
            ProgressText = "Guardando a versão atual para o caso de precisar voltar";
            await KeepCurrentVersionAsync(cancellation);
            Services.Updates.TrimCache(AppServices.Version, release.Version);
            Services.UpdateMarker.Write(new(AppServices.Version.ToString(), release.Version.ToString()));
            // O T9Boost continua aberto até o instalador, já autorizado, pedir que ele feche. Assim, recusar o aviso do Windows não o encerra.
            var app = (App)Application.Current;
            try
            {
                app.IsUpdating = true;
                ProgressText = "Aguardando a sua autorização no aviso do Windows";
                using var process = Launch(installer, playing: Services.Guard.RunningGame is not null);
                await process.WaitForExitAsync(cancellation);
                throw new UpdateException("A atualização não foi instalada: a autorização do Windows não foi concedida ou o instalador não pôde continuar.");
            }
            catch
            {
                Services.UpdateMarker.Clear();
                throw;
            }
            finally
            {
                app.IsUpdating = false;
            }
        });
    }

    /// <summary>Sem o instalador da versão atual a atualização ainda é possível, mas a volta automática dependeria da internet.</summary>
    private async Task KeepCurrentVersionAsync(CancellationToken cancellation)
    {
        using var cached = Services.Updates.OpenCached(AppServices.Version, cancellation);
        if (cached is not null) return;
        try
        {
            if ((await Services.Updates.ListAsync(cancellation)).FirstOrDefault(r => r.Version == AppServices.Version) is { } own)
                (await Services.Updates.DownloadAsync(own, null, cancellation)).Dispose();
        }
        catch (UpdateException e)
        {
            LocalLog.Warn($"Versão atual não guardada para restauração: {e.Message}");
        }
    }

    /// <param name="playing">Com um jogo aberto, nem o instalador nem o T9Boost mostram janela.</param>
    /// <returns>O instalador em execução. Ele só termina depois da instalação, inclusive a parte com administrador.</returns>
    internal static Process Launch(VerifiedInstaller installer, bool playing = false)
    {
        try
        {
            return Process.Start(new ProcessStartInfo(installer.Path, $"{(playing ? "/VERYSILENT /T9JOGO=1" : "/SILENT")} /SUPPRESSMSGBOXES /NORESTART /T9UPDATE=1 /T9CONTA=\"{Environment.UserName}\"") { UseShellExecute = true }) ?? throw new UpdateException("O instalador não pôde ser iniciado.");
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            throw new UpdateException(e.NativeErrorCode == 1223 ? "A autorização de administrador não foi concedida. Nada foi alterado." : "O instalador não pôde ser iniciado.", e);
        }
    }
}

public sealed partial class AboutViewModel(AppServices services, IUserInterface ui) : PageViewModel(services, ui)
{
    public string VersionText { get; } = $"Versão {AppServices.Version}";
    public string DataDirectory => Services.Paths.DataDirectory;

    public IReadOnlyList<DialogLine> Components { get; } =
    [
        new(".NET e WPF", "Microsoft, licença MIT"), new("LibreHardwareMonitor", "MPL 2.0"), new("PresentMon", "Intel, licença MIT"), new("Windhawk e módulos", "GPL-3.0, baixados somente ao ativar o Windows Glass"), new("SQLite", "Domínio público"), new("SQLitePCLRaw", "Apache 2.0"), new("CommunityToolkit.Mvvm", "MIT"), new("Inno Setup", "Licença própria, uso livre"),
    ];

    public IReadOnlyList<DialogLine> Planned { get; } =
    [
        new("Versão 1.0", "Otimização do Windows com um clique, Game Boost para o CS2 e perfis de utilização"),
        new("Versão 2.0", "Benchmarks de FPS, drivers, aplicativos, inicialização, processos, serviços e agendamentos"),
        new("Versão 3.0", "Diagnóstico de BIOS, rede e latência, e utilitários de manutenção"),
    ];

    [RelayCommand] private void OpenRepository() => _ = Shell.OpenTool("https://github.com/restrit0/t9boost");
    [RelayCommand] private void OpenReleases() => _ = Shell.OpenTool("https://github.com/restrit0/t9boost/releases");
    [RelayCommand] private void OpenData() => _ = Shell.OpenFile(Services.Paths.DataDirectory);
}
