using T9Boost.App.Services;
using T9Boost.App.ViewModels;
using T9Boost.Core.CpuBoost;
using T9Boost.Core.Recovery;
using T9Boost.Windows;

namespace T9Boost.App;

/// <summary>CPU Boost pelos mesmos comandos dos botões, com os planos de energia de verdade da máquina de teste.</summary>
internal sealed partial class SelfTest
{
    private async Task CpuBoostAsync()
    {
        var schemes = new WindowsPowerSchemes();
        var original = schemes.Active();
        var boost = services.CpuBoost;
        boost.Scale = 0.1;
        app.Model.Navigate("CpuBoost");
        var page = (CpuBoostViewModel)app.Model.Page;
        await IdleAsync(page);
        for (var i = 0; i < 100 && page.Machine.Count == 0; i++) await Task.Delay(200);
        Expect(page.Machine.Count > 0 && page.Capabilities.Count > 6 && page.Profiles.Count == 4, "O CPU Boost não identificou o computador.");
        Expect(page.Profiles.Single(p => p.IsActive).Profile == CpuProfile.Original, "O CPU Boost começou com um perfil ativo.");
        // A máquina virtual não informa a temperatura: a página precisa dizer isso, e não mostrar um número.
        Expect(page.HasTemperature || page.Temperature.Text == "N/D" && page.Advice.Any(a => a.Advice.Action == AdviceAction.ActivateSensor), "A falta de temperatura não foi informada.");

        await ApplyAsync(page, CpuProfile.Eco, "false");
        Expect(schemes.Active() == original, "Cancelar a confirmação trocou o plano de energia.");
        await ApplyAsync(page, CpuProfile.Eco, "true");
        Expect(schemes.Active() == PowerProfiles.SchemeId && schemes.Read(PowerProfiles.SchemeId, PowerSetting.BoostMode).Plugged == 0, "O perfil Eco não foi aplicado no Windows.");
        page.SetTabCommand.Execute("Profiles");
        await Task.Delay(500);
        Capture("cpu-perfis");
        await ApplyAsync(page, CpuProfile.Gaming, "true");
        Expect(page.Profiles.Single(p => p.IsActive).Profile == CpuProfile.Gaming, "A troca de perfil não apareceu na página.");
        await page.UndoCommand.ExecuteAsync(null);
        Expect(page.Profiles.Single(p => p.IsActive).Profile == CpuProfile.Eco, "Desfazer não voltou ao perfil anterior.");

        page.SetTabCommand.Execute("Benchmark");
        await page.BenchmarkCommand.ExecuteAsync("Quick");
        await page.BenchmarkCommand.ExecuteAsync("Quick");
        var results = boost.Store.Benchmarks();
        Expect(results.Count == 2 && results.All(r => r is { IsComplete: true, Errors: 0, SingleScore: > 0, MultiScore: > 0 }), "O benchmark não terminou com pontuação e sem erros.");
        await Task.Delay(400);
        Capture("cpu-benchmark");
        boost.Scale = 2;
        var cancelled = page.BenchmarkCommand.ExecuteAsync("Quick");
        await Task.Delay(9000);
        page.CancelCommand.Execute(null);
        await cancelled.WaitAsync(TimeSpan.FromSeconds(10));
        Expect(boost.Store.Benchmarks()[0] is { IsComplete: false, MultiScore: null }, "Um benchmark cancelado gerou resultado.");
        if (!page.HasTemperature)
            Expect(await FailsAsync(() => boost.StabilityAsync(TimeSpan.FromSeconds(5), new Progress<TestProgress>(), default)), "O teste de estabilidade começou sem poder ver a temperatura.");

        // Pelo T9Recovery, como o usuário faria.
        app.Model.Navigate("Recovery");
        var recovery = (RecoveryViewModel)app.Model.Page;
        var row = recovery.Changes.FirstOrDefault(c => c.Change.Kind == ChangeKind.Power);
        Expect(row is not null, "O perfil aplicado não aparece no T9Recovery.");
        if (row is not null) await recovery.RevertCommand.ExecuteAsync(row);
        Expect(schemes.Active() == original && !schemes.Exists(PowerProfiles.SchemeId), "O plano de energia original não foi restaurado.");

        app.Model.Navigate("CpuBoost");
        Expect(!page.CanUndo && page.Profiles.Single(p => p.IsActive).Profile == CpuProfile.Original, "A página não percebeu a restauração.");
        page.SetTabCommand.Execute("Overview");
        await Task.Delay(1500);
        foreach (var tab in new[] { "Tuning", "Thermal", "Stability", "History", "Advanced" })
        {
            page.SetTabCommand.Execute(tab);
            await Task.Delay(400);
            Capture($"cpu-{tab.ToLowerInvariant()}");
        }

        foreach (var offset in new[] { 640, 1280 })
        {
            Scroll(app.Window!, offset);
            await Task.Delay(300);
            Capture($"cpu-advanced-{offset}");
        }

        Scroll(app.Window!, 0);

        // O que a página custa enquanto está à vista, com leituras a cada segundo.
        page.SetTabCommand.Execute("Overview");
        await Task.Delay(1500);
        _measures["memoria_cpu_boost_mb"] = PrivateMegabytes();
        _measures["cpu_cpu_boost_percentual"] = await CpuAsync(TimeSpan.FromSeconds(10));
    }

    private async Task CpuReadingsAsync()
    {
        app.Model.Navigate("CpuBoost");
        var (boost, page) = (services.CpuBoost, (CpuBoostViewModel)app.Model.Page);
        page.SetTabCommand.Execute("Overview");
        await Task.Delay(600);

        // Leituras inventadas, só para fotografar a página como fica com os sensores que a máquina virtual não tem.
        PerformanceState? state = null;
        for (var i = 90; i >= 0; i--)
        {
            state = services.Performance.Process(new()
            {
                TakenUtc = DateTime.UtcNow.AddSeconds(-i), CpuPercent = 22 + i % 7, CpuThreads = [.. Enumerable.Range(0, 16).Select(t => (t * 13 + i) % 60d)], CpuMhz = 4450, CpuEffectiveMhz = 3900, CpuTemperature = 84 + i % 4, CpuWatts = 78, CpuVolts = 1.331,
                CpuPerformanceLimit = 100, CpuThrottling = false, CpuLimit = new(90, "teste"), Fans = [new("CPU Fan", 1480, true), new("System Fan #1", 910, false)], BoardTemperature = 41, GpuPercent = 12, GpuTemperature = 48,
            });
            boost.OnUpdated(state);
        }

        page.Show(state!);
        Expect(page is { HasTemperature: true, Power: "78 W" } && page.Fans is not null && page.Temperature.Text.Contains("84", StringComparison.Ordinal), "As leituras do processador não chegaram à página.");
        Expect(page.Capabilities.Any(c => c.Name == "Temperatura do processador" && c.Level == "Disponível"), "A compatibilidade não percebeu a leitura ativa.");
        Capture("cpu-leituras");
        Scroll(app.Window!, 640);
        Capture("cpu-leituras-2");
        Scroll(app.Window!, 0);
    }

    private async Task ApplyAsync(CpuBoostViewModel page, CpuProfile profile, string answer)
    {
        var applying = page.ApplyCommand.ExecuteAsync(page.Profiles.Single(p => p.Profile == profile));
        await Task.Delay(400);
        app.Model.AnswerCommand.Execute(answer);
        await applying.WaitAsync(TimeSpan.FromSeconds(30));
    }

    private static async Task<bool> FailsAsync(Func<Task> action)
    {
        try
        {
            await action();
            return false;
        }
        catch (InvalidOperationException)
        {
            return true;
        }
    }
}
