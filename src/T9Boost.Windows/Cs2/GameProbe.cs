using Microsoft.Win32;
using T9Boost.Core.Common;
using T9Boost.Core.Cs2;

namespace T9Boost.Windows.Cs2;

/// <summary>Lê onde está o Counter-Strike 2 e como o Windows trata o jogo. Não abre o processo do jogo nem altera nada.</summary>
public static class GameProbe
{
    public const string ProcessName = "cs2";
    private const string GraphicsKey = @"Software\Microsoft\DirectX\UserGpuPreferences";

    public static Cs2Installation? Find(string? chosen)
    {
        try
        {
            var steam = SteamDirectory;
            // A Steam zera este valor quando ninguém está conectado.
            var user = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam\ActiveProcess", "ActiveUser", null) is int id ? (uint)id : (long?)null;
            return Cs2Locator.Find(steam, user, chosen);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException)
        {
            LocalLog.Warn($"Detecção do CS2: {e.Message}");
            return null;
        }
    }

    public static string? SteamDirectory => Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) is string { Length: > 0 } path && Directory.Exists(path) ? Path.GetFullPath(path) : null;

    /// <summary>Processo do jogo, quando aberto.</summary>
    public static int? ProcessId => ProcessProbe.Named(ProcessName + ".exe") is { } id ? (int)id : null;

    public static bool IsForeground(int process) => GameSignals.ForegroundProcess() == (uint)process;

    /// <summary>Tempo de processador já usado, lido da lista geral de processos: o jogo não é aberto para isso.</summary>
    public static TimeSpan? CpuTime(int process) => ProcessProbe.CpuTimeOf((uint)process);

    public static bool IsRunning => Shell.IsProcessRunning(ProcessName);

    public static WindowsGaming Windows(string? executable)
    {
        var (plan, name) = SystemProbe.PowerPlan();
        var global = Read(Registry.CurrentUser, GraphicsKey, "DirectXUserGlobalSettings") as string;
        var scheduling = Read(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode") as int?;
        return new()
        {
            GameMode = SystemProbe.GameModeEnabled(), Recording = SystemProbe.BackgroundRecordingEnabled(),
            HardwareScheduling = scheduling switch { 2 => true, 1 => false, _ => null },
            WindowedOptimizations = Flag("SwapEffectUpgradeEnable"), VariableRefresh = Flag("VRROptimizeEnable"), AutoHdr = Flag("AutoHDREnable"),
            GpuPreference = executable is null ? null : WindowsGaming.Option(Read(Registry.CurrentUser, GraphicsKey, executable) as string, "GpuPreference") ?? 0,
            FullscreenOptimizationsDisabled = executable is null ? null : (Read(Registry.CurrentUser, @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers", executable) as string)?.Contains("DISABLEDXMAXIMIZEDWINDOWEDMODE", StringComparison.OrdinalIgnoreCase) == true,
            Plan = plan, PlanName = name, OnBattery = SystemProbe.OnBattery(),
        };

        bool? Flag(string option) => WindowsGaming.Option(global, option) is { } value ? value == 1 : null;
    }

    private static object? Read(RegistryKey hive, string path, string name)
    {
        try
        {
            using var key = hive.OpenSubKey(path);
            return key?.GetValue(name);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }
    }
}

/// <summary>
/// As duas opções do Windows que o CS2 Boost altera, ambas do usuário e iguais às das Configurações. Vazio significa que o valor não existe,
/// isto é, que o Windows usa o padrão.
/// </summary>
public sealed class WindowsGamingTarget : ICs2Target
{
    private static readonly Dictionary<string, (string Path, string Name)> Values = new()
    {
        [SettingKeys.GameMode] = (@"Software\Microsoft\GameBar", "AutoGameModeEnabled"), [SettingKeys.Recording] = (@"Software\Microsoft\Windows\CurrentVersion\GameDVR", "HistoricalCaptureEnabled"),
    };

    public string? Read(string key)
    {
        if (!Values.TryGetValue(key, out var place)) return null;
        using var registry = Registry.CurrentUser.OpenSubKey(place.Path);
        return registry?.GetValue(place.Name) switch { null => "", int value => value.ToString(System.Globalization.CultureInfo.InvariantCulture), _ => null };
    }

    public void Write(IReadOnlyDictionary<string, string> values)
    {
        foreach (var (key, value) in values)
        {
            if (!Values.TryGetValue(key, out var place) || value is not ("" or "0" or "1")) throw new InvalidOperationException("Esta opção do Windows não é alterada pelo T9Boost.");
            try
            {
                using var registry = Registry.CurrentUser.CreateSubKey(place.Path);
                if (value.Length == 0) registry.DeleteValue(place.Name, throwOnMissingValue: false);
                else registry.SetValue(place.Name, value == "1" ? 1 : 0, RegistryValueKind.DWord);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                throw new InvalidOperationException("O Windows não permitiu alterar esta opção.", e);
            }
        }
    }
}
