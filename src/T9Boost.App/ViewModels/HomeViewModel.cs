using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using T9Boost.App.Services;
using T9Boost.Core.Common;
using T9Boost.Core.Diagnostics;
using T9Boost.Core.Games;
using T9Boost.Core.Recovery;

namespace T9Boost.App.ViewModels;

public sealed partial class LiveTile(string title, string glyph) : ObservableObject
{
    [ObservableProperty] private string _value = "—";
    [ObservableProperty] private string _detail = "Aguardando leitura";
    [ObservableProperty] private double _percent;
    [ObservableProperty] private IReadOnlyList<double> _history = [];

    public string Title { get; } = title;
    public string Glyph { get; } = glyph;

    public void Set(double? percent, string detail, IEnumerable<double?>? history)
    {
        Percent = percent ?? 0;
        Value = percent is null ? "Não disponível" : Format.Percent(percent.Value);
        Detail = detail;
        if (history is not null) History = [.. history.OfType<double>()];
    }
}

public sealed partial class HomeViewModel(AppServices services, IUserInterface ui, DiagnosticsViewModel diagnostics, Func<AnalysisViewModel> analysis) : PageViewModel(services, ui)
{
    private bool _loaded;

    public DiagnosticsViewModel Diagnostics { get; } = diagnostics;
    public LiveTile Cpu { get; } = new("Processador", "\uE950");
    public LiveTile Gpu { get; } = new("Placa de vídeo", "\uE7F4");
    public LiveTile Memory { get; } = new("Memória RAM", "\uE964");
    public LiveTile Disk { get; } = new("Disco do Windows", "\uEDA2");

    [ObservableProperty] private string _greeting = "";
    [ObservableProperty] private IReadOnlyList<DialogLine> _specifications = [];
    [ObservableProperty] private string _lastCleaning = "Nenhuma";
    [ObservableProperty] private string _recovered = Format.Bytes(0);
    [ObservableProperty] private string _quarantined = "Vazia";
    [ObservableProperty] private IReadOnlyList<InstalledGame> _games = [];
    [ObservableProperty] private string _gamesSummary = "Procurando jogos...";
    [ObservableProperty] private bool _needsSetup;

    public ObservableCollection<HistoryRow> Recent { get; } = [];
    public string UserName { get; } = Environment.UserName;
    public string VersionText { get; } = $"Versão {AppServices.Version}";

    public override void OnShown()
    {
        var hour = DateTime.Now.Hour;
        Greeting = $"{(hour is >= 5 and < 12 ? "Bom dia" : hour is >= 12 and < 18 ? "Boa tarde" : "Boa noite")}, {UserName}";
        NeedsSetup = Services.Settings.Current.AuthorizedFolders.Count == 0;
        RefreshActivity();
        RefreshDisk();
        Services.Feed.Subscribe(OnSample);
        Services.Journal.Changed += OnJournalChanged;
        if (_loaded) return;
        _loaded = true;
        _ = LoadAsync();
    }

    public override void OnHidden()
    {
        Services.Feed.Unsubscribe(OnSample);
        Services.Journal.Changed -= OnJournalChanged;
    }

    /// <summary>Um clique basta: abre a central já analisando tudo.</summary>
    [RelayCommand]
    private void Analyze()
    {
        Ui.Navigate("Analysis");
        _ = analysis().Complete();
    }

    [RelayCommand] private void Clean() => Ui.Navigate("Cleaning");
    [RelayCommand] private void Diagnose() => Ui.Navigate("Diagnostics");
    [RelayCommand] private void TogglePanel() => Services.Overlay.Toggle();
    [RelayCommand] private void OpenHistory() => Ui.Navigate("History");

    private async Task LoadAsync()
    {
        try
        {
            // Também alimenta o diagnóstico: a primeira nota aparece sem que o usuário precise pedir.
            await Diagnostics.RunQuickAsync();
            if (Diagnostics.Hardware is { } hardware) Specifications = Describe(hardware);
            Games = await Services.DetectGamesAsync();
            GamesSummary = Games.Count == 0 ? "Nenhum jogo da Steam ou Epic Games foi encontrado." : Format.Plural(Games.Count, "jogo detectado", "jogos detectados");
        }
        catch (Exception e)
        {
            LocalLog.Error("Carregamento da tela inicial.", e);
            GamesSummary = "Não foi possível verificar os jogos instalados.";
        }
    }

    private void OnJournalChanged() => System.Windows.Application.Current.Dispatcher.BeginInvoke(() =>
    {
        RefreshActivity();
        RefreshDisk();
    });

    private void RefreshActivity()
    {
        var sessions = Services.Journal.Sessions();
        var cleaning = sessions.FirstOrDefault(s => s is { Kind: OperationKind.Clean, Simulated: false, Completed: > 0 });
        LastCleaning = cleaning is null ? "Nenhuma" : Format.DateTime(cleaning.FinishedUtc);
        Recovered = Format.Bytes(sessions.Where(s => s is { Simulated: false, Kind: not OperationKind.Restore }).Sum(s => s.FreedBytes));
        var (count, bytes) = Services.Journal.QuarantineTotals();
        Quarantined = count == 0 ? "Vazia" : $"{Format.Plural(count, "item", "itens")}, {Format.Bytes(bytes)}";
        Recent.Clear();
        foreach (var session in sessions.Take(5)) Recent.Add(new(session));
    }

    private void RefreshDisk()
    {
        foreach (var volume in Windows.HardwareProbe.Volumes())
        {
            Services.History.RecordStorage(volume.Root, volume.Total, volume.Free);
            if (volume.IsSystem) Disk.Set(100 - volume.FreePercent, $"{Format.Bytes(volume.Free)} livres de {Format.Bytes(volume.Total)}", null);
        }
    }

    private void OnSample(LiveSample s)
    {
        var history = Services.Feed.History;
        Cpu.Set(s.CpuPercent, $"{(s.CpuMhz is { } mhz ? $"{mhz / 1000:0.00} GHz  ·  " : "")}{(s.CpuTemperature is { } celsius ? $"{celsius:0} °C" : "temperatura não disponível")}", history.Select(h => h.CpuPercent));
        Gpu.Set(s.GpuPercent, s.GpuName is null ? "Sem sensores compatíveis"
            : string.Join("  ·  ", new[] { s.GpuTemperature is { } t ? $"{t:0} °C" : null, s.GpuMhz is { } g ? $"{g:0} MHz" : null, s.GpuMemoryUsedBytes is { } v ? $"{Format.Bytes((long)v)} de VRAM" : null }.OfType<string>().DefaultIfEmpty(s.GpuName)),
            history.Select(h => h.GpuPercent));
        if (s.Memory is { } m) Memory.Set(m.UsedPercent, $"{Format.Bytes(m.Used)} de {Format.Bytes(m.Total)}", history.Select(h => h.Memory?.UsedPercent));
    }

    private static List<DialogLine> Describe(HardwareInventory h)
    {
        const string missing = "Não disponível";
        var modules = h.Memory;
        var speed = modules.Select(m => m.ConfiguredMhz ?? m.RatedMhz).FirstOrDefault(m => m > 0);
        return
        [
            new("Processador", h.Cpu?.Name ?? missing),
            new("Placa de vídeo", h.Gpus.Count == 0 ? missing : string.Join(" + ", h.Gpus.Select(g => g.Name))),
            new("Placa-mãe", h.Motherboard.Model is null ? missing : $"{h.Motherboard.Manufacturer} {h.Motherboard.Model}".Trim()),
            new("Memória", modules.Count == 0 ? missing : $"{Format.Bytes(modules.Sum(m => m.Capacity))} {modules[0].Type}{(speed is null ? "" : $" a {speed} MT/s")} em {Format.Plural(modules.Count, "módulo", "módulos")}"),
            new("Armazenamento", h.Drives.Count == 0 ? missing : string.Join(" + ", h.Drives.Select(d => $"{d.Name} ({Format.Bytes(d.Size)})"))),
            new("Monitor", h.Monitors.Count == 0 ? missing : string.Join(" + ", h.Monitors.Select(m => $"{m.Width}×{m.Height}{(m.CurrentHz > 0 ? $" a {m.CurrentHz} Hz" : "")}"))),
            new("Windows", $"{h.Windows.Edition} {h.Windows.DisplayVersion} ({h.Windows.Build}.{h.Windows.Revision})"),
        ];
    }
}
