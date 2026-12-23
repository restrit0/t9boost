using System.Runtime.InteropServices;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.PawnIo;
using T9Boost.Core.Common;
using T9Boost.Core.Performance;

namespace T9Boost.Windows;

/// <summary>
/// Limites térmicos e motivo de redução de desempenho informados pela NVML, a biblioteca oficial de gerenciamento da NVIDIA
/// instalada com o driver. Somente leitura. Em outras marcas, os valores não estão disponíveis.
/// </summary>
internal sealed unsafe class NvidiaThermals : IDisposable
{
    private const int ThresholdSlowdown = 1, ThresholdMaximum = 3;
    private const ulong SoftwareThermalSlowdown = 0x20, HardwareThermalSlowdown = 0x40;

    private readonly nint _library;
    private readonly nint _device;
    private readonly delegate* unmanaged<nint, ulong*, int> _reasons;
    private readonly ThermalLimit? _limit;

    private NvidiaThermals(nint library, nint device)
    {
        (_library, _device) = (library, device);
        if (NativeLibrary.TryGetExport(library, "nvmlDeviceGetCurrentClocksThrottleReasons", out var reasons)) _reasons = (delegate* unmanaged<nint, ulong*, int>)reasons;
        _limit = Threshold(ThresholdMaximum) ?? Threshold(ThresholdSlowdown) ?? Margin();
    }

    /// <returns>Nulo quando não há driver NVIDIA ou a placa não foi encontrada.</returns>
    public static NvidiaThermals? Open(string gpuName)
    {
        if (!NativeLibrary.TryLoad(Path.Combine(Environment.SystemDirectory, "nvml.dll"), out var library)) return null;
        try
        {
            if (NativeLibrary.TryGetExport(library, "nvmlInit_v2", out var init) && ((delegate* unmanaged<int>)init)() == 0
                && NativeLibrary.TryGetExport(library, "nvmlDeviceGetCount_v2", out var countOf) && NativeLibrary.TryGetExport(library, "nvmlDeviceGetHandleByIndex_v2", out var handleOf)
                && NativeLibrary.TryGetExport(library, "nvmlDeviceGetName", out var nameOf))
            {
                uint count = 0;
                if (((delegate* unmanaged<uint*, int>)countOf)(&count) != 0) return null;
                var name = stackalloc byte[128];
                for (uint i = 0; i < count; i++)
                {
                    nint device = 0;
                    if (((delegate* unmanaged<uint, nint*, int>)handleOf)(i, &device) != 0) continue;
                    var matches = ((delegate* unmanaged<nint, byte*, uint, int>)nameOf)(device, name, 128) == 0
                        && gpuName.Contains((Marshal.PtrToStringUTF8((nint)name) ?? "?").Replace("NVIDIA ", ""), StringComparison.OrdinalIgnoreCase);
                    if (matches || count == 1) return new(library, device);
                }
            }
        }
        catch (Exception e)
        {
            LocalLog.Error("Limites térmicos da NVIDIA.", e);
        }

        NativeLibrary.Free(library);
        return null;
    }

    public (ThermalLimit? Limit, bool? Throttling) Read()
    {
        ulong reasons = 0;
        return (_limit, _reasons != null && _reasons(_device, &reasons) == 0 ? (reasons & (SoftwareThermalSlowdown | HardwareThermalSlowdown)) != 0 : null);
    }

    public void Dispose()
    {
        if (NativeLibrary.TryGetExport(_library, "nvmlShutdown", out var shutdown)) _ = ((delegate* unmanaged<int>)shutdown)();
        NativeLibrary.Free(_library);
    }

    private ThermalLimit? Threshold(int kind)
    {
        uint celsius = 0;
        return NativeLibrary.TryGetExport(_library, "nvmlDeviceGetTemperatureThreshold", out var get)
            && ((delegate* unmanaged<nint, int, uint*, int>)get)(_device, kind, &celsius) == 0 ? Plausible(celsius) : null;
    }

    /// <summary>Nas gerações mais novas o driver informa a distância até a redução de desempenho, não o limite.</summary>
    private ThermalLimit? Margin()
    {
        var margin = stackalloc int[2];
        margin[0] = 8 | (1 << 24); // Tamanho e versão 1 da estrutura.
        uint celsius = 0;
        return NativeLibrary.TryGetExport(_library, "nvmlDeviceGetMarginTemperature", out var get) && NativeLibrary.TryGetExport(_library, "nvmlDeviceGetTemperature", out var now)
            && ((delegate* unmanaged<nint, int*, int>)get)(_device, margin) == 0 && ((delegate* unmanaged<nint, int, uint*, int>)now)(_device, 0, &celsius) == 0 ? Plausible(celsius + margin[1]) : null;
    }

    private static ThermalLimit? Plausible(double celsius) => celsius is >= 60 and <= 120 ? new(celsius, "Informado pelo driver da NVIDIA para esta placa") : null;
}

/// <summary>Temperatura das unidades pela consulta de armazenamento do Windows, que não exige administrador. Muitas unidades SATA não respondem.</summary>
public static unsafe class DriveTemperatureReader
{
    private const uint QueryProperty = 0x2D1400; // IOCTL_STORAGE_QUERY_PROPERTY
    private const uint DeviceProperty = 0, TemperatureProperty = 52;

    public static IReadOnlyList<DriveTemperature> Read()
    {
        var result = new List<DriveTemperature>();
        var buffer = stackalloc byte[1024];
        for (var i = 0; i < 16; i++)
        {
            // Acesso zero: permite consultar propriedades, não ler nem gravar a unidade.
            using var drive = Native.CreateFile($@"\\.\PhysicalDrive{i}", 0, 3, 0, 3, 0, 0);
            if (drive.IsInvalid || !Query(drive, TemperatureProperty, buffer, 1024)) continue;
            // STORAGE_TEMPERATURE_DATA_DESCRIPTOR: limites nos deslocamentos 8 e 10, quantidade em 12, leituras a partir de 24.
            if (*(ushort*)(buffer + 12) == 0) continue;
            double celsius = *(short*)(buffer + 26), critical = *(short*)(buffer + 8), warning = *(short*)(buffer + 10);
            if (celsius is <= 0 or > 120) continue;
            var name = $"Unidade {i}";
            if (Query(drive, DeviceProperty, buffer, 1024) && *(uint*)(buffer + 16) is > 0 and < 1000 and var offset)
                name = Marshal.PtrToStringAnsi((nint)(buffer + offset))?.Trim() is { Length: > 0 } product ? product : name;
            result.Add(new(name, celsius, warning is > 40 and < 120 ? warning : null, critical is > 40 and < 130 ? critical : null));
        }

        return result;
    }

    private static bool Query(Microsoft.Win32.SafeHandles.SafeFileHandle drive, uint property, byte* output, uint length)
    {
        new Span<byte>(output, (int)length).Clear();
        var query = stackalloc uint[3] { property, 0, 0 };
        return Native.DeviceIoControl(drive, QueryProperty, query, 12, output, length, out var returned, 0) && returned >= 24;
    }
}

/// <summary>
/// Sensores do processador. Roda somente no processo administrativo e depende do driver PawnIO, assinado e instalado pelo próprio usuário:
/// o T9Boost não distribui nem instala drivers.
/// </summary>
public static class CpuSensors
{
    /// <summary>As versões anteriores eram recusadas por alguns sistemas anticheat.</summary>
    public static readonly Version MinimumDriver = new(2, 1, 0);

    public static bool IsDriverInstalled => PawnIo.IsInstalled && PawnIo.Version >= MinimumDriver;

    /// <summary>Envia uma leitura por segundo até o canal ser fechado por quem pediu.</summary>
    public static void Stream(Action<CpuReading?> send)
    {
        if (!IsDriverInstalled) throw new InvalidOperationException("O driver PawnIO não está instalado.");
        var computer = new Computer { IsCpuEnabled = true };
        try
        {
            computer.Open();
            var cpu = computer.Hardware.FirstOrDefault(h => h.HardwareType == HardwareType.Cpu) ?? throw new InvalidOperationException("O processador não foi reconhecido.");
            while (true)
            {
                cpu.Update();
                send(Read([.. cpu.Sensors.Where(s => s.Value is { } v && float.IsFinite(v)).Select(s => (s.SensorType == SensorType.Temperature, s.SensorType == SensorType.Power, s.Name, (double)s.Value!.Value))]));
                Thread.Sleep(1000);
            }
        }
        finally
        {
            computer.Close();
        }
    }

    internal static CpuReading? Read(IReadOnlyList<(bool Temperature, bool Power, string Name, double Value)> sensors)
    {
        const string distance = " Distance to TjMax";
        double? Temperature(string name) => sensors.Where(s => s.Temperature && s.Name == name && s.Value is > 0 and < 130).Select(s => (double?)s.Value).FirstOrDefault();
        var value = Temperature("CPU Package") ?? Temperature("Core (Tctl/Tdie)") ?? Temperature("Core (Tdie)") ?? Temperature("Core (Tctl)") ?? Temperature("Core Max");
        if (value is null) return null;
        var limit = sensors.Where(s => s.Temperature && s.Name.EndsWith(distance, StringComparison.Ordinal)).Select(s => Temperature(s.Name[..^distance.Length]) + s.Value).FirstOrDefault(v => v is not null);
        return new(value.Value, limit is null ? null : Math.Round(limit.Value), sensors.Where(s => s.Power && s.Name is "CPU Package" or "Package").Select(s => (double?)s.Value).FirstOrDefault());
    }
}

public enum CpuSensorState
{
    Off,
    Starting,
    Running,
    Declined,
    Failed,
}

/// <summary>Mantém o leitor administrativo do processador enquanto o usuário quiser, com uma única autorização por sessão do T9Boost.</summary>
public sealed class CpuSensorSession(ElevatedRunner runner) : IDisposable
{
    private readonly Lock _gate = new();
    private CancellationTokenSource? _stop;
    private Task _run = Task.CompletedTask;
    private (CpuReading Reading, long Stamp)? _last;

    public CpuSensorState State { get; private set; }
    public event Action? Changed;

    /// <summary>Uma leitura antiga não é repetida como se fosse atual.</summary>
    public CpuReading? Current => _last is { } last && System.Diagnostics.Stopwatch.GetElapsedTime(last.Stamp) < TimeSpan.FromSeconds(5) ? last.Reading : null;

    public void Start()
    {
        CancellationTokenSource stop;
        lock (_gate)
        {
            if (_stop is not null || !CpuSensors.IsDriverInstalled) return;
            stop = _stop = new();
        }

        Set(CpuSensorState.Starting);
        _run = RunAsync(stop);
    }

    public void Stop()
    {
        lock (_gate)
        {
            _stop?.Cancel();
            _stop = null;
        }
    }

    public void Dispose()
    {
        Stop();
        _run.Wait(TimeSpan.FromSeconds(4));
    }

    private async Task RunAsync(CancellationTokenSource stop)
    {
        var result = CpuSensorState.Off;
        try
        {
            await Task.Run(() => runner.RunAsync(ElevatedOperation.CpuSensors, [], false, null, stop.Token, message =>
            {
                if (message.Error is { } error) throw new InvalidOperationException(error);
                if (message.Cpu is not { } reading) return;
                _last = (reading, System.Diagnostics.Stopwatch.GetTimestamp());
                if (State != CpuSensorState.Running) Set(CpuSensorState.Running);
            })).ConfigureAwait(false);
        }
        catch (ElevationDeclinedException)
        {
            result = CpuSensorState.Declined;
        }
        catch (OperationCanceledException)
        {
            // Desligado pelo usuário ou encerramento.
        }
        catch (Exception e)
        {
            LocalLog.Error("Leitura da temperatura do processador.", e);
            result = CpuSensorState.Failed;
        }

        lock (_gate)
            if (_stop == stop) _stop = null;
        stop.Dispose();
        _last = null;
        Set(result);
    }

    private void Set(CpuSensorState state)
    {
        State = state;
        Changed?.Invoke();
    }
}
