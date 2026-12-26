using LibreHardwareMonitor.Hardware;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using T9Boost.Core.Games;
using T9Boost.Core.Performance;

namespace T9Boost.Windows.Tests;

/// <summary>Medição de quadros contra um programa cujo ritmo é conhecido: este próprio teste, desenhando com Direct3D 11.</summary>
public sealed class CaptureTests
{
    [WindowsFact(NeedsElevatedHelper = "Exige T9BOOST_PUBLISH com o T9Boost publicado.")]
    public async Task Fps_medido_confere_com_o_ritmo_real_e_a_partida_e_registrada()
    {
        using var box = new Sandbox();
        var capture = new FrameCapture(ElevatedTests.HelperDirectory!);
        Assert.Equal(CaptureAccess.Allowed, capture.Access);
        var store = new GameSessionStore(box.Database);
        using var monitor = new GameMonitor(() => capture, store) { MinimumSession = TimeSpan.FromSeconds(1) };
        using var stop = new CancellationTokenSource();
        var game = new SyntheticGame(16, stop.Token);
        monitor.Update(new GameActivity("Jogo sintético", Environment.ProcessId, false));

        var limit = Stopwatch.StartNew();
        while (monitor.Frames.Low1 is null && limit.Elapsed < TimeSpan.FromSeconds(40)) await Task.Delay(200);
        var measured = monitor.Frames;
        var expected = game.Rate;
        if (measured.Current is null) Assert.Fail(await DescribeAsync(capture.ExecutablePath));
        Assert.NotNull(measured.Low1);
        Assert.InRange(measured.Current!.Value, expected * 0.85, expected * 1.15);
        Assert.True(measured.Low1 <= measured.Current * 1.05, $"1% low {measured.Low1} acima do FPS {measured.Current}");

        await stop.CancelAsync();
        monitor.Update(null);
        Assert.Equal(FrameSnapshot.Empty, monitor.Frames);
        var report = Assert.Single(store.Recent(5));
        Assert.Equal("Jogo sintético", report.Game);
        Assert.True(report.Frames!.Frames >= 200);
        // Nenhum medidor fica para trás depois da partida.
        limit.Restart();
        while (Process.GetProcessesByName("PresentMon").Length > 0 && limit.Elapsed < TimeSpan.FromSeconds(10)) await Task.Delay(200);
        Assert.Empty(Process.GetProcessesByName("PresentMon"));
    }

    /// <summary>Fechar o T9Boost no meio da medição, até logo depois de ela começar, não deixa o medidor aberto prendendo o arquivo dele.</summary>
    [WindowsFact(NeedsElevatedHelper = "Exige T9BOOST_PUBLISH com o T9Boost publicado.")]
    public async Task Encerrar_durante_a_medicao_fecha_o_medidor_antes_de_sair()
    {
        using var box = new Sandbox();
        var capture = new FrameCapture(ElevatedTests.HelperDirectory!);
        foreach (var delay in new[] { 0, 60, 300, 2000 })
        {
            var monitor = new GameMonitor(() => capture, new GameSessionStore(box.Database));
            monitor.Update(new GameActivity("Jogo", Environment.ProcessId, false));
            await Task.Delay(delay);
            monitor.Dispose();
            Assert.Empty(Process.GetProcessesByName("PresentMon"));
        }
    }

    /// <summary>Resposta crua do medidor, para entender uma falha pelo registro da CI.</summary>
    private static async Task<string> DescribeAsync(string executable)
    {
        using var process = Process.Start(new ProcessStartInfo(executable, "--output_stdout --no_console_stats --v1_metrics --no_track_gpu --no_track_input --no_track_display --timed 3 --terminate_after_timed --stop_existing_session --session_name T9Boost-Diagnostico")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
        var errors = process.StandardError.ReadToEndAsync();
        var lines = (await process.StandardOutput.ReadToEndAsync()).Split('\n');
        return $"Nenhum quadro medido. Processo {Environment.ProcessId}, código {process.ExitCode}, {lines.Length} linhas. {await errors}\n{string.Join('\n', lines.Take(8))}";
    }

    /// <summary>O caminho do primeiro uso: sem permissão, uma autorização e o FPS aparece com o jogo já aberto, sem reiniciar.</summary>
    [WindowsFact(NeedsElevatedHelper = "Exige T9BOOST_PUBLISH com o T9Boost publicado.")]
    public async Task Autorizar_com_o_jogo_aberto_mede_na_hora_e_grava_a_permissao()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var before = PerformanceLogGroup.Contains(identity.User!);
        using var box = new Sandbox();
        using var stop = new CancellationTokenSource();
        var runner = new ElevatedRunner(ElevatedTests.HelperDirectory!);
        var game = new SyntheticGame(16, stop.Token);
        try
        {
            using (var session = new ElevatedFrameSession(runner))
            using (var monitor = new GameMonitor(() => session.State == FrameSessionState.Running ? session : null, new GameSessionStore(box.Database)))
            {
                session.Changed += () =>
                {
                    if (session.State == FrameSessionState.Running) monitor.Restart();
                };
                monitor.Update(new GameActivity("Jogo sintético", Environment.ProcessId, false));
                await Task.Delay(1000);
                Assert.Null(monitor.Frames.Current); // Ainda sem permissão.

                session.Start();
                await Until(() => monitor.Frames.Low1 is not null, 40);
                Assert.InRange(monitor.Frames.Current!.Value, game.Rate * 0.85, game.Rate * 1.15);
                Assert.True(PerformanceLogGroup.Contains(identity.User!));

                // Outra partida reaproveita a mesma autorização.
                monitor.Update(null);
                monitor.Update(new GameActivity("Outra partida", Environment.ProcessId, false));
                await Until(() => monitor.Frames.Current is not null, 20);
            }

            await Until(() => Process.GetProcessesByName("PresentMon").Length + Process.GetProcessesByName("T9Boost.Elevado").Length == 0, 10);
            Assert.DoesNotContain(await runner.RunAsync(ElevatedOperation.RevokeFrameCapture, [], false, null, default), m => m.Error is not null);
            Assert.False(PerformanceLogGroup.Contains(identity.User!));
        }
        finally
        {
            await stop.CancelAsync();
            if (before) PerformanceLogGroup.Set(identity.User!, true);
        }
    }

    /// <summary>Um jogo que só aparece no modo completo e em outro processo, como um em Vulkan aberto por um launcher.</summary>
    [Fact]
    public async Task Sem_quadros_a_medicao_tenta_o_modo_completo_e_os_outros_processos()
    {
        using var box = new Sandbox();
        var source = new PickySource(process: 222, FrameDetail.EveryApi);
        using var monitor = new GameMonitor(() => source, new GameSessionStore(box.Database)) { Patience = TimeSpan.FromMilliseconds(150), Candidates = () => [111, 222] };
        monitor.Update(new GameActivity("Jogo", 111, false));
        await Until(() => monitor.Frames.Current is not null, 10);
        Assert.Equal([(111, FrameDetail.Light), (111, FrameDetail.EveryApi), (222, FrameDetail.Light), (222, FrameDetail.EveryApi)], source.Attempts);
        await Task.Delay(1000);
        Assert.Equal(4, source.Attempts.Count); // Encontrou: permanece ali.
    }

    [Fact]
    public async Task Jogo_e_reconhecido_pela_escolha_do_usuario_e_pela_lista_do_windows()
    {
        using var stop = new CancellationTokenSource();
        var game = new SyntheticGame(50, stop.Token);
        await Until(() => game.Window != 0, 10);
        var path = Environment.ProcessPath!;
        using var chosen = new ActivityGuard(new ProcessProbe()) { Added = () => [path] };
        chosen.Check();
        Assert.Equal(Environment.ProcessId, chosen.Activity?.ProcessId);
        Assert.Equal(path, chosen.Activity!.Path, ignoreCase: true);
        chosen.Ignored = () => [path];
        chosen.Check();
        Assert.Null(chosen.Activity);

        const string key = @"System\GameConfigStore\Children\T9Boost-Teste";
        try
        {
            using (var entry = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(key)) entry.SetValue("MatchedExeFullPath", path);
            using var listed = new ActivityGuard(new ProcessProbe());
            listed.Check();
            Assert.Equal(Environment.ProcessId, listed.Activity?.ProcessId);
        }
        finally
        {
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKey(key, throwOnMissingSubKey: false);
        }

        await stop.CancelAsync();
    }

    [Fact]
    public async Task Tela_inteira_e_distinguida_de_janela_comum()
    {
        using var stop = new CancellationTokenSource();
        var window = new SyntheticGame(50, stop.Token);
        var full = new SyntheticGame(50, stop.Token, fullScreen: true);
        await Until(() => window.Window != 0 && full.Window != 0, 10);
        Assert.False(GameSignals.CoversMonitor(window.Window));
        Assert.True(GameSignals.CoversMonitor(full.Window));
        using var signals = new GameSignals();
        Assert.Null(signals.GpuPercent((uint)Environment.ProcessId));
        await Task.Delay(1000);
        Assert.InRange(signals.GpuPercent((uint)Environment.ProcessId) ?? 0, 0, 100);
        await stop.CancelAsync();
    }

    [Theory]
    [InlineData("1 4321 0", true)]
    [InlineData("1 4321 2", true)]
    [InlineData("1 4321 3", false)]
    [InlineData("1 -4 0", false)]
    [InlineData("1 cmd.exe 0", false)]
    [InlineData("1 4321 0 extra", false)]
    [InlineData("", false)]
    public void Pedido_de_medicao_so_aceita_numeros(string line, bool valid) => Assert.Equal(valid, FrameCommand.Parse(line) is not null);

    private static async Task Until(Func<bool> condition, int seconds)
    {
        for (var i = 0; i < seconds * 10 && !condition(); i++) await Task.Delay(100);
        Assert.True(condition());
    }

    private sealed class PickySource(int process, FrameDetail wanted) : IFrameSource
    {
        public List<(int, FrameDetail)> Attempts { get; } = [];

        public async Task RunAsync(int processId, FrameDetail detail, Action<PresentedFrame> frame, CancellationToken cancellation)
        {
            Attempts.Add((processId, detail));
            while (true)
            {
                await Task.Delay(10, cancellation);
                if ((processId, detail) == (process, wanted)) frame(new(processId, "a", 10));
            }
        }
    }

    [WindowsFact(NeedsElevatedHelper = "Exige T9BOOST_PUBLISH com o T9Boost publicado.")]
    public async Task Sem_o_driver_a_temperatura_do_processador_e_informada_como_indisponivel()
    {
        if (CpuSensors.IsDriverInstalled) return;
        using var session = new CpuSensorSession(new ElevatedRunner(ElevatedTests.HelperDirectory!));
        session.Start();
        Assert.Equal(CpuSensorState.Off, session.State);
        Assert.Null(session.Current);
        var messages = await new ElevatedRunner(ElevatedTests.HelperDirectory!).RunAsync(ElevatedOperation.CpuSensors, [], false, null, default);
        Assert.Contains(messages, m => m.Error?.Contains("PawnIO", StringComparison.Ordinal) == true);
    }

    [WindowsFact]
    public void Permissao_permanente_so_vale_para_o_iniciador_e_em_pasta_protegida()
    {
        const string launcher = @"C:\Program Files\T9Boost\T9Boost.Leitor.exe";
        var definition = SensorTask.Definition("S-1-5-21-1-2-3-1001", launcher);
        Assert.True(SensorTask.Matches(definition, launcher));
        Assert.False(SensorTask.Matches(definition, @"C:\Outra\T9Boost.Leitor.exe"));
        Assert.False(SensorTask.Matches(definition.Replace("$(Arg0)", "$(Arg0) x", StringComparison.Ordinal), launcher));
        Assert.False(SensorTask.Matches(definition.Replace("</Actions>", "<Exec><Command>cmd.exe</Command></Exec></Actions>", StringComparison.Ordinal), launcher));
        Assert.Contains("<Triggers", definition, StringComparison.Ordinal);
        Assert.DoesNotContain("Trigger>", definition, StringComparison.Ordinal);

        var programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        Assert.False(SensorTask.IsProtected(programs));
        Assert.False(SensorTask.IsProtected(Path.GetTempPath()));
        Assert.False(SensorTask.IsProtected(Path.Combine(programs, "..", "Windows")));

        var folder = Directory.CreateDirectory(Path.Combine(programs, "T9Boost Proteção"));
        try
        {
            var inside = Path.Combine(folder.CreateSubdirectory("pt-BR").FullName, "recurso.dll");
            File.WriteAllText(inside, "");
            Assert.True(SensorTask.IsProtected(folder.FullName));

            // Basta um arquivo aberto a outros programas para recusar.
            var security = new FileInfo(inside).GetAccessControl();
            security.AddAccessRule(new(new System.Security.Principal.SecurityIdentifier("S-1-5-32-545"), System.Security.AccessControl.FileSystemRights.Write, System.Security.AccessControl.AccessControlType.Allow));
            new FileInfo(inside).SetAccessControl(security);
            Assert.False(SensorTask.IsProtected(folder.FullName));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [WindowsFact(NeedsElevatedHelper = "Exige T9BOOST_PUBLISH com o T9Boost publicado.")]
    public async Task Somente_a_leitura_da_temperatura_pode_dispensar_o_aviso()
    {
        var runner = new ElevatedRunner(ElevatedTests.HelperDirectory!);
        foreach (var operation in Enum.GetValues<ElevatedOperation>().Where(o => o != ElevatedOperation.CpuSensors))
            await Assert.ThrowsAsync<ArgumentException>(() => runner.RunAsync(operation, [], false, null, default, withoutPrompt: true));
    }

    /// <summary>Instala um driver de verdade: só na máquina descartável do pipeline.</summary>
    [WindowsFact(NeedsElevatedHelper = "Exige T9BOOST_PUBLISH com o T9Boost publicado.")]
    public async Task Driver_oficial_e_instalado_usado_e_removido_e_o_do_usuario_fica()
    {
        if (Environment.GetEnvironmentVariable("CI") != "true") return;
        Assert.Equal(CpuDriverStatus.Missing, CpuDriverInstaller.Status);
        var runner = new ElevatedRunner(ElevatedTests.HelperDirectory!);
        using var session = new CpuSensorSession(runner);
        var state = await session.InstallAsync(automatic: true).WaitAsync(TimeSpan.FromSeconds(100));
        Assert.True(CpuDriverInstaller.Status == CpuDriverStatus.Ready, $"{state}: {session.Error}");
        Assert.True(CpuDriverInstaller.IsOurs);
        // Máquinas virtuais costumam esconder o sensor. As duas respostas honestas são um valor plausível ou a explicação.
        if (state == CpuSensorState.Running) Assert.InRange(session.Current!.Temperature, 1, 125);
        else Assert.Equal("O driver está ativo, mas este processador não informou a temperatura.", session.Error);
        // A pasta de testes aceita gravação de qualquer programa: ali a permissão permanente não pode ser criada.
        Assert.False(SensorTask.Exists);
        Assert.False(session.StartsWithoutPrompt);
        await session.StopAsync();
        AssertDriverAnswers();
        Assert.Empty(Directory.GetFiles(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp"), "PawnIO_setup.exe", SearchOption.AllDirectories));

        // Sem a marca do T9Boost, o driver é do usuário e não sai.
        Microsoft.Win32.Registry.LocalMachine.DeleteSubKeyTree(@"SOFTWARE\T9Boost\PawnIO");
        Assert.DoesNotContain(await runner.RunAsync(ElevatedOperation.CpuDriverRemove, [], false, null, default), m => m.Error is not null);
        Assert.Equal(CpuDriverStatus.Ready, CpuDriverInstaller.Status);

        using (var key = Microsoft.Win32.Registry.LocalMachine.CreateSubKey(@"SOFTWARE\T9Boost\PawnIO")) key.SetValue("Versao", "2.2.0.0");
        Assert.DoesNotContain(await runner.RunAsync(ElevatedOperation.CpuDriverRemove, [], false, null, default), m => m.Error is not null);
        Assert.Equal(CpuDriverStatus.Missing, CpuDriverInstaller.Status);
        Assert.False(CpuDriverInstaller.IsOurs);
        Assert.False(Directory.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PawnIO")));
        using var left = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\T9Boost\PawnIO");
        Assert.Null(left);
    }

    /// <summary>
    /// Prova que a biblioteca de sensores conversa com esta versão do driver mesmo quando a máquina virtual esconde a temperatura:
    /// o driver precisa aceitar ao menos um dos módulos assinados que ela carrega.
    /// </summary>
    private static void AssertDriverAnswers()
    {
        var type = typeof(LibreHardwareMonitor.PawnIo.PawnIo);
        var load = type.GetMethod("LoadModuleFromResource", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
        var modules = type.Assembly.GetManifestResourceNames().Where(n => n.EndsWith(".bin", StringComparison.Ordinal)).ToList();
        var accepted = new List<string>();
        foreach (var module in modules)
        {
            var driver = (LibreHardwareMonitor.PawnIo.PawnIo)load.Invoke(null, [type.Assembly, module])!;
            if (!driver.IsLoaded) continue;
            accepted.Add(module);
            driver.Close();
        }

        Console.WriteLine($"PawnIO aceitou {accepted.Count} de {modules.Count}: {string.Join(", ", accepted)}");
        Assert.NotEmpty(accepted);
    }

    [Fact]
    public void Sem_o_medidor_o_acesso_e_informado_como_ausente() => Assert.Equal(CaptureAccess.Missing, new FrameCapture(Path.GetTempPath()).Access);

    [Fact]
    public void Temperatura_das_unidades_nunca_e_implausivel() => Assert.All(DriveTemperatureReader.Read(), d => Assert.InRange(d.Celsius, 1, 120));

    [Fact]
    public void Leitura_do_processador_escolhe_o_sensor_certo()
    {
        const SensorType t = SensorType.Temperature, p = SensorType.Power, v = SensorType.Voltage, c = SensorType.Clock, f = SensorType.Fan;
        Assert.Equal(new CpuReading(62, 100, 45) { Volts = 1.2 }, CpuSensors.Read([new(t, "CPU Core #1", 60), new(t, "CPU Core #1 Distance to TjMax", 40), new(t, "CPU Package", 62), new(p, "CPU Package", 45), new(v, "CPU Core", 1.2)]));
        Assert.Equal(new CpuReading(71, null, 88) { Volts = 1.35, EffectiveMhz = 4100 },
            CpuSensors.Read([new(t, "Core (Tctl/Tdie)", 71), new(p, "Package", 88), new(v, "Core (SVI2 TFN)", 1.35), new(c, "Cores (Average)", 4600), new(c, "Cores (Average Effective)", 4100)]));
        Assert.Null(CpuSensors.Read([new(t, "CPU Package", 0), new(p, "Package", 10)]));

        var (fans, board) = CpuSensors.ReadBoard([new(f, "CPU Fan", 0), new(f, "System Fan #1", 812.4), new(f, "System Fan #2", 0), new(t, "System", 38), new(t, "VRM MOS", 55)]);
        Assert.Equal([new FanReading("CPU Fan", 0, true), new FanReading("System Fan #1", 812, false)], fans!);
        Assert.Equal(38, board);
        Assert.Equal((null, null), CpuSensors.ReadBoard([new(f, "Fan #3", 0), new(t, "System", -55)]));
    }
}

/// <summary>Janela que apresenta quadros em um ritmo conhecido, com o renderizador por software do Direct3D.</summary>
internal sealed unsafe partial class SyntheticGame
{
    private long _frames;
    private readonly Stopwatch _clock = new();

    private nint _window;

    public SyntheticGame(int frameMs, CancellationToken stop, bool fullScreen = false) => new Thread(() => Run(frameMs, fullScreen, stop)) { IsBackground = true }.Start();

    public nint Window => Volatile.Read(ref _window);

    /// <summary>Quadros por segundo realmente apresentados, contados pelo próprio programa.</summary>
    public double Rate => Interlocked.Read(ref _frames) / _clock.Elapsed.TotalSeconds;

    private void Run(int frameMs, bool fullScreen, CancellationToken stop)
    {
        var window = fullScreen ? CreateWindowEx(0, "STATIC", "T9Boost - teste de FPS", 0x90000000, 0, 0, GetSystemMetrics(0), GetSystemMetrics(1), 0, 0, 0, 0)
            : CreateWindowEx(0, "STATIC", "T9Boost - teste de FPS", 0x10CF0000, 50, 50, 640, 360, 0, 0, 0, 0);
        var description = new SwapChainDescription { Format = 28, SampleCount = 1, Usage = 0x20, BufferCount = 2, Window = window, Windowed = 1, SwapEffect = 4 };
        nint chain, device, context;
        Marshal.ThrowExceptionForHR(D3D11CreateDeviceAndSwapChain(0, 5 /* WARP */, 0, 0, 0, 0, 7, &description, &chain, &device, 0, &context));
        var present = (delegate* unmanaged[Stdcall]<nint, uint, uint, int>)(*(nint**)chain)[8];
        _clock.Start();
        Volatile.Write(ref _window, window);
        for (var next = frameMs; !stop.IsCancellationRequested; next += frameMs)
        {
            Marshal.ThrowExceptionForHR(present(chain, 0, 0));
            Interlocked.Increment(ref _frames);
            while (PeekMessage(out var message, 0, 0, 0, 1) != 0) _ = DispatchMessage(message);
            if (next - _clock.ElapsedMilliseconds is > 0 and var wait) Thread.Sleep((int)wait);
        }

        Marshal.Release(context);
        Marshal.Release(chain);
        Marshal.Release(device);
        _ = DestroyWindow(window);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SwapChainDescription
    {
        public uint Width, Height, RefreshNumerator, RefreshDenominator, Format, ScanlineOrdering, Scaling, SampleCount, SampleQuality, Usage, BufferCount;
        public nint Window;
        public int Windowed;
        public uint SwapEffect, Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Message
    {
        public nint Window;
        public uint Id;
        public nint W, L;
        public uint Time;
        public int X, Y;
        public uint Private;
    }

    [LibraryImport("d3d11.dll")]
    private static partial int D3D11CreateDeviceAndSwapChain(nint adapter, int driver, nint software, uint flags, nint levels, uint levelCount, uint sdk, SwapChainDescription* description, nint* chain, nint* device, nint level, nint* context);

    [LibraryImport("user32.dll", EntryPoint = "CreateWindowExW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateWindowEx(uint extended, string type, string title, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint parameter);

    [LibraryImport("user32.dll")]
    private static partial int GetSystemMetrics(int index);

    [LibraryImport("user32.dll")]
    private static partial int DestroyWindow(nint window);

    [LibraryImport("user32.dll", EntryPoint = "PeekMessageW")]
    private static partial int PeekMessage(out Message message, nint window, uint first, uint last, uint remove);

    [LibraryImport("user32.dll", EntryPoint = "DispatchMessageW")]
    private static partial nint DispatchMessage(in Message message);
}
