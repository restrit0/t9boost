using System.Diagnostics.Eventing.Reader;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using T9Boost.Core.Common;
using T9Boost.Core.Diagnostics;

namespace T9Boost.Windows;

/// <summary>Configurações, eventos e dispositivos do Windows usados pelo diagnóstico. Somente leitura.</summary>
public static unsafe class SystemProbe
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    internal const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

    public static IReadOnlyList<DeviceProblem> DeviceProblems() =>
        // 22 = desativado pelo usuário, 45 = desconectado: não são problemas.
        [.. HardwareProbe.Query(@"root\cimv2", "SELECT Name, ConfigManagerErrorCode FROM Win32_PnPEntity WHERE ConfigManagerErrorCode <> 0 AND ConfigManagerErrorCode <> 22 AND ConfigManagerErrorCode <> 45",
            o => new DeviceProblem(o["Name"] as string ?? "Dispositivo desconhecido", Convert.ToInt32(o["ConfigManagerErrorCode"], System.Globalization.CultureInfo.InvariantCulture))).DistinctBy(d => d.Name)];

    public static IReadOnlyList<SystemEventSummary>? Events(int days = 30)
    {
        var sources = new (string Kind, string Filter)[]
        {
            ("BugCheck", "Provider[@Name='Microsoft-Windows-WER-SystemErrorReporting'] and EventID=1001"),
            ("WHEA", "Provider[@Name='Microsoft-Windows-WHEA-Logger'] and (Level=1 or Level=2)"),
            ("Disk", "Provider[@Name='disk'] and (EventID=7 or EventID=11 or EventID=51)"),
            ("DisplayDriver", "Provider[@Name='Display'] and EventID=4101"),
            ("KernelPower", "Provider[@Name='Microsoft-Windows-Kernel-Power'] and EventID=41"),
        };
        try
        {
            var result = new List<SystemEventSummary>();
            foreach (var (kind, filter) in sources)
            {
                var query = new EventLogQuery("System", PathType.LogName, $"*[System[{filter} and TimeCreated[timediff(@SystemTime) <= {days * 86_400_000L}]]]") { ReverseDirection = true };
                using var reader = new EventLogReader(query);
                var count = 0;
                DateTime? last = null;
                while (count < 1000 && reader.ReadEvent() is { } record)
                    using (record)
                    {
                        last ??= record.TimeCreated?.ToUniversalTime();
                        count++;
                    }

                if (count > 0) result.Add(new(kind, count, last ?? DateTime.UtcNow));
            }

            return result;
        }
        catch (Exception e) when (e is EventLogException or UnauthorizedAccessException)
        {
            LocalLog.Warn($"Log de eventos indisponível: {e.Message}");
            return null;
        }
    }

    /// <summary>Erros de hardware (WHEA), corrigidos ou não, registrados desde o instante informado. Nulo se o registro não pôde ser lido.</summary>
    public static int? HardwareErrorsSince(DateTime utc)
    {
        try
        {
            var query = new EventLogQuery("System", PathType.LogName, $"*[System[Provider[@Name='Microsoft-Windows-WHEA-Logger'] and (Level=1 or Level=2 or Level=3) and TimeCreated[@SystemTime >= '{utc:yyyy-MM-ddTHH:mm:ss.fffZ}']]]");
            using var reader = new EventLogReader(query);
            var count = 0;
            while (count < 1000 && reader.ReadEvent() is { } record)
            {
                record.Dispose();
                count++;
            }

            return count;
        }
        catch (Exception e) when (e is EventLogException or UnauthorizedAccessException)
        {
            LocalLog.Warn($"Registro de erros de hardware indisponível: {e.Message}");
            return null;
        }
    }

    public static IReadOnlyList<StartupEntry> Startup()
    {
        var entries = new List<StartupEntry>();
        var user = Microsoft.Win32.Registry.CurrentUser;
        void Registry(RegistryKey hive, string path, string approved, string source)
        {
            using var key = hive.OpenSubKey(path);
            using var state = hive.OpenSubKey(ApprovedKey + approved);
            foreach (var name in key?.GetValueNames() ?? [])
                if (name.Length > 0) entries.Add(new(name, key!.GetValue(name)?.ToString() ?? "", source, IsEnabled(state, name)) { ApprovalKey = approved, PerUser = hive == user });
        }

        Registry(user, RunKey, "Run", "Usuário");
        Registry(Microsoft.Win32.Registry.LocalMachine, RunKey, "Run", "Computador");
        Registry(Microsoft.Win32.Registry.LocalMachine, @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", "Run32", "Computador");
        foreach (var (folder, hive) in new[] { (Environment.SpecialFolder.Startup, user), (Environment.SpecialFolder.CommonStartup, Microsoft.Win32.Registry.LocalMachine) })
        {
            var path = Environment.GetFolderPath(folder);
            if (!Directory.Exists(path)) continue;
            using var state = hive.OpenSubKey(ApprovedKey + "StartupFolder");
            foreach (var file in Directory.EnumerateFiles(path).Where(f => !f.EndsWith("desktop.ini", StringComparison.OrdinalIgnoreCase)))
                entries.Add(new(Path.GetFileNameWithoutExtension(file), file, "Pasta Inicializar", IsEnabled(state, Path.GetFileName(file))) { ValueName = Path.GetFileName(file), ApprovalKey = "StartupFolder", PerUser = hive == user });
        }

        return entries;

        // O Gerenciador de Tarefas grava um valor binário cujo primeiro byte é ímpar quando o item está desativado.
        static bool IsEnabled(RegistryKey? state, string name) => state?.GetValue(name) is not byte[] { Length: > 0 } value || (value[0] & 1) == 0;
    }

    public static (PowerPlan Plan, string? Name) PowerPlan()
    {
        if (Native.PowerGetActiveScheme(0, out var pointer) != 0) return (Core.Diagnostics.PowerPlan.Unknown, null);
        var id = Marshal.PtrToStructure<Guid>(pointer);
        Native.LocalFree(pointer);
        uint size = 1024;
        var buffer = stackalloc char[512];
        var name = Native.PowerReadFriendlyName(0, id, 0, 0, buffer, ref size) == 0 ? Native.Text(buffer) : null;
        return (id.ToString() switch
        {
            "381b4222-f694-41f0-9685-ff5bb260df2e" => Core.Diagnostics.PowerPlan.Balanced,
            "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c" => Core.Diagnostics.PowerPlan.HighPerformance,
            "e9a42b02-d5df-448d-aa00-03f14749eb61" => Core.Diagnostics.PowerPlan.Ultimate,
            "a1841308-3541-4fab-bc81-f71556f20b4a" => Core.Diagnostics.PowerPlan.PowerSaver,
            _ => Core.Diagnostics.PowerPlan.Custom,
        }, name);
    }

    public static bool? OnBattery() => Native.GetSystemPowerStatus(out var status) && status.AcLine != 255 ? status.AcLine == 0 : null;

    /// <summary>Ligado por padrão: o valor só existe depois que o usuário altera a opção.</summary>
    public static bool GameModeEnabled() => ReadUser(@"Software\Microsoft\GameBar", "AutoGameModeEnabled") is not 0;

    public static bool BackgroundRecordingEnabled() => ReadUser(@"Software\Microsoft\Windows\CurrentVersion\GameDVR", "HistoricalCaptureEnabled") == 1;

    public static bool RebootPending()
    {
        using var update = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired");
        using var servicing = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending");
        return update is not null || servicing is not null;
    }

    private static int? ReadUser(string path, string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(path);
        return key?.GetValue(name) as int?;
    }
}
