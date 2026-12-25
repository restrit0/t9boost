using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;
using LibreHardwareMonitor.Hardware;
using T9Boost.Core.Fans;
using T9Boost.Core.Performance;
using T9Boost.Windows.Fans;

namespace T9Boost.Windows.Tests;

/// <summary>
/// Ciclo administrativo do Fan Boost sobre um controlador simulado, com canal e processos reais. As ventoinhas de verdade dependem do
/// computador do usuário: ver TESTING.md.
/// </summary>
public sealed class FanTests
{
    private const string Cpu = "/lpc/teste/0/control/0", Case = "/lpc/teste/0/control/1";
    private static readonly TimeSpan Fast = TimeSpan.FromMilliseconds(20);

    private sealed class Harness : IDisposable
    {
        private readonly NamedPipeServerStream _server;
        private readonly NamedPipeClientStream _client;
        private readonly StreamWriter _commands;
        private readonly Task _run;
        public readonly FakeFans Board = new FakeFans().Add(Cpu, "CPU Fan").Add(Case, "System Fan #1");
        public readonly ConcurrentQueue<IReadOnlyList<string>> Covered = new();
        public volatile CoolingStatus? Last;
        public double? Temperature = 50;
        public bool Fails, Stuck;
        public IReadOnlyList<FanConflicts.Conflict> Conflicts = [];
        public readonly FanServer.FanServerLoop Loop;

        public Harness()
        {
            var name = "T9Boost-teste-" + Guid.NewGuid().ToString("N");
            _server = new(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
            _client = new(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
            _client.Connect(5000);
            _server.WaitForConnection();
            _commands = new StreamWriter(_server, leaveOpen: true) { AutoFlush = true };
            Loop = new(Board, () => Fails ? throw new InvalidOperationException("falha simulada") : new(Temperature is { } t ? new CpuReading(t, null, 60) : null, 20, new(90, "teste")),
                m =>
                {
                    while (Stuck) Thread.Sleep(20);
                    Last = m.Cooling;
                }, ids =>
                {
                    // Nenhuma escrita pode acontecer antes de o vigia conhecer o conector.
                    foreach (var fan in Board.Fans) if (!ids.Contains(fan.Key)) Assert.True(fan.Value.Written is null);
                    Covered.Enqueue(ids);
                }, () => Conflicts, Fast);
            _run = Task.Run(() => Loop.Run(new StreamReader(_client)));
        }

        public void Send(FanCommand command) => Raw(JsonSerializer.Serialize(command, ElevatedJson.Default.FanCommand));
        public void Raw(string line) => _commands.WriteLine(line);

        public async Task UntilAsync(Func<CoolingStatus, bool> ready)
        {
            var clock = Stopwatch.StartNew();
            while (Last is not { } status || !ready(status))
            {
                if (clock.Elapsed > TimeSpan.FromSeconds(15)) Assert.Fail($"Não chegou ao estado esperado: {string.Join("; ", Last?.Fans.Select(f => f.ToString()) ?? [])}");
                await Task.Delay(10);
            }
        }

        public async Task CloseAsync()
        {
            _server.Dispose();
            await _run.WaitAsync(TimeSpan.FromSeconds(10));
        }

        public Task Ended => _run;
        public void Dispose()
        {
            Stuck = false;
            _server.Dispose();
            try
            {
                _run.Wait(10_000);
            }
            catch (AggregateException)
            {
                // A falha simulada já foi conferida pelo teste.
            }

            _client.Dispose();
            Loop.Dispose();
        }
    }

    private static FanCommand Plan(FanProfile profile = FanProfile.Balanced) => new(FanRequest.Plan)
    {
        Plan = new(profile, [new(Cpu, FanRole.Processor, FanSource.Processor, FanCurve.For(profile, FanRole.Processor, 90)), new(Case, FanRole.Case, FanSource.Hottest, FanCurve.For(profile, FanRole.Case, 90))], true, 5),
    };

    private static bool AllControlled(CoolingStatus s) => s.Fans.Count == 2 && s.Fans.All(f => f.State == FanState.Controlled);

    [WindowsFact]
    public async Task Perfil_chega_pelo_canal_e_o_fechamento_devolve_a_bios()
    {
        using var h = new Harness();
        await h.UntilAsync(s => s.Fans.All(f => f.State == FanState.Automatic));
        h.Send(Plan());
        await h.UntilAsync(AllControlled);
        Assert.Contains(h.Covered, ids => ids.Count == 2);
        await h.CloseAsync();
        Assert.All(h.Board.Fans.Values, f => Assert.Null(f.Written));
    }

    [WindowsFact]
    public async Task Pedidos_invalidos_sao_ignorados()
    {
        using var h = new Harness();
        await h.UntilAsync(_ => true);
        foreach (var line in new[] { "", "x", "{}", "null", """{"Request":0}""", """{"Request":0,"Plan":{"Profile":1,"Fans":null}}""", """{"Request":0,"Plan":{"Profile":1,"Fans":[null]}}""", """{"Request":2,"Fans":[]}""", new string('a', 40_000) }) h.Raw(line);
        h.Send(Plan() with { Plan = Plan().Plan! with { Fans = [new(Cpu, FanRole.Processor, FanSource.Processor, new([new(40, 0), new(90, 0)]))] } });
        await Task.Delay(400);
        Assert.False(h.Ended.IsCompleted);
        Assert.All(h.Board.Fans.Values, f => Assert.Empty(f.Writes));
    }

    [WindowsFact]
    public async Task Janela_travada_nao_segura_as_ventoinhas()
    {
        using var h = new Harness();
        h.Send(Plan(FanProfile.Silent));
        await h.UntilAsync(AllControlled);
        h.Stuck = true;
        h.Temperature = 88;
        await Task.Delay(600);
        Assert.All(h.Board.Fans.Values, f => Assert.Equal(100, f.Written));
    }

    [WindowsFact]
    public async Task Falha_persistente_encerra_e_devolve()
    {
        using var h = new Harness();
        h.Send(Plan());
        await h.UntilAsync(AllControlled);
        h.Fails = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => h.Ended.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.All(h.Board.Fans.Values, f => Assert.Null(f.Written));
    }

    [WindowsFact]
    public async Task Outro_programa_de_ventoinhas_impede_o_controle()
    {
        using var h = new Harness { Conflicts = [new("Fan Control", true)] };
        h.Send(Plan());
        await h.UntilAsync(s => s.Stopped is not null);
        Assert.All(h.Board.Fans.Values, f => Assert.Empty(f.Writes));
        h.Conflicts = [];
        h.Send(Plan());
        await h.UntilAsync(AllControlled);
    }

    [WindowsFact]
    public async Task Suspensao_devolve_e_o_retorno_reaplica()
    {
        using var h = new Harness();
        h.Send(Plan());
        await h.UntilAsync(AllControlled);
        h.Loop.Suspend();
        Assert.All(h.Board.Fans.Values, f => Assert.Null(f.Written));
        await Task.Delay(200);
        Assert.All(h.Board.Fans.Values, f => Assert.Null(f.Written));
        h.Loop.Resume();
        await h.UntilAsync(s => AllControlled(s) && h.Board.Fans.Values.All(f => f.Written is not null));
    }

    [Fact]
    public void O_vigia_so_age_quando_o_outro_processo_morre()
    {
        List<string> rescued = [];
        int Run(string text) => FanGuardian.Run(new StringReader(text), ids => rescued.AddRange(ids));
        Assert.Equal(0, Run(""));
        Assert.Equal(0, Run($"{Cpu}|{Case}\n\n"));
        Assert.Equal(0, Run($"{Cpu}|{Case}\nfim\n"));
        Assert.Empty(rescued);
        Assert.Equal(1, Run($"{Cpu}\n{Cpu}|{Case}\n"));
        Assert.Equal([Cpu, Case], rescued);
    }

    [WindowsFact(NeedsElevatedHelper = "Exige T9BOOST_PUBLISH com o T9Boost publicado.")]
    public async Task O_vigia_publicado_termina_com_o_aviso_e_tambem_sem_ele()
    {
        foreach (var (last, expected) in new[] { ("fim", 0), ("/lpc/inexistente/0/control/0", 1) })
        {
            using var process = Process.Start(new ProcessStartInfo(Path.Combine(ElevatedTests.HelperDirectory!, ElevatedProtocol.ExecutableName), FanGuardian.Argument) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true })!;
            await process.StandardInput.WriteLineAsync("/lpc/inexistente/0/control/0");
            await process.StandardInput.WriteLineAsync(last);
            await Task.Delay(500);
            Assert.False(process.HasExited);
            process.StandardInput.Close();
            await process.WaitForExitAsync(new CancellationTokenSource(TimeSpan.FromSeconds(40)).Token);
            Assert.Equal(expected, process.ExitCode);
        }
    }

    /// <summary>A máquina de testes não tem sensores: o pedido precisa terminar com o motivo, sem fingir controle.</summary>
    [WindowsFact(NeedsElevatedHelper = "Exige T9BOOST_PUBLISH com o T9Boost publicado.")]
    public async Task Sem_hardware_o_controle_nao_comeca_e_o_motivo_aparece()
    {
        var runner = new ElevatedRunner(ElevatedTests.HelperDirectory!);
        using var sensor = new CpuSensorSession(runner);
        using var session = new FanSession(runner, sensor);
        Assert.Equal(FanSessionState.Failed, await session.StartAsync().WaitAsync(TimeSpan.FromSeconds(90)));
        Assert.False(string.IsNullOrWhiteSpace(session.Error));
        Assert.Null(session.Current);
        Assert.False(sensor.IsLent);
        Assert.False(session.Send(new(FanRequest.Release)));
    }

    // ---- Ponte com a biblioteca, reproduzindo o comportamento dela na versão 0.9.6.

    private sealed class Control(ISettings settings, Sensor sensor) : IControl
    {
        private float _value = float.Parse(settings.GetValue("/lpc/teste/0/control/0/control/value", "0"), System.Globalization.CultureInfo.InvariantCulture);
        public readonly List<float?> Sent = [];
        public ControlMode ControlMode { get; private set; } = ControlMode.Undefined;
        public Identifier Identifier => new(sensor.Identifier, "control");
        public float MaxSoftwareValue => 100;
        public float MinSoftwareValue => 0;
        public ISensor Sensor => sensor;
        public float SoftwareValue => _value;

        public void SetDefault()
        {
            if (ControlMode == ControlMode.Default) return;
            ControlMode = ControlMode.Default;
            Sent.Add(null);
        }

        public void SetSoftware(float value)
        {
            if (ControlMode != ControlMode.Software)
            {
                ControlMode = ControlMode.Software;
                Sent.Add(_value);
            }

            if (_value == value) return;
            _value = value;
            Sent.Add(value);
        }
    }

    private sealed class Sensor(string name, SensorType type, Identifier identifier) : ISensor
    {
        public IControl Control { get; set; } = null!;
        public IHardware Hardware => null!;
        public Identifier Identifier => identifier;
        public int Index => 0;
        public bool IsDefaultHidden => false;
        public float? Max => null;
        public float? Min => null;
        public string Name { get; set; } = name;
        public IReadOnlyList<IParameter> Parameters => [];
        public SensorType SensorType => type;
        public float? Value { get; set; }
        public IEnumerable<SensorValue> Values => [];
        public TimeSpan ValuesTimeWindow { get; set; }
        public void ResetMin() { }
        public void ResetMax() { }
        public void ClearValues() { }
        public void Accept(IVisitor visitor) { }
        public void Traverse(IVisitor visitor) { }
    }

    private sealed class Hardware(string name, IHardware[] parts, ISensor[] sensors) : IHardware
    {
        public HardwareType HardwareType => HardwareType.SuperIO;
        public Identifier Identifier => new("teste");
        public string Name { get; set; } = name;
        public IHardware Parent => null!;
        public ISensor[] Sensors => sensors;
        public IHardware[] SubHardware => parts;
        public IDictionary<string, string> Properties => new Dictionary<string, string>();
        public event SensorEventHandler SensorAdded { add { } remove { } }
        public event SensorEventHandler SensorRemoved { add { } remove { } }
        public string GetReport() => "";
        public void Update() { }
        public void Accept(IVisitor visitor) { }
        public void Traverse(IVisitor visitor) { }
    }

    [Fact]
    public void A_ponte_nunca_escreve_zero_repete_comandos_e_junta_leitura_e_controle_pelo_nome()
    {
        var output = new Sensor("CPU Fan", SensorType.Control, new Identifier("lpc", "teste", "0", "control", "0"));
        var control = new Control(new BoardFans.SafeStart(), output);
        output.Control = control;
        var fan = new Sensor("CPU Fan", SensorType.Fan, new Identifier("lpc", "teste", "0", "fan", "0")) { Value = 812.4f };
        var lonely = new Sensor("System Fan #9", SensorType.Fan, new Identifier("lpc", "teste", "0", "fan", "8")) { Value = 0 };
        var board = new BoardFans(new Hardware("Placa", [new Hardware("ITE IT8688E", [], [fan, lonely, output])], []));

        Assert.True(board.ReportsMode);
        Assert.Equal([new FanChannel(Cpu, "CPU Fan", 812, null, true), new FanChannel("/lpc/teste/0/fan/8", "System Fan #9", 0, null, false)], board.Read());

        board.Write(Cpu, 45);
        Assert.Equal([100, 45], control.Sent);
        board.Write(Cpu, 45);
        Assert.Equal(45, control.Sent[^1]);
        Assert.Equal(4, control.Sent.Count); // O valor repetido chega de novo ao controlador.
        board.Write(Cpu, 100);
        board.Write(Cpu, 100);
        Assert.Equal(100, control.Sent[^1]);
        Assert.DoesNotContain(0f, control.Sent);
        board.Restore(Cpu);
        Assert.Null(control.Sent[^1]);
        board.Write("/inexistente", 50);
        board.Restore("/inexistente");
    }
}
