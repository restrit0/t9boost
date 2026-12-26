using System.Globalization;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using T9Boost.App.Services;
using T9Boost.Core.Common;
using T9Boost.Core.Experience;
using T9Boost.Windows.Desktop;

namespace T9Boost.App.Experience;

/// <summary>O que a barra superior mostra. É o mesmo em todos os monitores e só muda quando o Windows avisa ou o minuto vira.</summary>
public sealed partial class MenuBarViewModel(ExperienceController controller) : ObservableObject
{
    [ObservableProperty] private string _app = "Área de trabalho";
    [ObservableProperty] private IReadOnlyList<MenuEntry> _menus = [];
    [ObservableProperty] private bool _hasWindow;
    [ObservableProperty] private string _clock = "";
    [ObservableProperty] private string _date = "";
    [ObservableProperty] private bool _showDate = true;
    [ObservableProperty] private string _volumeGlyph = "\uE767";
    [ObservableProperty] private string _volumeTip = "";
    [ObservableProperty] private bool _hasVolume;
    [ObservableProperty] private string _networkGlyph = "\uE774";
    [ObservableProperty] private string _networkTip = "";
    [ObservableProperty] private bool _bluetooth;
    [ObservableProperty] private string _batteryText = "";
    [ObservableProperty] private string _batteryGlyph = "";
    [ObservableProperty] private string _system = "";
    [ObservableProperty] private bool _showSystem;
    [ObservableProperty] private bool _hasSpotlight;
    [ObservableProperty] private bool _hasControlCenter;

    [RelayCommand] private void OpenLogo(FrameworkElement from) => controller.Menus.OpenSystem(from);
    [RelayCommand] private void OpenWindow(FrameworkElement from) => controller.Menus.OpenWindow(from);
    [RelayCommand] private void OpenMenu(FrameworkElement from) => _ = controller.Menus.OpenAppAsync(from, (MenuEntry)from.DataContext);
    [RelayCommand] private void OpenSpotlight() => controller.OpenSpotlight();
    [RelayCommand] private void OpenControlCenter() => controller.OpenControlCenter();
    [RelayCommand] private void OpenNotifications() => SystemActions.ShowNotifications();

    internal void Show(ExperienceSettings options)
    {
        (ShowDate, ShowSystem, HasSpotlight, HasControlCenter) = (options.MenuBar.ShowDate, options.MenuBar.ShowSystem, options.Spotlight.Enabled, options.ControlCenter);
        if (!ShowSystem) System = "";
    }

    internal void Tick(DateTime now)
    {
        Clock = now.ToString("HH:mm", CultureInfo.InvariantCulture);
        Date = now.ToString("ddd d 'de' MMM", Format.Culture).Replace(".", "", StringComparison.Ordinal);
    }

    internal void Show(VolumeReading? volume)
    {
        HasVolume = volume is not null;
        VolumeGlyph = ControlCenterViewModel.GlyphOf(volume);
        VolumeTip = volume is null ? "" : volume.IsMuted ? $"Sem som  ·  {volume.Device}" : $"Volume {volume.Level * 100:0}%  ·  {volume.Device}";
    }

    internal void Show(BatteryReading? battery)
    {
        BatteryText = battery is null ? "" : $"{battery.Percent}%";
        // Os símbolos de bateria do Windows são seguidos, de dez em dez por cento: em uso a partir de E850 e carregando a partir de E85A.
        BatteryGlyph = battery is null ? "" : ((char)((battery.IsCharging ? 0xE85A : 0xE850) + Math.Clamp(battery.Percent / 10, 0, 9))).ToString();
    }

    internal void Show(PerformanceState state) =>
        System = $"CPU {ControlCenterViewModel.Percent(state.Sample.CpuPercent)}{Degrees(state.Cpu.Current)}   GPU {ControlCenterViewModel.Percent(state.Sample.GpuPercent)}{Degrees(state.Gpu.Current)}   RAM {ControlCenterViewModel.Percent(state.Sample.Memory?.UsedPercent)}";

    private static string Degrees(double? value) => value is { } v ? $" {v:0}°" : "";
}
