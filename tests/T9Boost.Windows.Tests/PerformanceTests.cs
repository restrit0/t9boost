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
        using var monitor = new GameMonitor(capture, store) { MinimumSession = TimeSpan.FromSeconds(1) };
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

    /// <summary>Resposta crua do medidor, para entender uma falha pelo registro da CI.</summary>
    private static async Task<string> DescribeAsync(string executable)
    {
        using var process = Process.Start(new ProcessStartInfo(executable, "--output_stdout --no_console_stats --v1_metrics --no_track_gpu --no_track_input --no_track_display --timed 3 --terminate_after_timed --stop_existing_session --session_name T9Boost-Diagnostico")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
        var errors = process.StandardError.ReadToEndAsync();
        var lines = (await process.StandardOutput.ReadToEndAsync()).Split('\n');
        return $"Nenhum quadro medido. Processo {Environment.ProcessId}, código {process.ExitCode}, {lines.Length} linhas. {await errors}\n{string.Join('\n', lines.Take(8))}";
    }

    [WindowsFact(NeedsElevatedHelper = "Exige T9BOOST_PUBLISH com o T9Boost publicado.")]
    public async Task Permissao_de_medir_fps_e_concedida_e_retirada_para_o_usuario_certo()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var before = PerformanceLogGroup.Contains(identity.User!);
        var runner = new ElevatedRunner(ElevatedTests.HelperDirectory!);
        try
        {
            Assert.DoesNotContain(await runner.RunAsync(ElevatedOperation.AllowFrameCapture, [], false, null, default), m => m.Error is not null);
            Assert.True(PerformanceLogGroup.Contains(identity.User!));
            Assert.DoesNotContain(await runner.RunAsync(ElevatedOperation.AllowFrameCapture, [], false, null, default), m => m.Error is not null); // Repetir não é erro.
            Assert.DoesNotContain(await runner.RunAsync(ElevatedOperation.RevokeFrameCapture, [], false, null, default), m => m.Error is not null);
            Assert.False(PerformanceLogGroup.Contains(identity.User!));
        }
        finally
        {
            if (before) await runner.RunAsync(ElevatedOperation.AllowFrameCapture, [], false, null, default);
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

    [Fact]
    public void Sem_o_medidor_o_acesso_e_informado_como_ausente() => Assert.Equal(CaptureAccess.Missing, new FrameCapture(Path.GetTempPath()).Access);

    [Fact]
    public void Temperatura_das_unidades_nunca_e_implausivel() => Assert.All(DriveTemperatureReader.Read(), d => Assert.InRange(d.Celsius, 1, 120));

    [Fact]
    public void Leitura_do_processador_escolhe_o_sensor_certo()
    {
        Assert.Equal(new CpuReading(62, 100, 45), CpuSensors.Read([(true, false, "CPU Core #1", 60), (true, false, "CPU Core #1 Distance to TjMax", 40), (true, false, "CPU Package", 62), (false, true, "CPU Package", 45)]));
        Assert.Equal(new CpuReading(71, null, 88), CpuSensors.Read([(true, false, "Core (Tctl/Tdie)", 71), (false, true, "Package", 88)]));
        Assert.Null(CpuSensors.Read([(true, false, "CPU Package", 0), (false, true, "Package", 10)]));
    }
}

/// <summary>Janela que apresenta quadros em um ritmo conhecido, com o renderizador por software do Direct3D.</summary>
internal sealed unsafe partial class SyntheticGame
{
    private long _frames;
    private readonly Stopwatch _clock = new();

    public SyntheticGame(int frameMs, CancellationToken stop) => new Thread(() => Run(frameMs, stop)) { IsBackground = true }.Start();

    /// <summary>Quadros por segundo realmente apresentados, contados pelo próprio programa.</summary>
    public double Rate => Interlocked.Read(ref _frames) / _clock.Elapsed.TotalSeconds;

    private void Run(int frameMs, CancellationToken stop)
    {
        var window = CreateWindowEx(0, "STATIC", "T9Boost - teste de FPS", 0x10CF0000, 50, 50, 640, 360, 0, 0, 0, 0);
        var description = new SwapChainDescription { Format = 28, SampleCount = 1, Usage = 0x20, BufferCount = 2, Window = window, Windowed = 1, SwapEffect = 4 };
        nint chain, device, context;
        Marshal.ThrowExceptionForHR(D3D11CreateDeviceAndSwapChain(0, 5 /* WARP */, 0, 0, 0, 0, 7, &description, &chain, &device, 0, &context));
        var present = (delegate* unmanaged[Stdcall]<nint, uint, uint, int>)(*(nint**)chain)[8];
        _clock.Start();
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
    private static partial int DestroyWindow(nint window);

    [LibraryImport("user32.dll", EntryPoint = "PeekMessageW")]
    private static partial int PeekMessage(out Message message, nint window, uint first, uint last, uint remove);

    [LibraryImport("user32.dll", EntryPoint = "DispatchMessageW")]
    private static partial nint DispatchMessage(in Message message);
}
