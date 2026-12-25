using LibreHardwareMonitor.Hardware;
using Microsoft.Win32;
using T9Boost.Core.Common;
using T9Boost.Core.Diagnostics;
using T9Boost.Core.Performance;

namespace T9Boost.Windows;

/// <summary>
/// Leituras em tempo real sob demanda: quem chama define o ritmo e, sem chamadas, nada é executado.
/// CPU e memória vêm da API do Windows. GPU vem do LibreHardwareMonitor pelas bibliotecas oficiais de NVIDIA, AMD e Intel.
/// A temperatura da CPU exige um driver de acesso ao hardware, que o T9Boost não instala: só aparece quando o usuário tem o PawnIO
/// e autoriza o leitor administrativo (<see cref="CpuSensor"/>).
/// </summary>
public sealed unsafe class LiveMonitor : IDisposable
{
    private readonly Lock _gate = new();
    private readonly double? _baseMhz = Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "~MHz", null) as int?;
    private readonly string? _cpuName = Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString", null) as string;
    private NvidiaThermals? _nvidia;
    private IReadOnlyList<DriveTemperature> _drives = [];
    private long _drivesStamp;
    private Computer? _computer;
    private IHardware? _gpu;
    private bool _gpuTried;
    private nint _query, _performance, _limit, _pagesInput;
    private long[] _idle = [], _busy = [];
    private bool _disposed;

    /// <summary>Origem da temperatura do processador, quando houver.</summary>
    public Func<CpuReading?>? CpuSensor { get; set; }

    /// <param name="includeGpu">Falso reduz o custo quando só CPU e memória interessam.</param>
    public LiveSample Read(bool includeGpu = true, bool includeDrives = false)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            OpenCounters();
            var threads = ReadThreads();
            var collected = _query != 0 && Native.PdhCollectQueryData(_query) == 0;
            var performance = collected ? Counter(_performance) : null;
            var sample = new LiveSample
            {
                CpuPercent = threads.Count > 0 ? threads.Average() : null,
                CpuThreads = threads,
                CpuMhz = _baseMhz * performance / 100,
                CpuPerformanceLimit = collected ? Counter(_limit) : null,
                Memory = ReadMemory(),
                PagesInputPerSecond = collected ? Counter(_pagesInput) : null,
                Drives = includeDrives ? ReadDrives() : [],
            };
            if (CpuSensor?.Invoke() is { } cpu)
            {
                var limit = Thermals.ForProcessor(_cpuName, cpu);
                // No próprio limite o processador reduz a frequência por projeto; sem um limite confiável, nada é afirmado.
                sample = sample with { CpuTemperature = cpu.Temperature, CpuWatts = cpu.Watts, CpuVolts = cpu.Volts, CpuEffectiveMhz = cpu.EffectiveMhz, Fans = cpu.Fans ?? [], BoardTemperature = cpu.BoardCelsius, CpuLimit = limit, CpuThrottling = limit is null ? null : cpu.Temperature >= limit.Celsius - 0.5 };
            }

            return includeGpu ? WithGpu(sample) : sample;
        }
    }

    /// <summary>A temperatura das unidades muda devagar: uma consulta por minuto basta.</summary>
    private IReadOnlyList<DriveTemperature> ReadDrives()
    {
        if (_drivesStamp != 0 && System.Diagnostics.Stopwatch.GetElapsedTime(_drivesStamp) < TimeSpan.FromMinutes(1)) return _drives;
        _drivesStamp = System.Diagnostics.Stopwatch.GetTimestamp();
        return _drives = DriveTemperatureReader.Read();
    }

    public static double? NominalMhz => Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "~MHz", null) as int?;

    public static MemorySample? ReadMemory()
    {
        var info = new Native.PerformanceInformation { Size = (uint)sizeof(Native.PerformanceInformation) };
        if (!Native.GetPerformanceInfo(ref info, info.Size)) return null;
        var page = (long)info.PageSize;
        return new((long)info.PhysicalTotal * page, (long)info.PhysicalAvailable * page, (long)info.SystemCache * page, (long)info.CommitTotal * page, (long)info.CommitLimit * page);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            if (_query != 0) _ = Native.PdhCloseQuery(_query);
            try
            {
                _nvidia?.Dispose();
                _computer?.Close();
            }
            catch (Exception e)
            {
                LocalLog.Error("Encerramento dos sensores.", e);
            }
        }
    }

    private void OpenCounters()
    {
        if (_query != 0 || Native.PdhOpenQuery(0, 0, out _query) != 0) return;
        if (Native.PdhAddEnglishCounter(_query, @"\Processor Information(_Total)\% Processor Performance", 0, out _performance) != 0) _performance = 0;
        if (Native.PdhAddEnglishCounter(_query, @"\Processor Information(_Total)\% Performance Limit", 0, out _limit) != 0) _limit = 0;
        if (Native.PdhAddEnglishCounter(_query, @"\Memory\Pages Input/sec", 0, out _pagesInput) != 0) _pagesInput = 0;
        _ = Native.PdhCollectQueryData(_query); // Contadores de taxa precisam de uma leitura inicial.
    }

    internal static double? Counter(nint counter) =>
        counter != 0 && Native.PdhGetFormattedCounterValue(counter, 0x200 /* PDH_FMT_DOUBLE */, 0, out var value) == 0 && value.Status <= 1 ? value.Double : null;

    private List<double> ReadThreads()
    {
        // SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION: Idle, Kernel (inclui Idle), User, Reserved[2], Reserved.
        const int size = 48;
        var count = Environment.ProcessorCount;
        var buffer = stackalloc byte[size * count];
        if (Native.NtQuerySystemInformation(8, buffer, (uint)(size * count), out _) != 0) return [];
        var idle = new long[count];
        var total = new long[count];
        for (var i = 0; i < count; i++)
        {
            var entry = (long*)(buffer + i * size);
            idle[i] = entry[0];
            total[i] = entry[1] + entry[2];
        }

        var result = new List<double>(count);
        if (_idle.Length == count)
            for (var i = 0; i < count; i++)
            {
                var elapsed = total[i] - _busy[i];
                result.Add(elapsed <= 0 ? 0 : Math.Clamp(100.0 * (1 - (double)(idle[i] - _idle[i]) / elapsed), 0, 100));
            }

        (_idle, _busy) = (idle, total);
        return result;
    }

    private LiveSample WithGpu(LiveSample sample)
    {
        try
        {
            if (!_gpuTried)
            {
                _gpuTried = true;
                _computer = new Computer { IsGpuEnabled = true };
                _computer.Open();
                var gpus = _computer.Hardware.Where(h => h.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel).ToList();
                _gpu = gpus.FirstOrDefault(g => !HardwareProbe.IsIntegrated(g.Name)) ?? gpus.FirstOrDefault();
                if (_gpu?.HardwareType == HardwareType.GpuNvidia) _nvidia = NvidiaThermals.Open(_gpu.Name);
            }

            if (_gpu is null) return sample;
            _gpu.Update();
            double? Sensor(SensorType type, params string[] names) =>
                names.Select(n => _gpu.Sensors.FirstOrDefault(s => s.SensorType == type && s.Name.Equals(n, StringComparison.OrdinalIgnoreCase))?.Value)
                    .FirstOrDefault(v => v is { } f && float.IsFinite(f));
            const double mb = 1024 * 1024;
            var (gpuLimit, gpuThrottling) = _nvidia?.Read() ?? (null, null);
            return sample with
            {
                GpuName = _gpu.Name,
                GpuLimit = gpuLimit,
                GpuThrottling = gpuThrottling,
                GpuPercent = Sensor(SensorType.Load, "GPU Core", "D3D 3D"),
                GpuTemperature = Sensor(SensorType.Temperature, "GPU Core", "GPU Hot Spot") is > 0 and var t ? t : null,
                GpuMhz = Sensor(SensorType.Clock, "GPU Core"),
                GpuMemoryMhz = Sensor(SensorType.Clock, "GPU Memory"),
                GpuWatts = Sensor(SensorType.Power, "GPU Package", "GPU Core", "GPU Power"),
                GpuMemoryUsedBytes = Sensor(SensorType.SmallData, "GPU Memory Used", "D3D Dedicated Memory Used") * mb,
                GpuMemoryTotalBytes = Sensor(SensorType.SmallData, "GPU Memory Total", "D3D Dedicated Memory Total") * mb,
                GpuFanRpm = _gpu.Sensors.FirstOrDefault(s => s.SensorType == SensorType.Fan)?.Value,
            };
        }
        catch (Exception e) // Bibliotecas de fabricantes podem falhar de formas variadas; o restante do monitoramento continua.
        {
            LocalLog.Error("Leitura da GPU desativada após falha.", e);
            _gpu = null;
            return sample;
        }
    }
}
