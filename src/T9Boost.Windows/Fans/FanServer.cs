using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using LibreHardwareMonitor.Hardware;
using T9Boost.Core.Fans;
using T9Boost.Core.Performance;

namespace T9Boost.Windows.Fans;

/// <summary>Leituras que o controle precisa, em uma passada só pelos sensores.</summary>
internal sealed record FanReadings(CpuReading? Cpu, double? Load, ThermalLimit? Limit);

/// <summary>
/// Lado administrativo do Fan Boost. Lê a temperatura e decide a velocidade sozinho, sem depender da janela do T9Boost: pelo canal chegam
/// só perfis conferidos por <see cref="FanCommand.IsValid"/>. Quando o canal fecha, por qualquer motivo, tudo volta para a BIOS.
/// </summary>
public static class FanServer
{
    private const int MaximumLine = 32 * 1024, MaximumFailures = 5;
    private static FanServerLoop? _active;

    public static void Run(NamedPipeClientStream pipe, Action<ElevatedMessage> send)
    {
        if (!CpuSensors.IsDriverInstalled) throw new InvalidOperationException("O driver PawnIO não está instalado.");
        var computer = new Computer(new BoardFans.SafeStart()) { IsCpuEnabled = true, IsMotherboardEnabled = true };
        try
        {
            computer.Open();
            var cpu = computer.Hardware.FirstOrDefault(h => h.HardwareType == HardwareType.Cpu) ?? throw new InvalidOperationException("O processador não foi reconhecido.");
            var board = computer.Hardware.FirstOrDefault(h => h.HardwareType == HardwareType.Motherboard) is { SubHardware.Length: > 0 } found ? found : throw new InvalidOperationException("O controlador de ventoinhas desta placa-mãe não foi reconhecido. Use a BIOS para ajustar as ventoinhas.");
            var fans = new BoardFans(board);
            for (var i = 0; ; i++)
            {
                cpu.Update();
                if (CpuSensors.Read(CpuSensors.Values(cpu)) is not null) break;
                if (i == 10) throw new InvalidOperationException("Este processador não informou a temperatura, e sem ela as ventoinhas não podem ser controladas com segurança.");
                Thread.Sleep(1000);
            }

            using var guardian = new FanGuardian.Watch();
            using var reader = new StreamReader(pipe, leaveOpen: true);
            using var loop = new FanServerLoop(fans, () => Read(cpu, fans), send, guardian.Cover, () => FanConflicts.Find(Process.GetProcesses().Select(Name)), TimeSpan.FromSeconds(1));
            using var power = new SleepNotice(loop);
            loop.Run(reader);
        }
        finally
        {
            computer.Close(); // Segunda devolução, feita pela própria biblioteca.
        }
    }

    private static string Name(Process process)
    {
        using (process) return process.ProcessName;
    }

    private static FanReadings Read(IHardware cpu, BoardFans board)
    {
        cpu.Update();
        var values = CpuSensors.Values(cpu);
        var (fans, celsius) = CpuSensors.ReadBoard(CpuSensors.Values(board.Sensors));
        var reading = CpuSensors.Read(values) is { } r ? r with { Fans = fans, BoardCelsius = celsius } : null;
        return new(reading, values.Where(v => v is { Type: SensorType.Load, Name: "CPU Total" }).Select(v => (double?)v.Value).FirstOrDefault(), Thermals.ForProcessor(cpu.Name, reading));
    }

    /// <summary>Suspensão e retorno, pela notificação documentada do Windows que não exige janela.</summary>
    private sealed unsafe class SleepNotice : IDisposable
    {
        private readonly nint _registration;

        public SleepNotice(FanServerLoop loop)
        {
            _active = loop;
            var parameters = new Native.SuspendResumeParameters { Callback = &OnPower };
            if (Native.PowerRegisterSuspendResumeNotification(2 /* DEVICE_NOTIFY_CALLBACK */, &parameters, out _registration) != 0) _registration = 0; // Sem o aviso, o motor percebe o intervalo e reescreve.
        }

        public void Dispose()
        {
            if (_registration != 0) _ = Native.PowerUnregisterSuspendResumeNotification(_registration);
            _active = null;
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static uint OnPower(nint context, uint type, nint setting)
        {
            try
            {
                if (type == 4 /* PBT_APMSUSPEND */) _active?.Suspend();
                else if (type is 7 or 18 /* PBT_APMRESUMESUSPEND e PBT_APMRESUMEAUTOMATIC */) _active?.Resume();
            }
            catch (Exception)
            {
                // Uma exceção não pode atravessar para o Windows. Na volta, o motor confere e reescreve tudo.
            }

            return 0;
        }
    }

    internal static FanCommand? Parse(string line, double? limit)
    {
        if (line.Length > MaximumLine) return null;
        try
        {
            return JsonSerializer.Deserialize(line, ElevatedJson.Default.FanCommand) is { } command && command.IsValid(limit) ? command : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>O ciclo em si, separado do hardware para ser testado.</summary>
    internal sealed class FanServerLoop(IFanHardware hardware, Func<FanReadings> read, Action<ElevatedMessage> send, Action<IReadOnlyList<string>> cover, Func<IReadOnlyList<FanConflicts.Conflict>> conflicts, TimeSpan interval) : IDisposable
    {
        private static readonly TimeSpan GraphicsLife = TimeSpan.FromSeconds(15), ConflictInterval = TimeSpan.FromSeconds(30);
        private readonly Lock _gate = new();
        private readonly FanEngine _engine = new(hardware);
        private readonly ConcurrentQueue<string> _pending = new();
        private readonly AutoResetEvent _wake = new(false);
        private volatile bool _closed;
        private bool _observed;
        private Task _sending = Task.CompletedTask;
        private (double Celsius, long Stamp)? _graphics;
        private long _conflictStamp;
        private double? _limit;

        /// <summary>Termina quando a entrada fecha ou o canal cai, e devolve o controle antes de sair, inclusive em uma falha.</summary>
        public void Run(TextReader commands)
        {
            var reading = new Thread(() =>
            {
                try
                {
                    while (commands.ReadLine() is { } line)
                    {
                        _pending.Enqueue(line);
                        _wake.Set();
                    }
                }
                catch (Exception e) when (e is IOException or ObjectDisposedException)
                {
                    // Canal fechado.
                }

                _closed = true;
                try
                {
                    _wake.Set();
                }
                catch (ObjectDisposedException)
                {
                    // O ciclo já terminou.
                }
            }) { IsBackground = true, Name = "Pedidos do Fan Boost" };
            reading.Start();
            var failures = 0;
            try
            {
                while (!_closed)
                {
                    var stamp = Stopwatch.GetTimestamp();
                    try
                    {
                        Turn();
                        failures = 0;
                    }
                    catch (Exception) when (++failures < MaximumFailures)
                    {
                        // Uma leitura pode falhar sozinha. Se insistir, a exceção segue e o controle volta para a BIOS.
                    }

                    var left = interval - Stopwatch.GetElapsedTime(stamp);
                    if (left > TimeSpan.Zero && (_pending.IsEmpty || failures > 0)) _wake.WaitOne(left);
                }
            }
            finally
            {
                lock (_gate) _engine.ReleaseAll(Pause);
            }
        }

        public void Suspend()
        {
            lock (_gate) _engine.Suspend(Pause);
        }

        public void Resume()
        {
            lock (_gate) _engine.Resume();
        }

        public void Dispose() => _wake.Dispose();

        private void Pause() => Thread.Sleep(TimeSpan.FromTicks(Math.Min(interval.Ticks, TimeSpan.TicksPerMillisecond * 250)));

        private void Turn()
        {
            var readings = read();
            _limit = readings.Limit?.Celsius;
            CoolingStatus status;
            lock (_gate)
            {
                // A primeira volta só observa: o vigia precisa conhecer os conectores antes da primeira escrita.
                while (_observed && _pending.TryDequeue(out var line))
                    if (Parse(line, _limit) is { } command) Accept(command);
                if (_engine.Targets.Count > 0 && (_conflictStamp == 0 || Stopwatch.GetElapsedTime(_conflictStamp) > ConflictInterval))
                {
                    _conflictStamp = Stopwatch.GetTimestamp();
                    if (conflicts().FirstOrDefault(c => c.Blocks) is { } other) _engine.Stop($"{other.Name} está aberto e também controla as ventoinhas. O controle do T9Boost parou para os dois não disputarem.");
                }

                cover(_engine.Targets);
                double? graphics = _graphics is { } g && Stopwatch.GetElapsedTime(g.Stamp) < GraphicsLife ? g.Celsius : null;
                status = _engine.Tick(new(readings.Cpu?.Temperature, readings.Cpu?.BoardCelsius, graphics, readings.Load, readings.Cpu?.Watts, _limit), DateTime.UtcNow);
            }

            _observed = true;
            Report(new() { Cpu = readings.Cpu, Cooling = status });
        }

        /// <summary>Um T9Boost travado não pode segurar o ciclo: enquanto o envio anterior não termina, os seguintes são descartados.</summary>
        private void Report(ElevatedMessage message)
        {
            if (!_sending.IsCompleted) return;
            _sending = Task.Run(() =>
            {
                try
                {
                    send(message);
                }
                catch (Exception e) when (e is IOException or ObjectDisposedException)
                {
                    _closed = true;
                }
            });
        }

        private void Accept(FanCommand command)
        {
            switch (command.Request)
            {
                case FanRequest.Plan: _engine.Apply(command.Plan); break;
                case FanRequest.Release:
                    _engine.EndTurbo();
                    _engine.EndTest();
                    _engine.Apply(null);
                    break;
                case FanRequest.Turbo: _engine.Turbo(command.Fans!, command.Minutes is { } minutes ? DateTime.UtcNow.AddMinutes(minutes) : null, DateTime.UtcNow); break;
                case FanRequest.EndTurbo: _engine.EndTurbo(); break;
                case FanRequest.Test: _engine.Test(command.Fans!, command.Value!.Value); break;
                case FanRequest.EndTest: _engine.EndTest(); break;
                case FanRequest.Graphics: _graphics = (command.Value!.Value, Stopwatch.GetTimestamp()); break;
            }

            if (command.Request is FanRequest.Plan or FanRequest.Turbo) _conflictStamp = 0; // Confere antes de assumir.
        }
    }
}
