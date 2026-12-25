using T9Boost.Core.Performance;

namespace T9Boost.Core.Diagnostics;

// Em todos os registros, nulo significa "o Windows não informou". A interface exibe "Não disponível"; nunca há valor estimado.

public sealed record CpuInfo(string Name, string Manufacturer, int Cores, int Threads, int? MaxMhz, string? Socket);

public sealed record GpuInfo(string Name, string? Manufacturer, long? VideoMemory, string? DriverVersion, DateTime? DriverDate, bool IsIntegrated, bool DrivesPrimaryDisplay);

public sealed record MemoryModule(string? Slot, string? Manufacturer, string? PartNumber, long Capacity, int? RatedMhz, int? ConfiguredMhz, string? Type);

public sealed record MotherboardInfo(string? Manufacturer, string? Model, string? BiosVendor, string? BiosVersion, DateTime? BiosDate, bool? SecureBoot, bool? Uefi);

public enum DriveKind
{
    Unknown,
    Hdd,
    Ssd,
}

public sealed record PhysicalDrive(string Name, string? Serial, long Size, DriveKind Kind, string? Bus, string? Firmware, string? Health, bool? IsHealthy,
    int? WearPercent, int? TemperatureCelsius, long? PowerOnHours);

public sealed record VolumeInfo(string Root, string Label, string FileSystem, long Total, long Free, bool IsSystem)
{
    public long Used => Total - Free;
    public double FreePercent => Total <= 0 ? 0 : 100.0 * Free / Total;
}

public sealed record MonitorInfo(string Name, int Width, int Height, int CurrentHz, int MaximumHz, bool IsPrimary, string? Adapter);

public sealed record WindowsInfo(string Edition, string DisplayVersion, int Build, int Revision, string Architecture, DateTime? InstalledUtc, DateTime BootedUtc);

public sealed record HardwareInventory(WindowsInfo Windows, CpuInfo? Cpu, IReadOnlyList<GpuInfo> Gpus, IReadOnlyList<MemoryModule> Memory,
    int? MemorySlots, MotherboardInfo Motherboard, IReadOnlyList<PhysicalDrive> Drives, IReadOnlyList<VolumeInfo> Volumes, IReadOnlyList<MonitorInfo> Monitors);

/// <summary>Uma amostra do monitoramento em tempo real.</summary>
public sealed record LiveSample
{
    public DateTime TakenUtc { get; init; } = DateTime.UtcNow;
    public double? CpuPercent { get; init; }
    public IReadOnlyList<double> CpuThreads { get; init; } = [];
    public double? CpuMhz { get; init; }
    public double? CpuTemperature { get; init; }
    public double? CpuWatts { get; init; }
    public double? CpuVolts { get; init; }

    /// <summary>Frequência média dos núcleos descontando as pausas. Só o leitor administrativo informa.</summary>
    public double? CpuEffectiveMhz { get; init; }

    /// <summary>Quanto do desempenho nominal o firmware garante agora, em porcentagem. Abaixo de 100, ele está limitando o processador.</summary>
    public double? CpuPerformanceLimit { get; init; }
    public IReadOnlyList<FanReading> Fans { get; init; } = [];
    public double? BoardTemperature { get; init; }
    public ThermalLimit? CpuLimit { get; init; }

    /// <summary>Verdadeiro quando o componente está reduzindo o desempenho por temperatura. Nulo quando não há como saber.</summary>
    public bool? CpuThrottling { get; init; }
    public ThermalLimit? GpuLimit { get; init; }
    public bool? GpuThrottling { get; init; }
    public IReadOnlyList<DriveTemperature> Drives { get; init; } = [];
    public string? GpuName { get; init; }
    public double? GpuPercent { get; init; }
    public double? GpuTemperature { get; init; }
    public double? GpuMhz { get; init; }
    public double? GpuMemoryMhz { get; init; }
    public double? GpuWatts { get; init; }
    public double? GpuMemoryUsedBytes { get; init; }
    public double? GpuMemoryTotalBytes { get; init; }
    public double? GpuFanRpm { get; init; }
    public MemorySample? Memory { get; init; }

    /// <summary>Páginas lidas do disco por segundo por falta de memória (hard faults).</summary>
    public double? PagesInputPerSecond { get; init; }
}

public sealed record MemorySample(long Total, long Available, long Cached, long Committed, long CommitLimit)
{
    public long Used => Total - Available;
    public double UsedPercent => Total <= 0 ? 0 : 100.0 * Used / Total;
    public double CommitPercent => CommitLimit <= 0 ? 0 : 100.0 * Committed / CommitLimit;
}

/// <summary>Consumo somado de todos os processos de um mesmo aplicativo.</summary>
public sealed record AppUsage(string Name, string? Path, int Processes, long PrivateBytes, double CpuPercent)
{
    /// <summary>Tem janela aberta e, portanto, pode receber um pedido para fechar. Serviços e antivírus não têm.</summary>
    public bool HasWindow { get; init; }
}

public sealed record DeviceProblem(string Name, int ErrorCode);

public sealed record SystemEventSummary(string Kind, int Count, DateTime LastUtc);

public sealed record StartupEntry(string Name, string Command, string Source, bool Enabled)
{
    /// <summary>Nome do valor em que o Windows guarda se o item está ativado, dentro de <see cref="ApprovalKey"/>.</summary>
    public string ValueName { get; init; } = Name;
    public string ApprovalKey { get; init; } = "";

    /// <summary>Vale só para este usuário e, portanto, pode ser mudado sem administrador.</summary>
    public bool PerUser { get; init; }
}

public enum PowerPlan
{
    Unknown,
    Balanced,
    HighPerformance,
    Ultimate,
    PowerSaver,
    Custom,
}

/// <summary>Tudo o que o diagnóstico usa. As regras são funções puras deste retrato, portanto testáveis sem hardware.</summary>
public sealed record SystemSnapshot
{
    public required HardwareInventory Hardware { get; init; }

    /// <summary>Amostras coletadas durante a janela de observação do diagnóstico.</summary>
    public IReadOnlyList<LiveSample> Samples { get; init; } = [];

    public IReadOnlyList<AppUsage> Applications { get; init; } = [];
    public IReadOnlyList<DeviceProblem>? DeviceProblems { get; init; }
    public IReadOnlyList<SystemEventSummary>? Events { get; init; }
    public IReadOnlyList<StartupEntry>? Startup { get; init; }
    public PowerPlan PowerPlan { get; init; }
    public string? PowerPlanName { get; init; }
    public bool? OnBattery { get; init; }
    public bool? GameModeEnabled { get; init; }
    public bool? BackgroundRecordingEnabled { get; init; }
    public bool? RebootPending { get; init; }
    public bool? PageFileEnabled { get; init; }
    public IReadOnlyList<string> Unavailable { get; init; } = [];
}
