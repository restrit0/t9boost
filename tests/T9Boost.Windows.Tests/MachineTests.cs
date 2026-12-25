using System.Diagnostics;
using T9Boost.Core.Cleaning;
using T9Boost.Core.Common;
using T9Boost.Core.Diagnostics;
using T9Boost.Core.Files;
using T9Boost.Core.Games;
using T9Boost.Core.Recovery;

namespace T9Boost.Windows.Tests;

/// <summary>Leituras do computador. Conferem coerência com o próprio Windows, não valores de um hardware específico.</summary>
public sealed class MachineTests
{
    [Fact]
    public void Pastas_do_sistema_sao_descobertas_e_protegidas()
    {
        var locations = WindowsLocations.Discover(new WindowsFilePlatform());
        var policy = new ProtectionPolicy(locations);

        Assert.Equal(Environment.GetFolderPath(Environment.SpecialFolder.Windows), locations.WindowsDirectory, ignoreCase: true);
        Assert.Contains(locations.PersonalFolders, f => f.Name == "Downloads");
        foreach (var path in new[]
        {
            Environment.SystemDirectory, locations.WindowsDirectory, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            locations.ProgramData, locations.LocalAppData, locations.RoamingAppData, Path.Combine(locations.UserProfile, ".ssh"),
        }) Assert.True(policy.CheckDirectoryLocation(path).IsProtected, path);
        foreach (var folder in locations.PersonalFolders) Assert.False(policy.CheckDirectoryLocation(folder.Path).IsProtected, folder.Path);
    }

    [Fact]
    public async Task Inventario_confere_com_o_windows()
    {
        var hardware = await new HardwareProbe().ReadAsync();

        Assert.NotNull(hardware.Cpu);
        Assert.Equal(Environment.ProcessorCount, hardware.Cpu.Threads);
        Assert.InRange(hardware.Cpu.Cores, 1, hardware.Cpu.Threads);
        Assert.Equal(Environment.OSVersion.Version.Build, hardware.Windows.Build);
        var system = Assert.Single(hardware.Volumes, v => v.IsSystem);
        Assert.Equal(new DriveInfo(system.Root).TotalSize, system.Total);
        Assert.InRange(hardware.Windows.BootedUtc, DateTime.UtcNow.AddDays(-30), DateTime.UtcNow);
    }

    [Fact]
    public async Task Monitoramento_reage_a_carga_real()
    {
        using var monitor = new LiveMonitor();
        monitor.Read();
        using var stop = new CancellationTokenSource();
        var load = Enumerable.Range(0, Environment.ProcessorCount).Select(_ => Task.Factory.StartNew(() =>
        {
            while (!stop.IsCancellationRequested) Thread.SpinWait(5000);
        }, TaskCreationOptions.LongRunning)).ToArray();
        await Task.Delay(2500);
        var sample = monitor.Read();
        stop.Cancel();
        await Task.WhenAll(load);

        Assert.InRange(sample.CpuPercent!.Value, 60, 100);
        Assert.Equal(Environment.ProcessorCount, sample.CpuThreads.Count);
        Assert.InRange(sample.CpuMhz!.Value, 200, 8000);
        Assert.Equal(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes, sample.Memory!.Total);
        Assert.InRange(sample.Memory.Available, 1, sample.Memory.Total);
        Assert.True(sample.Memory.Committed <= sample.Memory.CommitLimit);
    }

    [Fact]
    public async Task Processos_sao_agrupados_por_aplicativo_com_consumo()
    {
        var probe = new ProcessProbe();
        probe.Read();
        await Task.Delay(500);
        var usage = probe.Read();
        using var own = Process.GetCurrentProcess();

        var mine = Assert.Single(usage, u => u.Path is not null && PathGuard.Comparer.Equals(u.Path, Environment.ProcessPath));
        Assert.InRange(mine.PrivateBytes, own.PrivateMemorySize64 / 3, long.MaxValue);
        Assert.Contains(Environment.ProcessPath!, probe.RunningPaths(), PathGuard.Comparer);
    }

    [Fact]
    public void Leituras_do_sistema_nao_falham()
    {
        Assert.NotNull(SystemProbe.DeviceProblems());
        Assert.NotNull(SystemProbe.Events());
        Assert.NotNull(SystemProbe.Startup());
        Assert.NotNull(SystemProbe.PowerPlan().Name);
        _ = SystemProbe.RebootPending();
        _ = SystemProbe.GameModeEnabled();
        _ = SystemProbe.BackgroundRecordingEnabled();
        _ = SystemProbe.OnBattery();
        _ = CleaningCoordinator.RecycleBin();
        _ = GameDetector.Installed();
        Assert.NotEmpty(DriveHealthReader.Read());
    }

    [Fact]
    public async Task Diagnostico_completo_produz_nota_explicada()
    {
        using var monitor = new LiveMonitor();
        var snapshot = await new DiagnosticCollector(new HardwareProbe(), monitor).CollectAsync(TimeSpan.FromSeconds(2), null, default);
        var report = DiagnosticEngine.Evaluate(snapshot, DateTime.UtcNow);

        Assert.InRange(report.Score, 0, 100);
        Assert.Equal(Math.Max(0, 100 - report.Findings.Sum(f => f.Penalty)), report.Score);
        Assert.All(report.Findings, f => Assert.False(string.IsNullOrWhiteSpace(f.Evidence)));
        Assert.NotEmpty(report.Verified);
        Assert.Contains(report.Unavailable, u => u.Contains("emperatura"));
    }

    [Fact]
    public void Lista_de_recentes_e_lida_dos_atalhos_do_windows()
    {
        using var box = new Sandbox();
        var file = Sandbox.Write(Path.Combine(box.Downloads, "usado ontem.zip"));
        var folder = box.Dir("recentes");
        var type = Type.GetTypeFromProgID("WScript.Shell")!;
        dynamic shell = Activator.CreateInstance(type)!;
        dynamic shortcut = shell.CreateShortcut(Path.Combine(folder, "usado ontem.lnk"));
        shortcut.TargetPath = file;
        shortcut.Save();

        Dictionary<string, DateTime>? recent = null;
        var thread = new Thread(() => recent = RecentFiles.Read(folder));
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        Assert.Equal(DateTime.UtcNow, recent![file], TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task Jogo_aberto_pausa_as_analises_e_fechado_retoma()
    {
        using var box = new Sandbox();
        var directory = box.Dir("Jogos", "Exemplo");
        var executable = Path.Combine(directory, "jogo.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "ping.exe"), executable);
        using var guard = new ActivityGuard(new ProcessProbe());
        using (var game = Process.Start(new ProcessStartInfo(executable, "-n 60 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!)
        {
            await Task.Delay(500);
            guard.Start([new InstalledGame("Jogo de exemplo", "Teste", "1", directory, 0)], TimeSpan.FromMilliseconds(200));
            await Until(() => guard.RunningGame == "Jogo de exemplo");
            var waiting = Task.Run(() => guard.Gate.Wait(default));
            await Task.Delay(300);
            Assert.False(waiting.IsCompleted);
            game.Kill();
            game.WaitForExit();
            await waiting.WaitAsync(TimeSpan.FromSeconds(10));
        }

        await Until(() => guard.RunningGame is null);
    }

    [Fact]
    public void Abertura_de_ferramentas_recusa_destinos_fora_da_lista()
    {
        foreach (var target in new[] { "cmd.exe", "powershell.exe", @"C:\Windows\System32\cmd.exe", "https://exemplo.com", "https://pawnio.eu/outra", "https://pawnio.eu.exemplo.com/", "https://github.com.exemplo.com/restrit0/t9boost", "file:///c:/", "..\\cmd.exe", "" })
            Assert.False(Shell.OpenTool(target), target);
    }

    [Fact]
    public void Fechamento_de_aplicativos_nunca_atinge_o_windows()
    {
        Assert.Equal(0, Shell.RequestClose(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe")));
        Assert.True(Shell.IsProcessRunning("svchost"));
        Assert.All(new ProcessProbe().Read().Where(a => a.Path?.Contains("Windows Defender", StringComparison.OrdinalIgnoreCase) == true), a => Assert.False(a.HasWindow));
    }

    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++) await Task.Delay(100);
        Assert.True(condition());
    }
}

public sealed class ElevatedTests
{
    /// <summary>Pasta do T9Boost publicado, informada pelo pipeline.</summary>
    public static string? HelperDirectory => Environment.GetEnvironmentVariable("T9BOOST_PUBLISH") is { Length: > 0 } directory ? directory : null;

    [Fact]
    public void Formato_valido_e_aceito()
    {
        var request = new ElevatedRequest(ElevatedOperation.Clean, ["windows.temp", "windows.reports"], true, "T9Boost-" + Guid.NewGuid().ToString("N"));
        var parsed = ElevatedProtocol.Parse(ElevatedProtocol.Format(request).Split(' '));
        Assert.NotNull(parsed);
        Assert.Equal(request.Rules, parsed.Rules);
        Assert.True(parsed.Simulate);
    }

    [Theory]
    [InlineData("--operacao Clean --regras user.temp --simular True --canal {0}")] // Regra que não exige elevação.
    [InlineData("--operacao Clean --regras C:\\Windows --simular True --canal {0}")]
    [InlineData("--operacao Clean --regras - --simular True --canal {0}")]
    [InlineData("--operacao DriveHealth --regras windows.temp --simular True --canal {0}")]
    [InlineData("--operacao CpuDriverInstall --regras - --simular True --canal {0}")]
    [InlineData("--operacao CpuDriverInstall --regras 2.3.0 --simular False --canal {0}")]
    [InlineData("--operacao CpuDriverRemove --regras - --simular True --canal {0}")]
    [InlineData("--operacao CpuDriverInstall --regras automatico,automatico --simular False --canal {0}")]
    [InlineData("--operacao CpuDriverInstall --regras automatico --simular True --canal {0}")]
    [InlineData("--operacao CpuSensors --regras automatico --simular False --canal {0}")]
    [InlineData("--operacao CpuTaskRemove --regras automatico --simular False --canal {0}")]
    [InlineData("--operacao CpuSensors --regras - --simular False --canal {0} --operacao Clean")]
    [InlineData("--operacao 0 --regras windows.temp --simular True --canal {0}")]
    [InlineData("--operacao Executar --regras windows.temp --simular True --canal {0}")]
    [InlineData("--operacao Clean --regras windows.temp --simular talvez --canal {0}")]
    [InlineData("--operacao Clean --regras windows.temp --simular True --canal outro")]
    [InlineData("--operacao Clean --regras windows.temp --simular True --canal {0} --extra 1")]
    [InlineData("--operacao Clean --regras windows.temp --simular True")]
    public void Qualquer_desvio_do_formato_e_recusado(string command) =>
        Assert.Null(ElevatedProtocol.Parse(string.Format(command, "T9Boost-" + new string('a', 32)).Split(' ')));

    [WindowsFact(NeedsElevatedHelper = "Exige T9BOOST_PUBLISH com o T9Boost publicado.")]
    public async Task Processo_administrativo_devolve_resultados_pelo_canal()
    {
        var runner = new ElevatedRunner(HelperDirectory!);
        var simulated = await runner.RunAsync(ElevatedOperation.Clean, ["windows.temp"], simulate: true, null, default);
        Assert.Null(simulated.FirstOrDefault(m => m.Error is not null)?.Error);
        Assert.Equal("windows.temp", Assert.Single(simulated, m => m.Rule is not null).Rule!.RuleId);

        var drives = await runner.RunAsync(ElevatedOperation.DriveHealth, [], simulate: false, null, default);
        Assert.NotEmpty(drives.SelectMany(m => m.Drives ?? []));
    }

    [WindowsFact(NeedsElevatedHelper = "Exige T9BOOST_PUBLISH com o T9Boost publicado.")]
    public void Processo_administrativo_recusa_argumentos_desconhecidos()
    {
        using var process = Process.Start(new ProcessStartInfo(Path.Combine(HelperDirectory!, ElevatedProtocol.ExecutableName), "--operacao Executar --regras cmd.exe") { UseShellExecute = false })!;
        Assert.True(process.WaitForExit(20_000));
        Assert.Equal(87, process.ExitCode);
    }

    [WindowsFact(NeedsElevatedHelper = "Exige T9BOOST_PUBLISH com o T9Boost publicado.")]
    public async Task Limpeza_real_remove_so_o_que_a_regra_permite_e_fica_no_historico()
    {
        using var box = new Sandbox();
        var old = Sandbox.Write(Path.Combine(box.Locations.TempDirectory, "antigo.tmp"));
        var recent = Sandbox.Write(Path.Combine(box.Locations.TempDirectory, "recente.tmp"), date: DateTime.UtcNow);
        // O processo administrativo usa sempre as pastas reais do Windows: um arquivo descartável próprio comprova a limpeza.
        var system = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp", $"t9t-{Guid.NewGuid():N}.tmp");
        Sandbox.Write(system);
        var coordinator = new CleaningCoordinator(new CleaningEngine(box.CleaningEnvironment, new WindowsFilePlatform(), _ => false), new ElevatedRunner(HelperDirectory!), box.Journal);
        CleaningRule[] rules = [CleaningCatalog.Find("user.temp")!, CleaningCatalog.Find("windows.temp")!];

        var simulated = await coordinator.ExecuteAsync(rules, simulate: true, PauseGate.AlwaysOpen, null, default);
        Assert.True(simulated.Files >= 2 && File.Exists(old) && File.Exists(system));

        var report = await coordinator.ExecuteAsync(rules, simulate: false, PauseGate.AlwaysOpen, null, default);
        Assert.All(report.Results, r => Assert.False(r.Failed, r.Message));
        Assert.False(File.Exists(old));
        Assert.False(File.Exists(system));
        Assert.True(File.Exists(recent));
        Assert.Equal(2, box.Journal.Sessions().Count(s => s.Kind == OperationKind.Clean));
    }
}
