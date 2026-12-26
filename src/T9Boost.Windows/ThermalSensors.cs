using System.Runtime.InteropServices;
using LibreHardwareMonitor.Hardware;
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
/// Sensores do processador. Roda somente no processo administrativo e depende do driver PawnIO, instalado pelo usuário ou, com a
/// autorização dele, por <see cref="CpuDriverInstaller"/>.
/// </summary>
public static class CpuSensors
{
    /// <summary>Leituras seguidas sem resposta até concluir que o processador não informa a temperatura.</summary>
    private const int MaximumSilence = 15;

    public static bool IsDriverInstalled => CpuDriverInstaller.Status == CpuDriverStatus.Ready;

    /// <summary>Cria a tarefa que abre o leitor desta mesma pasta para o usuário do outro lado do canal.</summary>
    public static void AllowWithoutPrompt(Microsoft.Win32.SafeHandles.SafePipeHandle pipe) => SensorTask.Create(PipePeer.User(pipe), Path.GetDirectoryName(Environment.ProcessPath)!);

    /// <summary>Envia uma leitura por segundo até o canal ser fechado por quem pediu.</summary>
    public static void Stream(Action<CpuReading?> send)
    {
        if (!IsDriverInstalled) throw new InvalidOperationException("O driver PawnIO não está instalado.");
        var computer = new Computer { IsCpuEnabled = true };
        try
        {
            computer.Open();
            var cpu = computer.Hardware.FirstOrDefault(h => h.HardwareType == HardwareType.Cpu) ?? throw new InvalidOperationException("O processador não foi reconhecido.");
            var (answered, silent) = (false, 0);
            var board = OpenBoard(computer);
            (IReadOnlyList<FanReading>? Fans, double? Celsius) boardReading = default;
            for (long turn = 0; ; turn++)
            {
                cpu.Update();
                if (board is not null && turn % 3 == 0) boardReading = ReadBoard(ref board); // Ventoinhas mudam devagar.
                var reading = Read(Values(cpu)) is { } r ? r with { Fans = boardReading.Fans, BoardCelsius = boardReading.Celsius } : null;
                answered |= reading is not null;
                if (!answered && ++silent == MaximumSilence) throw new InvalidOperationException("O driver está ativo, mas este processador não informou a temperatura.");
                send(reading);
                Thread.Sleep(1000);
            }
        }
        finally
        {
            computer.Close();
        }
    }

    /// <summary>Os sensores da placa-mãe são um complemento: sem eles, a temperatura do processador continua.</summary>
    private static IHardware? OpenBoard(Computer computer)
    {
        try
        {
            computer.IsMotherboardEnabled = true;
            return computer.Hardware.FirstOrDefault(h => h.HardwareType == HardwareType.Motherboard) is { SubHardware.Length: > 0 } board ? board : null;
        }
        catch (Exception e)
        {
            LocalLog.Error("Sensores da placa-mãe.", e);
            return null;
        }
    }

    private static (IReadOnlyList<FanReading>? Fans, double? Celsius) ReadBoard(ref IHardware? board)
    {
        try
        {
            var values = new List<SensorValue>();
            foreach (var part in board!.SubHardware)
            {
                part.Update();
                values.AddRange(Values(part));
            }

            return ReadBoard(values);
        }
        catch (Exception e)
        {
            LocalLog.Error("Leitura da placa-mãe desativada após falha.", e);
            board = null;
            return default;
        }
    }

    internal readonly record struct SensorValue(SensorType Type, string Name, double Value);

    internal static List<SensorValue> Values(IHardware hardware) => Values(hardware.Sensors);

    internal static List<SensorValue> Values(IEnumerable<ISensor> sensors) =>
        [.. sensors.Where(s => s.Value is { } v && float.IsFinite(v)).Select(s => new SensorValue(s.SensorType, s.Name, s.Value!.Value))];

    internal static (IReadOnlyList<FanReading>? Fans, double? Celsius) ReadBoard(IReadOnlyList<SensorValue> sensors)
    {
        // Um conector vazio informa 0. Só o da ventoinha do processador aparece parado, porque isso interessa.
        var fans = sensors.Where(s => s.Type == SensorType.Fan && s.Value is >= 0 and < 20000).Select(s => new FanReading(s.Name, Math.Round(s.Value), s.Name == "CPU Fan")).Where(f => f.Rpm > 0 || f.IsProcessor).ToList();
        var celsius = sensors.Where(s => s is { Type: SensorType.Temperature, Name: "System" or "Motherboard" or "Mainboard", Value: > 0 and < 110 }).Select(s => (double?)s.Value).FirstOrDefault();
        return (fans.Count > 0 ? fans : null, celsius);
    }

    internal static CpuReading? Read(IReadOnlyList<SensorValue> sensors)
    {
        const string distance = " Distance to TjMax";
        double? Find(SensorType type, double minimum, double maximum, params ReadOnlySpan<string> names)
        {
            foreach (var name in names)
                foreach (var s in sensors)
                    if (s.Type == type && s.Name == name && s.Value > minimum && s.Value < maximum) return s.Value;
            return null;
        }

        if (Find(SensorType.Temperature, 0, 130, "CPU Package", "Core (Tctl/Tdie)", "Core (Tdie)", "Core (Tctl)", "Core Max") is not { } value) return null;
        var limit = sensors.Where(s => s.Type == SensorType.Temperature && s.Name.EndsWith(distance, StringComparison.Ordinal)).Select(s => Find(SensorType.Temperature, 0, 130, s.Name[..^distance.Length]) + s.Value).FirstOrDefault(v => v is not null);
        return new(value, limit is null ? null : Math.Round(limit.Value), Find(SensorType.Power, 0, 2000, "CPU Package", "Package"))
        {
            Volts = Find(SensorType.Voltage, 0.1, 2.5, "Core (SVI2 TFN)", "CPU Core"), EffectiveMhz = Find(SensorType.Clock, 0, 10000, "Cores (Average Effective)"),
        };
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
    private volatile bool _taskFailed, _lent;

    public CpuSensorState State { get; private set; }

    /// <summary>Motivo da última falha, pronto para o usuário.</summary>
    public string? Error { get; private set; }

    /// <summary>Por que a leitura vai continuar pedindo autorização, embora o usuário tenha escolhido o contrário.</summary>
    public string? Notice { get; private set; }

    /// <summary>As próximas leituras começam sem o aviso do Windows.</summary>
    public bool StartsWithoutPrompt => Permission == CpuPermission.Ready;

    public CpuPermission Permission => _taskFailed ? CpuPermission.Missing : SensorTask.Check(Path.GetDirectoryName(runner.ExecutablePath)!);

    /// <summary>Etapa da instalação em andamento.</summary>
    public string? Step { get; private set; }

    public event Action? Changed;

    /// <summary>Uma leitura antiga não é repetida como se fosse atual.</summary>
    public CpuReading? Current => _last is { } last && System.Diagnostics.Stopwatch.GetElapsedTime(last.Stamp) < TimeSpan.FromSeconds(5) ? last.Reading : null;

    public void Start() => Begin(ElevatedOperation.CpuSensors, []);

    /// <summary>Só com a autorização guardada no Windows. Se ela falhar, a leitura não começa, e nenhum aviso aparece sozinho.</summary>
    public void StartSilently() => Begin(ElevatedOperation.CpuSensors, [], mayAsk: false);

    /// <summary>Instala o driver, se faltar, e começa a ler, tudo com uma única autorização. Termina na primeira leitura ou na falha.</summary>
    /// <param name="automatic">Também dispensa o aviso do Windows nas próximas vezes.</param>
    public Task<CpuSensorState> InstallAsync(bool automatic) => BeginAsync(ElevatedOperation.CpuDriverInstall, automatic ? [ElevatedProtocol.Automatic] : []);

    /// <summary>Como <see cref="Start"/>, mas espera a primeira leitura ou a falha.</summary>
    public Task<CpuSensorState> StartAsync() => BeginAsync(ElevatedOperation.CpuSensors, []);

    private async Task<CpuSensorState> BeginAsync(ElevatedOperation operation, IReadOnlyList<string> rules)
    {
        await _run.ConfigureAwait(false);
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Check()
        {
            if (State != CpuSensorState.Starting) ended.TrySetResult();
        }

        Changed += Check;
        try
        {
            Begin(operation, rules);
            Check();
            await ended.Task.ConfigureAwait(false);
            return State;
        }
        finally
        {
            Changed -= Check;
        }
    }

    /// <summary>O Fan Boost vai ler os sensores: este leitor sai de cena, e as leituras passam a chegar por <see cref="Feed"/>.</summary>
    internal Task LendAsync()
    {
        _lent = true;
        return StopAsync();
    }

    internal void Feed(CpuReading? reading)
    {
        if (reading is null) return;
        _last = (reading, System.Diagnostics.Stopwatch.GetTimestamp());
        if (State != CpuSensorState.Running) Set(CpuSensorState.Running);
    }

    /// <summary>O Fan Boost terminou. Quem quiser a temperatura começa a leitura de novo.</summary>
    internal void TakeBack()
    {
        if (!_lent) return;
        _lent = false;
        _last = null;
        Set(CpuSensorState.Off);
    }

    /// <summary>As leituras vêm do Fan Boost.</summary>
    public bool IsLent => _lent;

    /// <summary>Para e espera o processo administrativo soltar o driver.</summary>
    public async Task StopAsync()
    {
        Stop();
        await _run.ConfigureAwait(false);
    }

    private void Begin(ElevatedOperation operation, IReadOnlyList<string> rules, bool mayAsk = true)
    {
        CancellationTokenSource stop;
        lock (_gate)
        {
            if (_lent || _stop is not null || operation == ElevatedOperation.CpuSensors && !CpuSensors.IsDriverInstalled) return;
            stop = _stop = new();
        }

        (Error, Step, Notice) = (null, null, null);
        Set(CpuSensorState.Starting);
        _run = RunAsync(stop, operation, rules, mayAsk);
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

    private async Task RunAsync(CancellationTokenSource stop, ElevatedOperation operation, IReadOnlyList<string> rules, bool mayAsk)
    {
        var result = CpuSensorState.Off;
        try
        {
            result = await ReadAsync(stop.Token, operation, rules, mayAsk).ConfigureAwait(false);
        }
        catch (ElevationDeclinedException)
        {
            result = CpuSensorState.Declined;
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // Desligado pelo usuário ou encerramento.
        }
        catch (Exception e)
        {
            LocalLog.Error("Leitura da temperatura do processador.", e);
            Error = e is InvalidOperationException ? e.Message : "O leitor não respondeu. Os detalhes estão no registro local.";
            result = CpuSensorState.Failed;
        }

        lock (_gate)
            if (_stop == stop) _stop = null;
        stop.Dispose();
        if (_lent) return;
        (_last, Step) = (null, null);
        Set(result);
    }

    /// <summary>
    /// Lê até ser cancelado. Com a autorização guardada, um leitor que demora a abrir, cai ou para depois de o PC acordar é aberto de novo,
    /// sempre sem aviso. Sem ela, uma queda termina a leitura: um pedido de administrador não pode surgir sozinho sobre um jogo.
    /// </summary>
    private async Task<CpuSensorState> ReadAsync(CancellationToken stop, ElevatedOperation operation, IReadOnlyList<string> rules, bool mayAsk)
    {
        for (var failures = 0; ;)
        {
            var silent = operation == ElevatedOperation.CpuSensors && await IsAllowedAsync(stop).ConfigureAwait(false);
            if (!silent && !mayAsk) return CpuSensorState.Declined;
            LocalLog.Info(silent ? "Leitor de temperatura iniciado pela tarefa, sem aviso." : "Leitor de temperatura aguardando autorização.");
            var (explained, since) = (false, System.Diagnostics.Stopwatch.GetTimestamp());
            Exception problem;
            try
            {
                await Task.Run(() => runner.RunAsync(operation, rules, false, new Steps(this), stop, message =>
                {
                    if (message.Error is { } error)
                    {
                        explained = true;
                        throw new InvalidOperationException(error);
                    }

                    if (message.Notice is { } notice) Notice = notice;
                    if (message.Cpu is not { } reading) return;
                    _last = (reading, System.Diagnostics.Stopwatch.GetTimestamp());
                    if (State == CpuSensorState.Running) return;
                    if (operation == ElevatedOperation.CpuDriverInstall) _taskFailed = false; // A tarefa acaba de ser refeita, antes desta leitura.
                    Set(CpuSensorState.Running);
                }, withoutPrompt: silent), stop).ConfigureAwait(false);
                stop.ThrowIfCancellationRequested();
                problem = new InvalidOperationException("O leitor de temperatura foi interrompido.");
            }
            catch (Exception e) when (e is not ElevationDeclinedException && !stop.IsCancellationRequested)
            {
                problem = e;
            }

            var answered = State == CpuSensorState.Running;
            if (operation == ElevatedOperation.CpuDriverInstall && answered)
            {
                // A primeira leitura, autorizada na hora, já pode ter deixado a autorização guardada para esta retomada.
                (operation, rules, mayAsk) = (ElevatedOperation.CpuSensors, [], false);
            }

            if (!silent && (!answered || !StartsWithoutPrompt)) throw problem;
            mayAsk = false;
            failures = answered && System.Diagnostics.Stopwatch.GetElapsedTime(since) > TimeSpan.FromMinutes(1) ? 1 : failures + 1;
            if (CpuStartPolicy.RetryAfter(failures, explained, TimeSpan.FromMilliseconds(Environment.TickCount64)) is not { } wait)
            {
                if (explained) throw problem;
                LocalLog.Error("A tarefa do leitor de temperatura não respondeu.", problem);
                _taskFailed = true; // O próximo clique pede autorização e refaz a tarefa.
                return CpuSensorState.Declined;
            }

            LocalLog.Warn($"Leitor de temperatura: {problem.Message} Nova tentativa, sem aviso, em {wait.TotalSeconds:0} s.");
            _last = null;
            Step = "Aguardando a primeira leitura.";
            Set(CpuSensorState.Starting);
            await Task.Delay(wait, stop).ConfigureAwait(false);
        }
    }

    /// <summary>Logo depois de ligar o PC, o Agendador do Windows pode demorar a responder: espera por ele em vez de pedir autorização de novo.</summary>
    private async Task<bool> IsAllowedAsync(CancellationToken stop)
    {
        for (var i = 0; ; i++)
        {
            var permission = await Task.Run(() => Permission, stop).ConfigureAwait(false);
            if (permission != CpuPermission.Unknown || i == 15) return permission == CpuPermission.Ready;
            await Task.Delay(TimeSpan.FromSeconds(2), stop).ConfigureAwait(false);
        }
    }

    private sealed class Steps(CpuSensorSession session) : IProgress<string>
    {
        public void Report(string value)
        {
            session.Step = value;
            session.Changed?.Invoke();
        }
    }

    private void Set(CpuSensorState state)
    {
        State = state;
        Changed?.Invoke();
    }
}
