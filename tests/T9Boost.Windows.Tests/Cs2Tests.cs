using System.Diagnostics;
using T9Boost.Core.Cs2;
using T9Boost.Core.Games;
using T9Boost.Core.Performance;
using T9Boost.Windows.Cs2;

namespace T9Boost.Windows.Tests;

/// <summary>A parte do CS2 Boost que conversa com o Windows, contra o sistema de verdade da máquina de teste.</summary>
public sealed class Cs2Tests
{
    [WindowsFact(NeedsElevatedHelper = "Exige T9BOOST_PUBLISH com o T9Boost publicado.")]
    public async Task Benchmark_mede_o_ritmo_real_e_devolve_a_medicao_ao_painel()
    {
        using var box = new Sandbox();
        using var stop = new CancellationTokenSource();
        var capture = new FrameCapture(ElevatedTests.HelperDirectory!);
        using var monitor = new GameMonitor(() => capture, new GameSessionStore(box.Database));
        var game = new SyntheticGame(16, stop.Token);
        monitor.Update(new GameActivity("Jogo sintético", Environment.ProcessId, false));
        var collector = new FrameCollector();
        monitor.Benchmark(collector.Add);
        FrameMetrics? metrics = null;
        for (var i = 0; i < 80 && metrics is null; i++)
        {
            await Task.Delay(500);
            metrics = collector.Finish();
        }

        Assert.NotNull(metrics);
        Assert.InRange(metrics.AverageFps, game.Rate * 0.8, game.Rate * 1.2);
        // A máquina de teste não tem placa de vídeo: os detalhes podem faltar, mas nunca pela metade.
        Assert.Equal(metrics.PresentMode is null, metrics.Runtime is null);
        Assert.True(metrics.Low1 <= metrics.AverageFps);

        monitor.Benchmark(null);
        var after = collector.Finish()!.Frames;
        await Task.Delay(6000);
        Assert.Equal(after, collector.Finish()!.Frames);
        Assert.NotNull(monitor.Frames.Current); // O painel continua medindo depois do benchmark.
        await stop.CancelAsync();
    }

    [Fact]
    public void Opcoes_do_windows_sao_gravadas_lidas_e_devolvidas()
    {
        var target = new WindowsGamingTarget();
        foreach (var key in new[] { SettingKeys.GameMode, SettingKeys.Recording })
        {
            var original = target.Read(key);
            Assert.NotNull(original);
            try
            {
                foreach (var value in new[] { "0", "1", "" })
                {
                    target.Write(new Dictionary<string, string> { [key] = value });
                    Assert.Equal(value, target.Read(key));
                }
            }
            finally
            {
                target.Write(new Dictionary<string, string> { [key] = original! });
            }

            Assert.Equal(original, target.Read(key));
        }

        Assert.Null(target.Read("outra"));
        Assert.Throws<InvalidOperationException>(() => target.Write(new Dictionary<string, string> { ["outra"] = "1" }));
        Assert.Throws<InvalidOperationException>(() => target.Write(new Dictionary<string, string> { [SettingKeys.GameMode] = "2" }));
    }

    [Fact]
    public async Task Prioridade_e_reduzida_so_no_programa_autorizado_e_devolvida()
    {
        using var box = new Sandbox();
        var tool = Path.Combine(box.Root, "Programa.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "PING.EXE"), tool);
        using var chosen = Start(tool);
        using var other = Start(Path.Combine(Environment.SystemDirectory, "PING.EXE"));
        try
        {
            // A pasta temporária pode vir abreviada (RUNNER~1); vale o caminho que o Windows informa, como na lista do aplicativo.
            for (var i = 0; i < 50 && ProcessProbe.PathOf((uint)chosen.Id) is null; i++) await Task.Delay(100);
            tool = ProcessProbe.PathOf((uint)chosen.Id)!;
            // Um programa aberto pelo executor de testes herda a prioridade dele, que pode não ser a normal.
            chosen.PriorityClass = other.PriorityClass = ProcessPriorityClass.Normal;
            var programs = new BackgroundPrograms(new ProcessProbe());
            List<SessionProgram> recorded = [];
            // O segundo fica na pasta do Windows: mesmo marcado, a regra o recusa.
            BackgroundChoice[] choices = [new(tool, "Programa", BackgroundAction.LowerPriority), new(Path.Combine(Environment.SystemDirectory, "PING.EXE"), "Ping", BackgroundAction.LowerPriority)];
            Assert.Empty(await programs.PrepareAsync(choices, recorded.Add, TimeSpan.FromSeconds(2), default));
            Assert.True(recorded.Count == 1, $"{recorded.Count} alterados. {tool}, prioridade {BackgroundPrograms.PriorityOf(chosen.Id):X}, aberto {!chosen.HasExited}, na lista {new ProcessProbe().RunningProcesses().FirstOrDefault(p => p.Id == chosen.Id)}");
            Assert.Equal(chosen.Id, recorded[0].ProcessId);
            Assert.Equal(0x4000u, BackgroundPrograms.PriorityOf(chosen.Id));
            Assert.Equal(0x20u, BackgroundPrograms.PriorityOf(other.Id));

            // Número reaproveitado por outro processo: nada é tocado.
            programs.Restore([recorded[0] with { Created = recorded[0].Created + 1 }]);
            Assert.Equal(0x4000u, BackgroundPrograms.PriorityOf(chosen.Id));
            programs.Restore(recorded);
            Assert.Equal(0x20u, BackgroundPrograms.PriorityOf(chosen.Id));
        }
        finally
        {
            chosen.Kill();
            other.Kill();
            await chosen.WaitForExitAsync();
        }

        static Process Start(string path) => Process.Start(new ProcessStartInfo(path, "-n 120 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true })!;
    }

    [Fact]
    public async Task Rede_e_programas_abertos_sao_lidos_sem_inventar_valores()
    {
        var network = await NetworkProbe.ReadAsync(3);
        Assert.NotNull(network.Adapter);
        Assert.InRange(network.LossPercent ?? 0, 0, 100);
        Assert.True(network.AverageMs is null or > 0);
        Assert.All(await new BackgroundPrograms(new ProcessProbe()).ReadAsync(TimeSpan.FromSeconds(1)), p =>
        {
            Assert.InRange(p.CpuPercent, 0, 100);
            Assert.False(p.Path.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows), StringComparison.OrdinalIgnoreCase), p.Path);
        });
    }

    [Fact]
    public void Tempo_do_jogo_e_opcoes_do_windows_sao_lidos_sem_abrir_o_processo()
    {
        var used = GameProbe.CpuTime(Environment.ProcessId);
        Assert.NotNull(used);
        Assert.InRange((Environment.CpuUsage.TotalTime - used.Value).TotalSeconds, -1, 5);
        Assert.Null(GameProbe.CpuTime(int.MaxValue));
        var windows = GameProbe.Windows(Environment.ProcessPath);
        Assert.NotNull(windows.PlanName);
        Assert.Equal(0, windows.GpuPreference);
        Assert.False(windows.FullscreenOptimizationsDisabled);
    }
}
