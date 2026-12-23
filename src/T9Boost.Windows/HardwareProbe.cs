using System.Globalization;
using System.Management;
using Microsoft.Win32;
using T9Boost.Core.Common;
using T9Boost.Core.Diagnostics;

namespace T9Boost.Windows;

/// <summary>Inventário de hardware por WMI/CIM e registro. Cada consulta é independente: se uma falhar, as demais continuam.</summary>
public sealed class HardwareProbe
{
    public Task<HardwareInventory> ReadAsync() => Task.Run(Read);

    private static HardwareInventory Read() => new(
        Windows(),
        Cpu(),
        Gpus(),
        Memory(),
        First<int?>(@"root\cimv2", "SELECT MemoryDevices FROM Win32_PhysicalMemoryArray", o => Int(o["MemoryDevices"])),
        Motherboard(),
        Drives(),
        Volumes(),
        DisplayProbe.Read());

    private static WindowsInfo Windows()
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
        var build = Environment.OSVersion.Version.Build;
        var edition = key?.GetValue("ProductName") as string ?? "Windows";
        // O registro do Windows 11 mantém "Windows 10" em ProductName por compatibilidade.
        if (build >= 22000) edition = edition.Replace("Windows 10", "Windows 11");
        return new(edition, key?.GetValue("DisplayVersion") as string ?? "", build, key?.GetValue("UBR") is int ubr ? ubr : 0,
            Environment.Is64BitOperatingSystem ? "64 bits" : "32 bits",
            key?.GetValue("InstallDate") is int installed ? DateTimeOffset.FromUnixTimeSeconds((uint)installed).UtcDateTime : null,
            DateTime.UtcNow.AddMilliseconds(-Environment.TickCount64));
    }

    private static CpuInfo? Cpu() => First(@"root\cimv2", "SELECT Name, Manufacturer, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed, SocketDesignation FROM Win32_Processor",
        o => new CpuInfo(Clean(o["Name"]) ?? "Processador", o["Manufacturer"] switch { "GenuineIntel" => "Intel", "AuthenticAMD" => "AMD", var m => Clean(m) ?? "" },
            Int(o["NumberOfCores"]) ?? 0, Int(o["NumberOfLogicalProcessors"]) ?? Environment.ProcessorCount, Int(o["MaxClockSpeed"]), Clean(o["SocketDesignation"])));

    private static List<GpuInfo> Gpus()
    {
        var memory = GpuMemoryFromRegistry();
        var primary = DisplayProbe.PrimaryAdapter();
        return Query(@"root\cimv2", "SELECT Name, AdapterCompatibility, DriverVersion, DriverDate, PNPDeviceID, AdapterRAM FROM Win32_VideoController", o =>
        {
            var name = Clean(o["Name"]) ?? "Placa de vídeo";
            // Adaptadores virtuais (acesso remoto, telas virtuais) não são placas de vídeo.
            if (o["PNPDeviceID"] is string id && (id.StartsWith("ROOT\\", StringComparison.OrdinalIgnoreCase) || id.StartsWith("SWD\\", StringComparison.OrdinalIgnoreCase))) return null;
            // AdapterRAM é limitado a 4 GB; o valor completo de 64 bits é publicado pelo driver no registro.
            long? video = memory.TryGetValue(name, out var bytes) ? bytes : o["AdapterRAM"] is uint ram && ram < uint.MaxValue - (1 << 20) && ram > 0 ? ram : null;
            return new GpuInfo(name, Clean(o["AdapterCompatibility"]), video, Clean(o["DriverVersion"]), Date(o["DriverDate"]), IsIntegrated(name), name.Equals(primary, StringComparison.OrdinalIgnoreCase));
        }).OfType<GpuInfo>().OrderBy(g => g.IsIntegrated).ToList();
    }

    internal static bool IsIntegrated(string name) =>
        (name.Contains("Intel", StringComparison.OrdinalIgnoreCase) && !System.Text.RegularExpressions.Regex.IsMatch(name, @"Arc.*\b[AB]\d{3}", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
        || System.Text.RegularExpressions.Regex.IsMatch(name, @"^AMD Radeon(\(TM\))?( (Vega|RX Vega) \d+| \d{3}M)?( Graphics)?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    private static Dictionary<string, long> GpuMemoryFromRegistry()
    {
        var result = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var adapters = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            foreach (var index in adapters?.GetSubKeyNames().Where(n => n.Length == 4 && n.All(char.IsDigit)) ?? [])
            {
                using var adapter = adapters!.OpenSubKey(index);
                if (adapter?.GetValue("DriverDesc") is string name && adapter.GetValue("HardwareInformation.qwMemorySize") is long size and > 0) result[name.Trim()] = size;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            LocalLog.Warn("Memória de vídeo não disponível no registro.");
        }

        return result;
    }

    private static List<MemoryModule> Memory() =>
        Query(@"root\cimv2", "SELECT DeviceLocator, Manufacturer, PartNumber, Capacity, Speed, ConfiguredClockSpeed, SMBIOSMemoryType FROM Win32_PhysicalMemory", o => new MemoryModule(
            Clean(o["DeviceLocator"]), Clean(o["Manufacturer"]), Clean(o["PartNumber"]), Convert.ToInt64(o["Capacity"] ?? 0L, CultureInfo.InvariantCulture), Known(o["Speed"]), Known(o["ConfiguredClockSpeed"]),
            Int(o["SMBIOSMemoryType"]) switch { 24 => "DDR3", 26 => "DDR4", 27 => "LPDDR", 28 => "LPDDR2", 29 => "LPDDR3", 30 => "LPDDR4", 34 => "DDR5", 35 => "LPDDR5", _ => null }));

    private static MotherboardInfo Motherboard()
    {
        var board = First(@"root\cimv2", "SELECT Manufacturer, Product FROM Win32_BaseBoard", o => (Clean(o["Manufacturer"]), Clean(o["Product"])));
        var bios = First(@"root\cimv2", "SELECT Manufacturer, SMBIOSBIOSVersion, ReleaseDate FROM Win32_BIOS", o => (Clean(o["Manufacturer"]), Clean(o["SMBIOSBIOSVersion"]), Date(o["ReleaseDate"])));
        using var secure = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\SecureBoot\State");
        var state = secure?.GetValue("UEFISecureBootEnabled") as int?;
        return new(board.Item1, board.Item2, bios.Item1, bios.Item2, bios.Item3, state is null ? null : state == 1, secure is null ? null : true);
    }

    private static List<PhysicalDrive> Drives() =>
        Query(@"root\Microsoft\Windows\Storage", "SELECT FriendlyName, SerialNumber, Size, MediaType, BusType, FirmwareVersion, HealthStatus FROM MSFT_PhysicalDisk", o =>
        {
            var health = Int(o["HealthStatus"]);
            return new PhysicalDrive(Clean(o["FriendlyName"]) ?? "Unidade", Clean(o["SerialNumber"]), Convert.ToInt64(o["Size"] ?? 0L, CultureInfo.InvariantCulture),
                Int(o["MediaType"]) switch { 3 => DriveKind.Hdd, 4 => DriveKind.Ssd, _ => DriveKind.Unknown },
                Int(o["BusType"]) switch { 7 => "USB", 8 => "RAID", 11 => "SATA", 17 => "NVMe", 10 => "SAS", 15 => "Virtual", _ => null },
                Clean(o["FirmwareVersion"]),
                health switch { 0 => "Íntegro", 1 => "Aviso", 2 => "Não íntegro", _ => null }, health is null or 5 ? null : health == 0, null, null, null);
        });

    public static List<VolumeInfo> Volumes()
    {
        var system = Path.GetPathRoot(Environment.SystemDirectory)!;
        var result = new List<VolumeInfo>();
        foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed))
        {
            try
            {
                if (drive.IsReady) result.Add(new(drive.Name, drive.VolumeLabel, drive.DriveFormat, drive.TotalSize, drive.AvailableFreeSpace, drive.Name.Equals(system, StringComparison.OrdinalIgnoreCase)));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Unidade removida ou bloqueada (BitLocker) durante a leitura.
            }
        }

        return result;
    }

    internal static List<T> Query<T>(string scope, string query, Func<ManagementBaseObject, T> map)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(new ManagementScope(scope), new ObjectQuery(query), new System.Management.EnumerationOptions { Timeout = TimeSpan.FromSeconds(15), ReturnImmediately = false });
            using var results = searcher.Get();
            var list = new List<T>();
            foreach (var item in results)
                using (item) list.Add(map(item));
            return list;
        }
        catch (Exception e) when (e is ManagementException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException or InvalidCastException or FormatException or OverflowException)
        {
            LocalLog.Warn($"Consulta indisponível: {query} ({e.Message})");
            return [];
        }
    }

    private static T? First<T>(string scope, string query, Func<ManagementBaseObject, T> map) => Query(scope, query, map).FirstOrDefault();

    /// <summary>No SMBIOS, zero significa que o fabricante não informou o valor.</summary>
    private static int? Known(object? value) => Int(value) is > 0 and var known ? known : null;

    private static int? Int(object? value) => value is null ? null : (int)Math.Min(int.MaxValue, Convert.ToInt64(value, CultureInfo.InvariantCulture));

    private static DateTime? Date(object? value) => value is string { Length: >= 14 } text ? ManagementDateTimeConverter.ToDateTime(text).ToUniversalTime() : null;

    // Fabricantes deixam textos de preenchimento quando não configuram o SMBIOS.
    private static string? Clean(object? value)
    {
        var text = value?.ToString()?.Trim();
        return string.IsNullOrEmpty(text) || text is "To Be Filled By O.E.M." or "Default string" or "Unknown" or "Undefined" or "None" or "System manufacturer" ? null
            : System.Text.RegularExpressions.Regex.Replace(text, @"\s+", " ");
    }
}

/// <summary>Monitores conectados, resolução e taxas de atualização suportadas na resolução atual.</summary>
internal static unsafe class DisplayProbe
{
    private const uint AttachedToDesktop = 1, Primary = 4, InterfaceName = 1, CurrentSettings = uint.MaxValue;

    internal static string? PrimaryAdapter() => Adapters().FirstOrDefault(a => (a.Flags & Primary) != 0).Description?.Trim();

    internal static List<MonitorInfo> Read()
    {
        var names = HardwareProbe.Query(@"root\wmi", "SELECT InstanceName, UserFriendlyName FROM WmiMonitorID", o => (
            Id: (o["InstanceName"] as string ?? "").Replace("_0", ""),
            Name: o["UserFriendlyName"] is ushort[] chars ? new string([.. chars.TakeWhile(c => c != 0).Select(c => (char)c)]).Trim() : ""));
        var monitors = new List<MonitorInfo>();
        foreach (var adapter in Adapters())
        {
            var mode = new Native.DeviceMode { Size = (ushort)sizeof(Native.DeviceMode) };
            if (!Native.EnumDisplaySettings(adapter.Name, CurrentSettings, ref mode)) continue;
            uint maximum = mode.Frequency;
            var candidate = new Native.DeviceMode { Size = (ushort)sizeof(Native.DeviceMode) };
            for (uint i = 0; Native.EnumDisplaySettings(adapter.Name, i, ref candidate); i++)
                if (candidate.Width == mode.Width && candidate.Height == mode.Height && candidate.Frequency > maximum) maximum = candidate.Frequency;

            var name = "";
            var monitor = new Native.DisplayDevice { Size = (uint)sizeof(Native.DisplayDevice) };
            if (Native.EnumDisplayDevices(adapter.Name, 0, ref monitor, InterfaceName))
            {
                // \\?\DISPLAY#GSM5B7F#5&abc&0&UID1#{guid} → DISPLAY\GSM5B7F\5&abc&0&UID1
                var id = Native.Text(monitor.Id).Replace(@"\\?\", "").Split("#{")[0].Replace('#', '\\');
                name = names.FirstOrDefault(n => n.Id.Equals(id, StringComparison.OrdinalIgnoreCase)).Name ?? "";
                if (name.Length == 0) name = Native.Text(monitor.Description);
            }

            // 0 e 1 Hz significam "padrão do hardware", não uma taxa real.
            var current = mode.Frequency <= 1 ? 0 : (int)mode.Frequency;
            monitors.Add(new(name.Length > 0 ? name : "Monitor", (int)mode.Width, (int)mode.Height, current, current == 0 ? 0 : (int)maximum, (adapter.Flags & Primary) != 0, adapter.Description?.Trim()));
        }

        return monitors;
    }

    private static List<(string Name, string? Description, uint Flags)> Adapters()
    {
        var result = new List<(string, string?, uint)>();
        var device = new Native.DisplayDevice { Size = (uint)sizeof(Native.DisplayDevice) };
        for (uint i = 0; Native.EnumDisplayDevices(null, i, ref device, 0); i++)
            if ((device.Flags & AttachedToDesktop) != 0) result.Add((Native.Text(device.Name), Native.Text(device.Description), device.Flags));
        return result;
    }
}
