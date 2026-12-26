using System.Diagnostics;
using System.Globalization;
using System.IO;
using T9Boost.App.Services;
using T9Boost.App.ViewModels;
using T9Boost.Core.Cs2;
using T9Boost.Core.Recovery;
using T9Boost.Windows;

namespace T9Boost.App;

/// <summary>
/// CS2 Boost de ponta a ponta com um programa de teste chamado cs2.exe, cujo ritmo depende do arquivo gráfico. As medições são do
/// PresentMon de verdade; o Counter-Strike 2 não existe na integração contínua, e nada daqui comprova ganho no jogo.
/// </summary>
internal sealed partial class SelfTest
{
    private async Task Cs2BoostAsync()
    {
        if (Environment.GetEnvironmentVariable("T9BOOST_JOGO_DE_TESTE") is not { Length: > 0 } source) throw new InvalidOperationException("Falta T9BOOST_JOGO_DE_TESTE, a pasta do programa de teste.");
        var (boost, schemes) = (services.Cs2Boost, new WindowsPowerSchemes());
        var plan = schemes.Active();
        app.Model.Navigate("Cs2Boost");
        var page = (Cs2BoostViewModel)app.Model.Page;
        await UntilAsync(() => page.Status != "Procurando o jogo...", 30);
        Expect(page.Status == "Jogo não encontrado", $"Sem o jogo, a página diz: {page.Status}");
        await page.AnalyzeCommand.ExecuteAsync(null);
        Expect(page.Findings.SelectMany(g => g.Rows).Any(r => r.Finding.Action == Cs2Advisor.ChooseGame) && page.Findings.Count >= 3, "A análise sem o jogo não ofereceu apontar o cs2.exe.");
        Capture("cs2-sem-jogo");

        var steam = Path.Combine(output, "steam");
        var (binaries, video) = CreateGame(steam, source);
        var original = File.ReadAllBytes(video);
        boost.Locate = () => Cs2Locator.Find(steam, 111);
        boost.IsForeground = _ => true;
        boost.Scale = 0.1;
        services.Settings.Update(s => s with { Cs2 = s.Cs2 with { Profile = Cs2Profile.Competitive, Test = new() { CaptureSeconds = 60, WarmupSeconds = 30, Order = ExperimentOrder.Simple } } });
        boost.Refresh();
        await boost.ReactAsync();
        await UntilAsync(() => page.Status == "Jogo fechado", 20);
        Expect(page.Game.Contains("1.42.0.2", StringComparison.Ordinal) && page.Game.Contains("Jogador", StringComparison.Ordinal), $"Jogo identificado errado: {page.Game}");
        Expect(page.Optimizations.Any(o => o.Optimization.Id == "efeitos") && page.Optimizations.All(o => o.Status == "Não testada"), "Os ajustes do perfil não apareceram como não testados.");
        Expect(page.Findings.Count == 0, "A análise feita sem o jogo continuou na tela depois que ele apareceu.");
        Expect(page.FramesNotice is null, $"A medição de FPS não está liberada na máquina de teste: {page.FramesNotice}");

        Process? game = null;
        async Task OpenAsync()
        {
            game = Process.Start(new ProcessStartInfo(Path.Combine(binaries, "cs2.exe"), $"\"{video}\"") { UseShellExecute = false })!;
            await UntilAsync(() => services.Guard.Activity?.ProcessId == game.Id, 30);
            Expect(services.Guard.Activity?.ProcessId == game.Id, "O jogo de teste não foi reconhecido.");
        }

        async Task CloseAsync()
        {
            game!.Kill(); // Aberto por este autoteste.
            await game.WaitForExitAsync();
            game.Dispose();
            game = null;
            await UntilAsync(() => services.Guard.Activity is null, 30);
            await boost.ReactAsync();
        }

        try
        {
            // Benchmark: 20 ms por quadro, isto é, 50 FPS.
            await OpenAsync();
            var measuring = page.BenchmarkCommand.ExecuteAsync(null);
            await Task.Delay(500);
            app.Model.AnswerCommand.Execute("true");
            await Task.Delay(8000);
            _measures["cpu_durante_benchmark_cs2_percentual"] = await CpuAsync(TimeSpan.FromSeconds(6));
            await measuring.WaitAsync(TimeSpan.FromMinutes(3));
            var benchmark = boost.Store.Benchmarks().FirstOrDefault();
            Expect(benchmark is { Captures.Count: 3 }, "O benchmark não terminou com três capturas válidas.");
            if (benchmark?.Typical is { } typical)
            {
                _measures["cs2_sintetico"] = string.Create(CultureInfo.InvariantCulture, $"{typical.Frames.AverageFps:0.0} FPS, 1% low {typical.Frames.Low1:0.0}, GPU {typical.Frames.GpuBusyMs?.ToString("0.000", CultureInfo.InvariantCulture) ?? "indisponível"} ms, {typical.Frames.Runtime ?? "sem API"}, {typical.Frames.PresentMode ?? "medição simples"}, até a tela {typical.Frames.UntilDisplayedMs?.ToString("0.0", CultureInfo.InvariantCulture) ?? "indisponível"} ms");
                Expect(typical.Frames.AverageFps is > 42 and < 55, $"FPS medido fora do ritmo conhecido, de 50: {typical.Frames.AverageFps:0.0}");
                Expect(typical.Frames.Runtime is null == typical.Frames.PresentMode is null, "Os detalhes da captura vieram pela metade."); // Sem placa de vídeo, só existe a medição simples.
            }

            await UntilAsync(() => page.AverageFps != "Indisponível", 10);
            page.SetTabCommand.Execute("Overview");
            await Task.Delay(500);
            Capture("cs2-visao-geral");
            page.SetTabCommand.Execute("Benchmark");
            boost.Scale = 1; // A validação já é curta.
            await page.ValidateCommand.ExecuteAsync(null).WaitAsync(TimeSpan.FromMinutes(2));
            boost.Scale = 0.1;
            _measures["cs2_validacao"] = string.Join(" | ", page.Checks.Select(c => $"{c.Label}: {c.Value}"));
            Expect(page.Checks.Count(c => c.Label.StartsWith("OK", StringComparison.Ordinal)) >= 6, "A validação local não conferiu o que esta máquina tem.");
            Expect(File.ReadAllBytes(video).AsSpan().SequenceEqual(original), "A validação alterou o arquivo do jogo.");
            await Task.Delay(300);
            Capture("cs2-benchmark");

            // Uma mudança que melhora de verdade: precisa ser reconhecida e esperar a decisão.
            await TestAsync("efeitos");
            Expect(boost.Stage == Cs2Stage.Decide && boost.Test?.Verdict == Verdict.Beneficial, $"O ganho não foi reconhecido: {boost.Stage}, {boost.Test?.Verdict}, {boost.Store.Experiments(1).FirstOrDefault()?.Summary}");
            await UntilAsync(() => page.CanDecide, 10);
            page.SetTabCommand.Execute("Overview");
            await Task.Delay(400);
            Capture("cs2-decisao");
            await page.DecideCommand.ExecuteAsync("true");
            Expect(boost.Manager.Active() is [{ Name: "Efeitos" }] && Read(video, "setting.shaderquality") == "0", "A mudança aprovada não ficou em vigor.");

            // Uma mudança que piora: precisa ser reprovada e desfeita sozinha quando o jogo fecha.
            // A 41 FPS, 6 segundos dão cerca de 250 quadros, perto demais do mínimo de 200 quando a entrega em blocos corta um segundo.
            boost.Scale = 0.2;
            await TestAsync("sombras");
            boost.Scale = 0.1;
            Expect(boost.Store.Experiments(1) is [{ Verdict: Verdict.Regression }], $"A piora não foi reconhecida: {boost.Store.Experiments(1).FirstOrDefault()?.Summary}");
            await CloseAsync();
            Expect(Read(video, "setting.videocfg_shadow_quality") == "3" && Read(video, "setting.shaderquality") == "0" && boost.Manager.Active().Count == 1, "A mudança que piorou não foi desfeita sozinha, ou levou outra junto.");
        }
        finally
        {
            if (game is not null) await CloseAsync();
        }

        await Task.Delay(500);
        foreach (var tab in new[] { "Optimizations", "Playing", "Results" })
        {
            page.SetTabCommand.Execute(tab);
            if (tab == "Playing") await page.ReadProgramsCommand.ExecuteAsync(null);
            await Task.Delay(400);
            Capture($"cs2-{tab.ToLowerInvariant()}");
        }

        // Sem temperatura não há proteção térmica, e o perfil de energia Jogos não pode ser usado.
        Expect(boost.PowerObstacle() is not null && schemes.Active() == plan, "O perfil de energia Jogos ficou liberado sem a temperatura.");

        // O T9Boost fechou no meio de um teste: a mudança não pode ficar.
        var candidate = (await boost.CandidatesAsync()).First(o => o.Id == "sombras");
        boost.Manager.Apply($"Em teste: {candidate.Name}", candidate.Edits);
        boost.Store.Save(new Cs2Experiment { Id = "queda", StartedUtc = DateTime.UtcNow, OptimizationId = candidate.Id, Name = candidate.Name, Signature = candidate.Signature, Edits = candidate.Edits });
        Expect(Read(video, "setting.videocfg_shadow_quality") == "2" && await boost.RecoverAsync() is not null, "A queda no meio do teste não foi percebida.");
        Expect(Read(video, "setting.videocfg_shadow_quality") == "3" && boost.Store.Running() is null, "A mudança em teste ficou depois de uma queda.");

        // Pelo T9Recovery, como o usuário faria: o arquivo volta idêntico.
        app.Model.Navigate("Recovery");
        var recovery = (RecoveryViewModel)app.Model.Page;
        var row = recovery.Changes.FirstOrDefault(c => c.Change.Kind == ChangeKind.Cs2);
        Expect(row is not null, "O ajuste do CS2 não aparece no T9Recovery.");
        if (row is not null) await recovery.RevertCommand.ExecuteAsync(row);
        Expect(File.ReadAllBytes(video).AsSpan().SequenceEqual(original), "O arquivo do jogo não voltou idêntico ao original.");

        app.Model.Navigate("Cs2Boost");
        page.SetTabCommand.Execute("Overview");
        await Task.Delay(1500);
        _measures["memoria_cs2_boost_mb"] = PrivateMegabytes();
        _measures["cpu_cs2_boost_percentual"] = await CpuAsync(TimeSpan.FromSeconds(8));

        async Task TestAsync(string id)
        {
            await UntilAsync(() => page.Optimizations.Any(o => o.Optimization.Id == id) && page.IsIdle, 15);
            await page.TestOneCommand.ExecuteAsync(page.Optimizations.First(o => o.Optimization.Id == id));
            Expect(boost.Stage == Cs2Stage.Measure, $"O teste de {id} não começou medindo sem a mudança: {boost.Stage}");
            await page.MeasureCommand.ExecuteAsync(null).WaitAsync(TimeSpan.FromMinutes(2));
            Expect(boost.Stage == Cs2Stage.CloseGame, $"O teste de {id} não pediu para fechar o jogo: {boost.Stage}. {string.Join(" ", boost.Test?.Captures.Select(c => c.Capture.Problem).OfType<string>() ?? [])}");
            await CloseAsync();
            Expect(boost.Stage == Cs2Stage.OpenGame, $"A mudança de {id} não foi aplicada com o jogo fechado: {boost.Stage}");
            await OpenAsync();
            await page.MeasureCommand.ExecuteAsync(null).WaitAsync(TimeSpan.FromMinutes(2));
        }
    }

    private static (string Binaries, string Video) CreateGame(string steam, string source)
    {
        var directory = Path.Combine(steam, "steamapps", "common", "Counter-Strike Global Offensive", "game");
        var binaries = Path.Combine(directory, "bin", "win64");
        Directory.CreateDirectory(binaries);
        foreach (var file in Directory.EnumerateFiles(source)) File.Copy(file, Path.Combine(binaries, Path.GetFileName(file)));
        Write(Path.Combine(directory, "csgo", "steam.inf"), "ClientVersion=2000955\nPatchVersion=1.42.0.2\nappID=730\n");
        Write(Path.Combine(steam, "steamapps", "appmanifest_730.acf"), "\"AppState\"\n{\n\"appid\" \"730\"\n\"StateFlags\" \"4\"\n\"buildid\" \"987\"\n\"installdir\" \"Counter-Strike Global Offensive\"\n}");
        Write(Path.Combine(steam, "config", "loginusers.vdf"), $"\"users\"\n{{\n\"{76561197960265728 + 111}\"\n{{\n\"PersonaName\" \"Jogador\"\n}}\n}}");
        var settings = new Dictionary<string, string>
        {
            ["Version"] = "17", ["setting.defaultres"] = "1920", ["setting.defaultresheight"] = "1080", ["setting.fullscreen"] = "0", [VideoOptions.VSync] = "0", [VideoOptions.Msaa] = "4", [VideoOptions.Cmaa] = "0", [VideoOptions.Shadows] = "3", [VideoOptions.DynamicShadows] = "1",
            [VideoOptions.Textures] = "2", [VideoOptions.Filtering] = "3", [VideoOptions.Shaders] = "1", [VideoOptions.Particles] = "1", [VideoOptions.Occlusion] = "2", [VideoOptions.Parallax] = "0", [VideoOptions.Hdr] = "3", [VideoOptions.Fsr] = "0", [VideoOptions.Reflex] = "1", ["setting.desconhecida"] = "7",
        };
        var video = Path.Combine(steam, "userdata", "111", "730", "local", "cfg", "cs2_video.txt");
        Write(video, "\"video.cfg\"\n{\n" + string.Concat(settings.Select(s => $"\t\"{s.Key}\"\t\t\"{s.Value}\"\n")) + "}\n");
        return (binaries, video);

        static void Write(string file, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, text);
        }
    }

    private static string? Read(string video, string key) => ValveDocument.Parse(File.ReadAllBytes(video))?[key];

    private static async Task UntilAsync(Func<bool> condition, int seconds)
    {
        var limit = Stopwatch.StartNew();
        while (!condition() && limit.Elapsed < TimeSpan.FromSeconds(seconds)) await Task.Delay(200);
    }
}
