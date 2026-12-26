using System.IO;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using T9Boost.App.Services;
using T9Boost.App.ViewModels;
using T9Boost.Core.Common;
using T9Boost.Core.CpuBoost;
using T9Boost.Core.Fans;
using T9Boost.Windows;
using T9Boost.Windows.Desktop;
using T9Boost.Windows.Glass;

namespace T9Boost.App.Experience;

/// <summary>Um botão redondo da central. O estado é sempre o lido do Windows, nunca o que foi pedido.</summary>
public sealed partial class ControlTile(string name, string glyph, Func<ControlTile, Task> press) : ObservableObject
{
    public string Name { get; } = name;
    [ObservableProperty] private string _glyph = glyph;
    [ObservableProperty] private bool _isOn;
    [ObservableProperty] private bool _isAvailable = true;
    [ObservableProperty] private string _state = "";

    [RelayCommand]
    private Task Press() => press(this);
}

public sealed partial class ProfileChoice(CpuProfile profile, string name) : ObservableObject
{
    public CpuProfile Profile { get; } = profile;
    public string Name { get; } = name;
    [ObservableProperty] private bool _isOn;
}

/// <summary>
/// Central de controle. Existe só enquanto está aberta: lê os estados do Windows ao abrir, acompanha as leituras que o T9Boost já faz e
/// relê depois de cada mudança.
/// </summary>
public sealed partial class ControlCenterViewModel : ObservableObject, IDisposable
{
    private readonly AppServices _services;
    private readonly ExperienceController _controller;
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly DispatcherTimer _media = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly MediaSession _session = new();
    private readonly AudioVolume _audio = new();
    private int? _brightnessWanted;
    private bool _brightnessBusy, _loading, _disposed;
    private SessionEnd? _pending;

    internal ControlCenterViewModel(AppServices services, ExperienceController controller)
    {
        (_services, _controller) = (services, controller);
        WiFi = new("Wi-Fi", "\uE701", t => ToggleRadioAsync(t, RadioKind.WiFi));
        Bluetooth = new("Bluetooth", "\uE702", t => ToggleRadioAsync(t, RadioKind.Bluetooth));
        Dark = new("Tema escuro", "\uE708", ToggleDarkAsync);
        Panel = new("Painel", "\uE9D9", ToggleOverlayAsync);
        Widgets = new("Widgets", "\uE80A", ToggleWidgetsAsync);
        Quiet = new("Não perturbe", "\uE7ED", _ => LeaveAsync(() => Shell.OpenTool("ms-settings:notifications"))) { State = "Abrir no Windows" };
        Profiles = [new(CpuProfile.Original, "Original"), new(CpuProfile.Eco, "Eco"), new(CpuProfile.Balanced, "Equilibrado"), new(CpuProfile.Gaming, "Gaming")];
        _media.Tick += (_, _) => ReadMedia();
    }

    public ControlTile WiFi { get; }
    public ControlTile Bluetooth { get; }
    public ControlTile Dark { get; }
    public ControlTile Panel { get; }
    public ControlTile Widgets { get; }
    public ControlTile Quiet { get; }
    public IReadOnlyList<ProfileChoice> Profiles { get; }
    public TemperatureReadout Cpu { get; } = new();
    public TemperatureReadout Gpu { get; } = new();

    [ObservableProperty] private double _volume;
    [ObservableProperty] private bool _isMuted;
    [ObservableProperty] private bool _hasVolume = true;
    [ObservableProperty] private string _device = "";
    [ObservableProperty] private string _volumeGlyph = "\uE767";
    [ObservableProperty] private double _brightness;
    [ObservableProperty] private bool _hasBrightness;
    [ObservableProperty] private MediaReading? _playing;
    [ObservableProperty] private BitmapImage? _cover;
    [ObservableProperty] private string _load = "";
    [ObservableProperty] private string _fans = "";
    [ObservableProperty] private bool _hasProfiles;
    [ObservableProperty] private bool _isSwitching;
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private bool _showsPower;
    [ObservableProperty] private string _powerNote = "";

    public void Start()
    {
        ReadVolume();
        ShowSwitches();
        ShowProfiles();
        _audio.Changed += OnVolume;
        _services.Performance.Updated += OnPerformance;
        _services.Performance.AddViewer();
        if (_services.Performance.Latest is { } latest) Show(latest);
        ReadMedia();
        _media.Start();
        _ = ReadRadiosAsync();
        _ = ReadBrightnessAsync();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _media.Stop();
        _audio.Changed -= OnVolume;
        _services.Performance.Updated -= OnPerformance;
        _services.Performance.RemoveViewer();
        _audio.Dispose();
        _ = Task.Run(_session.Dispose);
    }

    // ---- Som e tela

    [RelayCommand]
    private void ToggleMute()
    {
        if (!_audio.Mute(!IsMuted)) Message = "O Windows não aceitou a mudança de som.";
        ReadVolume();
    }

    [RelayCommand] private Task OpenSound() => LeaveAsync(() => Shell.OpenTool("ms-settings:sound"));

    partial void OnVolumeChanged(double value)
    {
        if (_loading) return;
        _audio.Set(value / 100);
        ReadVolume();
    }

    private void OnVolume() => _dispatcher.BeginInvoke(DispatcherPriority.Background, ReadVolume);

    private void ReadVolume()
    {
        var reading = _audio.Read();
        HasVolume = reading is not null;
        if (reading is null) return;
        _loading = true;
        if (Math.Abs(Volume - (reading.Level * 100)) >= 0.5) Volume = Math.Round(reading.Level * 100);
        _loading = false;
        (IsMuted, Device, VolumeGlyph) = (reading.IsMuted, reading.Device, GlyphOf(reading));
    }

    internal static string GlyphOf(VolumeReading? reading) => reading switch
    {
        null or { IsMuted: true } => "\uE74F", { Level: <= 0.001 } => "\uE992", { Level: < 0.34 } => "\uE993", { Level: < 0.67 } => "\uE994", _ => "\uE995",
    };

    partial void OnBrightnessChanged(double value)
    {
        if (_loading) return;
        _brightnessWanted = (int)value;
        _ = SendBrightnessAsync();
    }

    private async Task ReadBrightnessAsync()
    {
        var level = await Task.Run(ScreenBrightness.Read);
        if (_disposed || level is not { } percent) return;
        _loading = true;
        (Brightness, HasBrightness) = (percent, true);
        _loading = false;
    }

    /// <summary>O monitor é lento: enquanto um pedido está a caminho, só o último valor escolhido espera.</summary>
    private async Task SendBrightnessAsync()
    {
        if (_brightnessBusy) return;
        _brightnessBusy = true;
        while (_brightnessWanted is { } wanted)
        {
            _brightnessWanted = null;
            if (!await Task.Run(() => ScreenBrightness.Set(wanted))) Message = "O monitor não aceitou a mudança de brilho.";
        }

        _brightnessBusy = false;
    }

    // ---- Conexões e aparência

    private async Task ReadRadiosAsync()
    {
        var radios = await Task.Run(WirelessRadios.Read);
        if (_disposed) return;
        Show(WiFi, RadioKind.WiFi);
        Show(Bluetooth, RadioKind.Bluetooth);

        void Show(ControlTile tile, RadioKind kind)
        {
            var reading = radios.GetValueOrDefault(kind);
            (tile.IsAvailable, tile.IsOn) = (reading is { Changeable: true }, reading is { IsOn: true });
            tile.State = reading switch { null => "Não há neste PC", { Changeable: false } => "Bloqueado pelo Windows", { IsOn: true } => "Ligado", _ => "Desligado" };
        }
    }

    private async Task ToggleRadioAsync(ControlTile tile, RadioKind kind)
    {
        var wanted = !tile.IsOn;
        tile.State = wanted ? "Ligando..." : "Desligando...";
        if (!await Task.Run(() => WirelessRadios.Set(kind, wanted))) Message = $"O Windows não confirmou a mudança do {tile.Name}.";
        await ReadRadiosAsync();
    }

    private async Task ToggleDarkAsync(ControlTile tile)
    {
        var dark = !tile.IsOn;
        if (_services.Settings.Current.SimulationMode) Message = "Modo de simulação: o tema não foi alterado.";
        else if (!await Task.Run(() => WindowsInterface.SetDark(dark, _services.Changes))) Message = "O Windows não confirmou a troca de tema.";
        ShowSwitches();
    }

    private async Task ToggleOverlayAsync(ControlTile tile)
    {
        _services.Overlay.Toggle();
        await Task.Yield();
        ShowSwitches();
    }

    private async Task ToggleWidgetsAsync(ControlTile tile)
    {
        _services.Widgets.SetEnabled(!tile.IsOn);
        await Task.Yield();
        ShowSwitches();
    }

    private void ShowSwitches()
    {
        Dark.IsOn = WindowsInterface.IsDark;
        Panel.IsOn = _services.Overlay.IsOpen;
        Widgets.IsOn = _services.Widgets.Options.Enabled;
        foreach (var tile in new[] { Dark, Panel, Widgets }) tile.State = tile.IsOn ? "Ligado" : "Desligado";
    }

    // ---- Desempenho

    [RelayCommand]
    private async Task SwitchProfile(ProfileChoice choice)
    {
        if (choice.IsOn || IsSwitching) return;
        if (_services.Settings.Current.SimulationMode)
        {
            Message = "Modo de simulação: o perfil não foi alterado.";
            return;
        }

        if (choice.Profile == CpuProfile.Gaming && _services.CpuBoost.ThermalRisk() is { } risk)
        {
            Message = risk;
            return;
        }

        (IsSwitching, Message) = (true, "Aplicando e conferindo...");
        try
        {
            if (choice.Profile == CpuProfile.Original)
            {
                Message = await _services.CpuBoost.Profiles.RestoreAsync() ?? "Seu plano de energia original voltou.";
            }
            else
            {
                var record = await _services.CpuBoost.Profiles.ApplyAsync(choice.Profile, CancellationToken.None);
                _services.Journal.RecordAdjustment($"CPU Boost: perfil {choice.Name}", $"Pela central de controle. Plano anterior: {record.OriginalName}.");
                Message = $"Perfil {choice.Name} ativo e conferido no Windows.";
            }
        }
        catch (Exception e) when (e is InvalidOperationException or OperationCanceledException or IOException)
        {
            Message = e.Message;
        }
        finally
        {
            IsSwitching = false;
            ShowProfiles();
        }
    }

    [RelayCommand] private Task OpenFans() => LeaveAsync(() => _controller.OpenPage("CpuBoost"));

    private void ShowProfiles()
    {
        try
        {
            var active = _services.CpuBoost.Profiles.Current().Profile;
            foreach (var choice in Profiles) choice.IsOn = choice.Profile == active;
            HasProfiles = true;
        }
        catch (InvalidOperationException e)
        {
            LocalLog.Info($"Perfis do CPU Boost indisponíveis na central: {e.Message}");
            HasProfiles = false;
        }
    }

    private void OnPerformance(PerformanceState state) => _dispatcher.BeginInvoke(DispatcherPriority.Background, () => Show(state));

    private void Show(PerformanceState state)
    {
        if (_disposed) return;
        Cpu.Set(state.Cpu, "Sem leitura. Ative em Desempenho.", detailed: false);
        Gpu.Set(state.Gpu, "Sem leitura.", detailed: false);
        Load = $"CPU {Percent(state.Sample.CpuPercent)}  ·  GPU {Percent(state.Sample.GpuPercent)}  ·  RAM {Percent(state.Sample.Memory?.UsedPercent)}";
        var fans = _services.FanBoost.Status?.Fans.Where(f => f.Rpm is > 0).ToList();
        Fans = fans is { Count: > 0 } ? $"{fans.Max(f => f.Rpm):0} RPM" : "Sem leitura";
    }

    internal static string Percent(double? value) => value is { } v ? $"{v:0}%" : "N/D";

    // ---- Mídia

    [RelayCommand] private Task PlayPause() => SendAsync(MediaCommand.Toggle);
    [RelayCommand] private Task NextTrack() => SendAsync(MediaCommand.Next);
    [RelayCommand] private Task PreviousTrack() => SendAsync(MediaCommand.Previous);

    private async Task SendAsync(MediaCommand command)
    {
        await Task.Run(() => _session.Send(command));
        await Task.Delay(400); // Tempo para o aplicativo trocar de faixa.
        ReadMedia();
    }

    private async void ReadMedia()
    {
        try
        {
            var reading = await Task.Run(_session.Read);
            if (_disposed) return;
            if (!ReferenceEquals(reading?.Cover, Playing?.Cover)) Cover = Picture(reading?.Cover);
            Playing = reading;
        }
        catch (Exception e)
        {
            LocalLog.Error("Mídia na central de controle.", e);
        }
    }

    private static BitmapImage? Picture(byte[]? bytes)
    {
        if (bytes is null) return null;
        try
        {
            var picture = new BitmapImage();
            picture.BeginInit();
            (picture.CacheOption, picture.DecodePixelWidth, picture.StreamSource) = (BitmapCacheOption.OnLoad, 96, new MemoryStream(bytes));
            picture.EndInit();
            picture.Freeze();
            return picture;
        }
        catch (Exception e) when (e is NotSupportedException or IOException or FileFormatException or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }

    // ---- Ações

    [RelayCommand] private Task Snip() => LeaveAsync(() => SystemActions.Snip());
    [RelayCommand] private Task Lock() => LeaveAsync(() => SystemActions.Lock());
    [RelayCommand] private Task OpenT9Boost() => LeaveAsync(() => _controller.OpenPage("Home"));

    [RelayCommand]
    private void TogglePower() => (ShowsPower, PowerNote, _pending) = (!ShowsPower, "", null);

    /// <summary>Reiniciar e desligar pedem um segundo clique. Os programas ainda podem perguntar sobre trabalhos não salvos.</summary>
    [RelayCommand]
    private async Task End(string kind)
    {
        var wanted = Enum.Parse<SessionEnd>(kind);
        if (wanted != SessionEnd.Sleep && _pending != wanted)
        {
            _pending = wanted;
            PowerNote = $"Clique de novo para {(wanted == SessionEnd.Restart ? "reiniciar" : "desligar")}.";
            return;
        }

        await LeaveAsync(() => SystemActions.End(wanted));
    }

    /// <summary>Fecha a central antes de agir, para ela não aparecer na captura nem ficar por cima do que abriu.</summary>
    private async Task LeaveAsync(Action act)
    {
        _controller.ClosePopup();
        await Task.Delay(220);
        act();
    }
}
