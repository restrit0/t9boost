using T9Boost.Core.CpuBoost;
using T9Boost.Core.Diagnostics;
using T9Boost.Core.Performance;
using T9Boost.Core.Persistence;

namespace T9Boost.Core.Tests;

public class CpuBoostTests
{
    private static readonly DateTime Start = new(2026, 12, 25, 12, 0, 0, DateTimeKind.Utc);
    private static readonly ThermalLimit Limit = new(90, "teste");

    private static LiveSample Sample(int second, double? celsius, double load = 50, double? watts = null, bool limit = true) => new()
    {
        TakenUtc = Start.AddSeconds(second), CpuTemperature = celsius, CpuPercent = load, CpuWatts = watts, CpuMhz = 4400,
        CpuLimit = limit && celsius is not null ? Limit : null, CpuThrottling = limit && celsius is { } c ? c >= 89.5 : null,
    };

    private static ThermalDiagnosis Diagnose(Func<int, LiveSample> sample, int seconds = 60, int? tdp = null)
    {
        var advisor = new ThermalAdvisor();
        for (var i = 0; i <= seconds; i++) advisor.Add(sample(i));
        return advisor.Evaluate(tdp);
    }

    [Theory]
    [InlineData("AMD Ryzen 7 5800X 8-Core Processor", "5800X", "Zen 3", true, true, true, 105)]
    [InlineData("AMD Ryzen 7 5800X3D 8-Core Processor", "5800X3D", "Zen 3", false, false, null, null)]
    [InlineData("AMD Ryzen 5 3600 6-Core Processor", "3600", "Zen 2", true, true, false, null)]
    [InlineData("AMD Ryzen 5 5600G with Radeon Graphics", "5600G", "Zen 3", true, null, null, null)]
    [InlineData("AMD Ryzen 7 PRO 5750G with Radeon Graphics", "5750G", "Zen 3", null, null, null, null)]
    [InlineData("AMD Ryzen 7 5800H with Radeon Graphics", "5800H", null, null, null, null, null)]
    [InlineData("AMD EPYC 7763 64-Core Processor", null, null, null, null, null, null)]
    public void Processadores_amd_so_recebem_recursos_confirmados(string name, string? model, string? architecture, bool? unlocked, bool? pbo, bool? curve, int? tdp)
    {
        var cpu = CpuIdentity.Parse(name, "AMD");
        Assert.Equal((CpuVendor.Amd, model, architecture, unlocked, pbo, curve, tdp), (cpu.Vendor, cpu.Model, cpu.Architecture, cpu.Unlocked, cpu.HasPbo, cpu.HasCurveOptimizer, cpu.TdpWatts));
    }

    [Theory]
    [InlineData("13th Gen Intel(R) Core(TM) i7-13700K", "13700K", "Raptor Lake", true, false)]
    [InlineData("Intel(R) Core(TM) i5-9400F CPU @ 2.90GHz", "9400F", "Coffee Lake", false, false)]
    [InlineData("11th Gen Intel(R) Core(TM) i7-1165G7 @ 2.80GHz", "1165G7", null, false, true)]
    [InlineData("Intel(R) Core(TM) Ultra 9 285K", "285K", null, true, false)]
    [InlineData("Intel(R) Xeon(R) Platinum 8370C CPU @ 2.80GHz", null, null, null, false)]
    public void Processadores_intel_respeitam_a_trava_do_fabricante(string name, string? model, string? architecture, bool? unlocked, bool mobile)
    {
        var cpu = CpuIdentity.Parse(name, "Intel");
        Assert.Equal((CpuVendor.Intel, model, architecture, unlocked, mobile), (cpu.Vendor, cpu.Model, cpu.Architecture, cpu.Unlocked, cpu.IsMobile));
    }

    [Theory]
    [InlineData("B550M AORUS ELITE", "B550", CpuVendor.Amd, true)]
    [InlineData("A520M-A PRO", "A520", CpuVendor.Amd, false)]
    [InlineData("PRIME Z790-P WIFI", "Z790", CpuVendor.Intel, true)]
    [InlineData("ROG STRIX B760-F GAMING WIFI", "B760", CpuVendor.Intel, false)]
    [InlineData("X670E AORUS MASTER", "X670", CpuVendor.Amd, true)]
    [InlineData("0XJ5V7", null, CpuVendor.Intel, null)]
    [InlineData("Virtual Machine", null, CpuVendor.Intel, null)]
    public void O_chipset_vem_do_nome_da_placa(string board, string? chipset, CpuVendor vendor, bool? overclock)
    {
        Assert.Equal(chipset, Chipsets.FromBoard(board));
        Assert.Equal(overclock, Chipsets.AllowsOverclock(chipset, vendor));
    }

    [Fact]
    public void A_matriz_nao_promete_controle_direto_do_que_so_existe_na_bios()
    {
        var all = Enum.GetValues<PowerSetting>().ToHashSet();
        var mine = Compatibility.Build(new(CpuIdentity.Parse("AMD Ryzen 7 5800X 8-Core Processor", "AMD"), "B550", Sample(0, 60, watts: 80), true, all));
        SupportLevel Level(IReadOnlyList<Capability> list, string name) => list.Single(c => c.Name.StartsWith(name, StringComparison.Ordinal)).Level;
        Assert.Equal(SupportLevel.Available, Level(mine, "Perfis"));
        Assert.Equal(SupportLevel.Available, Level(mine, "Temperatura"));
        Assert.Equal(SupportLevel.RequiresOfficialTool, Level(mine, "Eco Mode"));
        Assert.Equal(SupportLevel.RequiresBios, Level(mine, "Curve Optimizer"));
        Assert.Equal(SupportLevel.Unknown, Level(mine, "Controle das ventoinhas"));
        Assert.Equal(SupportLevel.NotSupported, Level(mine, "Leitura das ventoinhas"));

        var locked = Compatibility.Build(new(CpuIdentity.Parse("Intel(R) Core(TM) i5-9400F CPU @ 2.90GHz", "Intel"), "B365", null, false, new HashSet<PowerSetting>()));
        Assert.Equal(SupportLevel.NotSupported, Level(locked, "Perfis"));
        Assert.Equal(SupportLevel.Unknown, Level(locked, "Temperatura"));
        Assert.Equal(SupportLevel.NotSupported, Level(locked, "Undervolt"));
        Assert.Equal(SupportLevel.NotSupported, Level(locked, "Overclock"));
        Assert.Equal(SupportLevel.NotSupported, Level(Compatibility.Build(new(CpuIdentity.Parse("AMD Ryzen 7 5800X 8-Core Processor", "AMD"), "A520", null, false, all)), "Curve Optimizer"));
    }

    [Fact]
    public void Os_perfis_nunca_fixam_a_frequencia_maxima()
    {
        foreach (var profile in new[] { CpuProfile.Eco, CpuProfile.Balanced, CpuProfile.Gaming })
        {
            var values = PowerProfiles.Find(profile)!.Values;
            Assert.Equal(Enum.GetValues<PowerSetting>().Length, values.Count);
            Assert.True(values[PowerSetting.MinimumState].Plugged <= 5);
            Assert.Equal(1u, values[PowerSetting.CoolingPolicy].Plugged);
        }

        Assert.All(PowerProfiles.Find(CpuProfile.Gaming)!.Values.Values, v => Assert.Null(v.Battery));
        Assert.Null(PowerProfiles.Find(CpuProfile.Original));
    }

    [Fact]
    public void Diagnostico_considera_uso_limite_e_tempo()
    {
        Assert.Equal(HealthRating.Unknown, Diagnose(i => Sample(i, 50), seconds: 10).Rating);
        Assert.Equal(AdviceAction.ActivateSensor, Diagnose(i => Sample(i, null)).Advice.Single().Action);
        Assert.Equal(HealthRating.Excellent, Diagnose(i => Sample(i, 45, load: 5)).Rating);
        Assert.Equal(HealthRating.Normal, Diagnose(i => Sample(i, 70, load: 70)).Rating);
        Assert.Equal(HealthRating.Attention, Diagnose(i => Sample(i, 70, load: 8)).Rating);
        Assert.Equal(HealthRating.High, Diagnose(i => Sample(i, 84, load: 95)).Rating);
        Assert.Equal(HealthRating.Critical, Diagnose(i => Sample(i, 90, load: 95)).Rating);
        Assert.Contains("consumo", Diagnose(i => Sample(i, 50, load: 4, watts: 70), tdp: 105).Title, StringComparison.Ordinal);
        Assert.Equal(HealthRating.Unknown, Diagnose(i => Sample(i, 85, limit: false)).Rating);
    }

    [Fact]
    public void Um_pico_nao_e_tratado_como_aquecimento_continuo()
    {
        var spike = Diagnose(i => Sample(i, i >= 58 ? 86 : 60, load: 40));
        Assert.Equal(HealthRating.Normal, spike.Rating);
        Assert.Contains("momentâneo", spike.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void Leituras_antigas_nao_contaminam_o_diagnostico()
    {
        var advisor = new ThermalAdvisor();
        for (var i = 0; i < 40; i++) advisor.Add(Sample(i, 90, load: 100));
        for (var i = 400; i < 430; i++) advisor.Add(Sample(i, 45, load: 5));
        Assert.Equal(HealthRating.Excellent, advisor.Evaluate().Rating);
    }

    [Fact]
    public void O_calculo_do_teste_da_sempre_o_mesmo_resultado()
    {
        var results = Enumerable.Range(0, CpuWorkload.Variants).Select(CpuWorkload.Compute).ToArray();
        Assert.True(Enumerable.Range(0, CpuWorkload.Variants).All(CpuWorkload.Run), string.Join(", ", results.Select(r => $"0x{r:X16}")));
        Assert.Equal(results.Length, results.Distinct().Count());
    }

    [Fact]
    public void A_protecao_encerra_o_teste_por_calor_ou_por_falta_de_leitura()
    {
        var guard = new ThermalGuard(true);
        Assert.Equal(StopReason.Temperature, guard.Update(Sample(0, 93)));

        guard = new(true);
        for (var i = 0; i < 15; i++) Assert.Equal(StopReason.None, guard.Update(Sample(i, 90)));
        Assert.Equal(StopReason.Temperature, guard.Update(Sample(15, 90)));

        guard = new(true); // Um pico que passa zera a contagem.
        for (var i = 0; i < 40; i++) Assert.Equal(StopReason.None, guard.Update(Sample(i, i % 10 == 9 ? 80 : 90)));

        guard = new(true);
        for (var i = 0; i < 15; i++) Assert.Equal(StopReason.None, guard.Update(Sample(i, null)));
        Assert.Equal(StopReason.SensorLost, guard.Update(Sample(15, null)));

        guard = new(false);
        for (var i = 0; i < 60; i++) Assert.Equal(StopReason.None, guard.Update(Sample(i, null)));
    }

    private static TestConditions Conditions(double? background = 3, double? temperature = 45) => new("CPU", 16, false, background, temperature, "Equilibrado");

    private static CpuTestRunner Runner(int? hardwareErrors = 0) => new(new CpuLoad(), 2, _ => hardwareErrors);

    [Fact]
    public async Task Benchmark_mede_de_verdade_e_registra_as_leituras()
    {
        var runner = Runner();
        var running = runner.BenchmarkAsync(BenchmarkKind.Quick, Conditions(), null, CancellationToken.None, scale: 0.05);
        while (!running.IsCompleted)
        {
            runner.Add(new() { CpuTemperature = 70, CpuWatts = 90, CpuMhz = 4500, CpuLimit = Limit, CpuThrottling = false });
            await Task.Delay(30);
        }

        var result = await running;
        Assert.True(result.IsComplete && result.SingleScore > 0 && result.MultiScore > 0 && result.Errors == 0);
        Assert.Equal((70, 90, 4500), (result.Readings.AverageTemperature, result.Readings.AverageWatts, result.Readings.AverageMhz));
        Assert.Equal(result.MultiScore / 90, result.Efficiency);
    }

    [Fact]
    public async Task Cancelar_em_qualquer_instante_nunca_gera_pontuacao()
    {
        for (var i = 0; i < 150; i++)
        {
            using var cancellation = new CancellationTokenSource();
            var running = Runner().BenchmarkAsync(BenchmarkKind.Full, Conditions(), null, cancellation.Token);
            await Task.Delay(i % 12);
            var stopping = Task.Run(cancellation.Cancel);
            var result = await running;
            await stopping;
            Assert.Equal((StopReason.Cancelled, null, null), (result.Stop, result.SingleScore, result.MultiScore));
        }
    }

    [Fact]
    public async Task Cancelar_ou_superaquecer_encerra_na_hora_e_sem_pontuacao()
    {
        using var cancellation = new CancellationTokenSource(200);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var cancelled = await Runner().BenchmarkAsync(BenchmarkKind.Full, Conditions(), null, cancellation.Token);
        Assert.Equal((StopReason.Cancelled, null, null), (cancelled.Stop, cancelled.SingleScore, cancelled.MultiScore));

        var runner = Runner();
        var hot = runner.StabilityAsync("a", TimeSpan.FromMinutes(5), "", null, CancellationToken.None);
        await Task.Delay(200);
        runner.Add(new() { CpuTemperature = 99, CpuLimit = Limit });
        Assert.Equal(StabilityVerdict.StoppedByTemperature, (await hot).Verdict);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10));
        Assert.True((await runner.BenchmarkAsync(BenchmarkKind.Quick, Conditions(), null, CancellationToken.None, scale: 0.02)).IsComplete); // Livre para o próximo.
    }

    [Fact]
    public async Task Dois_testes_ao_mesmo_tempo_sao_recusados()
    {
        var runner = Runner();
        var first = runner.BenchmarkAsync(BenchmarkKind.Quick, Conditions(), null, CancellationToken.None, scale: 0.05);
        await Assert.ThrowsAsync<InvalidOperationException>(() => runner.BenchmarkAsync(BenchmarkKind.Quick, Conditions(), null, CancellationToken.None));
        Assert.True((await first).IsComplete);
    }

    [Fact]
    public async Task O_teste_de_estabilidade_nao_garante_alem_do_que_mediu()
    {
        var clean = await Runner().StabilityAsync("a", TimeSpan.FromSeconds(1), "", null, CancellationToken.None, requiresTemperature: false);
        Assert.Equal((StabilityVerdict.NoErrors, true), (clean.Verdict, clean.NeedsLongerTest));
        Assert.True(clean.Blocks > 0);
        var reported = await Runner(hardwareErrors: 1).StabilityAsync("a", TimeSpan.FromSeconds(0.3), "", null, CancellationToken.None, requiresTemperature: false);
        Assert.Equal(StabilityVerdict.Unstable, reported.Verdict);
        Assert.Equal(StabilityVerdict.Unstable, (clean with { Errors = 1 }).Verdict);
        Assert.Equal(StabilityVerdict.Inconclusive, (clean with { Interrupted = true }).Verdict);
        Assert.False((clean with { DurationSeconds = 3600 }).NeedsLongerTest);
    }

    private static BenchmarkResult Result(double single, double multi, double? celsius = null, double? watts = null, double mhz = 4400) => new()
    {
        Id = Guid.NewGuid().ToString("N"), StartedUtc = Start, Kind = BenchmarkKind.Quick, Conditions = Conditions(), SingleScore = single, MultiScore = multi,
        Readings = new() { AverageTemperature = celsius, MaximumTemperature = celsius, SettledTemperature = celsius, AverageWatts = watts, AverageMhz = mhz },
    };

    [Fact]
    public void So_resultados_equivalentes_sao_comparados()
    {
        var before = Result(100, 800, 85, 130);
        var comparison = BenchmarkComparison.Of(before, Result(88, 760, 70, 90));
        Assert.Null(comparison.Refusal);
        Assert.Equal(("-12,0%", false), (comparison.Lines[0].Difference, comparison.Lines[0].IsBetter!.Value));
        Assert.Contains(comparison.Lines, l => l is { Name: "Temperatura média", Difference: "-15 °C", IsBetter: true });
        Assert.Contains(comparison.Lines, l => l.Name == "Pontos por watt" && l.IsBetter == true);
        Assert.Null(BenchmarkComparison.Of(before, Result(101, 805, 85, 130)).Lines[0].IsBetter); // Dentro da variação normal.

        Assert.NotNull(BenchmarkComparison.Of(before, before with { Kind = BenchmarkKind.Full }).Refusal);
        Assert.NotNull(BenchmarkComparison.Of(before, before with { Conditions = Conditions() with { OnBattery = true } }).Refusal);
        Assert.NotNull(BenchmarkComparison.Of(before, before with { Conditions = Conditions(background: 40) }).Refusal);
        Assert.NotNull(BenchmarkComparison.Of(before, before with { Stop = StopReason.Cancelled }).Refusal);
        Assert.NotNull(BenchmarkComparison.Of(before, before with { Workload = 99 }).Refusal);
    }

    [Fact]
    public void Frequencia_mantida_com_desempenho_menor_e_apontada()
    {
        Assert.Contains(BenchmarkComparison.Of(Result(100, 800), Result(100, 700)).Notes, n => n.Contains("pulando ciclos", StringComparison.Ordinal));
        Assert.Empty(BenchmarkComparison.Of(Result(100, 800), Result(88, 700, mhz: 3800)).Notes);
    }

    [Fact]
    public void Um_ajuste_so_fica_com_beneficio_comprovado()
    {
        var before = Result(100, 800, 88, 130);
        Assert.True(AutoTuning.Judge(TuningGoal.Cooler, before, Result(82, 690, 68, 85)).Keep);
        Assert.False(AutoTuning.Judge(TuningGoal.Cooler, before, Result(100, 800, 87, 129)).Keep);
        Assert.False(AutoTuning.Judge(TuningGoal.Cooler, Result(100, 800), Result(82, 690)).Keep); // Sem sensores não há prova.
        Assert.False(AutoTuning.Judge(TuningGoal.Cooler, before, Result(82, 690, 68, 85) with { Errors = 1 }).Keep);
        Assert.False(AutoTuning.Judge(TuningGoal.Cooler, before, Result(82, 690, 68, 85) with { Stop = StopReason.Temperature }).Keep);
        Assert.True(AutoTuning.Judge(TuningGoal.Faster, before, Result(104, 830, 89, 135)).Keep);
        Assert.False(AutoTuning.Judge(TuningGoal.Faster, before, Result(100.5, 803, 88, 130)).Keep);
        Assert.False(AutoTuning.Judge(TuningGoal.Faster, before, Result(104, 830, 95, 150)).Keep);
    }

    [Fact]
    public void O_historico_guarda_uma_hora_com_memoria_fixa()
    {
        var history = new MetricHistory();
        for (var i = 0; i < 7200; i++) history.Add(Sample(i, i < 3600 ? 80 : 50));
        var now = Start.AddSeconds(7199);
        Assert.All(history.Read(CpuMetric.Temperature, TimeSpan.FromMinutes(60), now), v => Assert.Equal(50, v, 1));
        Assert.InRange(history.Read(CpuMetric.Temperature, TimeSpan.FromMinutes(1), now).Count, 25, 35);
        Assert.Empty(history.Read(CpuMetric.Power, TimeSpan.FromMinutes(5), now)); // O que não foi medido não vira zero.
        Assert.Equal(4400, history.MaximumMhz);
    }

    [Fact]
    public void O_periodo_da_sessao_e_o_relatorio_nao_inventam_leituras()
    {
        var history = new MetricHistory();
        for (var i = 0; i < 10800; i += 2) history.Add(Sample(i, i < 5400 ? 80 : 50) with { Fans = i < 5400 ? [new("CPU Fan", 1500, true)] : [] }, i < 60 ? 100 : null);
        var now = Start.AddSeconds(10799);
        var session = history.Read(CpuMetric.Temperature, MetricHistory.Session, now);
        Assert.InRange(session.Count, 100, 120);
        Assert.Equal((80, 50), ((int)Math.Round(session[0]), (int)Math.Round(session[^1])));
        Assert.Equal(1500, history.Read(CpuMetric.FanSpeed, MetricHistory.Session, now)[0], 1);
        Assert.Empty(history.Read(CpuMetric.FanSpeed, TimeSpan.FromMinutes(5), now));

        var brief = new MetricHistory();
        for (var i = 0; i < 90; i += 2) brief.Add(Sample(i, 60));
        Assert.Equal(46, brief.ToCsv(MetricHistory.Session, Start.AddSeconds(89)).Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Length);

        var lines = history.ToCsv(TimeSpan.FromMinutes(5), now).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.InRange(lines.Length, 145, 152);
        Assert.All(lines, l => Assert.Equal(7, l.Count(c => c == ';')));
        Assert.EndsWith(";;", lines[^1], StringComparison.Ordinal);
    }

    [Fact]
    public void Um_teste_interrompido_pela_queda_do_computador_aparece_na_volta()
    {
        using var sandbox = new Sandbox();
        var database = sandbox.Database;
        var id = new CpuBoostStore(database).BeginStability(TimeSpan.FromMinutes(5), "Eco");
        var store = new CpuBoostStore(database);
        Assert.Empty(store.StabilityTests());
        var found = Assert.Single(store.CloseInterrupted(_ => 2));
        Assert.Equal((id, StabilityVerdict.Unstable), (found.Id, found.Verdict));
        Assert.Equal(id, Assert.Single(store.StabilityTests()).Id);
        Assert.Empty(store.CloseInterrupted(_ => 0));

        store.Save(Result(100, 800, 70, 90));
        store.Save(new OptimizationRecord { Id = "x", AppliedUtc = Start, Profile = CpuProfile.Eco, Changes = [new(PowerSetting.BoostMode, 2, 0, 0)] });
        Assert.Equal(800, Assert.Single(store.Benchmarks()).MultiScore);
        Assert.True(Assert.Single(store.Optimizations()).Changes[0].Confirmed);
    }

    /// <summary>Planos de energia em memória, com falhas programáveis.</summary>
    private sealed class FakeSchemes : IPowerSchemes
    {
        public static readonly Guid High = new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");
        public Dictionary<Guid, Dictionary<PowerSetting, PowerValue>> Plans { get; } = new()
        {
            [PowerProfiles.WindowsBalanced] = Enum.GetValues<PowerSetting>().ToDictionary(s => s, s => new PowerValue(s == PowerSetting.MaximumState ? 100u : 2u, 1)),
            [High] = Enum.GetValues<PowerSetting>().ToDictionary(s => s, _ => new PowerValue(100, 100)),
        };

        public Guid Selected { get; set; } = High;
        public string? Fail { get; set; }
        public bool IgnoreWrites { get; set; }
        public Guid Active() => Selected;
        public bool Exists(Guid scheme) => Plans.ContainsKey(scheme);
        public string? Name(Guid scheme) => scheme == High ? "Alto desempenho" : "Plano";
        public PowerValue Read(Guid scheme, PowerSetting setting) => Plans[scheme].GetValueOrDefault(setting);
        public void Copy(Guid source, Guid destination, string name) => Do("copiar", () => Plans.Add(destination, new(Plans[source])));
        public void Rename(Guid scheme, string name) => Assert.True(Exists(scheme));
        public void Write(Guid scheme, PowerSetting setting, PowerValue value) => Do("gravar", () =>
        {
            Assert.Equal(PowerProfiles.SchemeId, scheme); // Os planos do usuário nunca são alterados.
            if (!IgnoreWrites) Plans[scheme][setting] = value;
        });
        public void Activate(Guid scheme) => Do("ativar", () => Selected = Exists(scheme) ? scheme : throw new InvalidOperationException("inexistente"));
        public void Delete(Guid scheme)
        {
            Assert.NotEqual(Selected, scheme);
            Assert.Equal(PowerProfiles.SchemeId, scheme);
            Plans.Remove(scheme);
        }

        private void Do(string step, Action action)
        {
            if (Fail == step)
            {
                Fail = null;
                throw new InvalidOperationException("Acesso negado.");
            }

            action();
        }
    }

    private static (PowerProfileManager Manager, FakeSchemes Schemes, ChangeStoreView Records) Profiles(Sandbox sandbox)
    {
        var schemes = new FakeSchemes();
        var (changes, store) = (new Core.Recovery.ChangeStore(sandbox.Database), new CpuBoostStore(sandbox.Database));
        return (new(schemes, changes, store, _ => Task.FromResult<double?>(schemes.Plans[schemes.Selected][PowerSetting.BoostMode].Plugged == 0 ? 3800 : 4700)), schemes, new(changes, store));
    }

    private sealed record ChangeStoreView(Core.Recovery.ChangeStore Changes, CpuBoostStore Store);

    [Fact]
    public async Task Aplicar_trocar_e_restaurar_devolve_o_plano_de_antes()
    {
        using var sandbox = new Sandbox();
        var (manager, schemes, records) = Profiles(sandbox);
        var eco = await manager.ApplyAsync(CpuProfile.Eco, CancellationToken.None);
        Assert.True(eco.Verified && eco.Changes.All(c => c.Confirmed == true));
        Assert.Equal((4700, 3800), (eco.LoadedMhzBefore, eco.LoadedMhzAfter));
        Assert.Equal((CpuProfile.Eco, PowerProfiles.SchemeId), (manager.Current().Profile, schemes.Selected));

        var gaming = await manager.ApplyAsync(CpuProfile.Gaming, CancellationToken.None);
        Assert.Equal(FakeSchemes.High, gaming.OriginalScheme); // O original continua sendo o de antes do primeiro perfil.
        Assert.Equal(new PowerValue(2, 100), schemes.Read(PowerProfiles.SchemeId, PowerSetting.BoostMode)); // Na bateria, volta ao valor do original.
        Assert.Single(records.Changes.Active());

        Assert.Equal("Alto desempenho", await manager.RestoreAsync());
        Assert.Equal(FakeSchemes.High, schemes.Selected);
        Assert.False(schemes.Exists(PowerProfiles.SchemeId));
        Assert.Empty(records.Changes.Active());
        Assert.All(records.Store.Optimizations(), o => Assert.NotNull(o.RevertedUtc));
        Assert.Null(await manager.RestoreAsync());
    }

    [Theory]
    [InlineData("copiar")]
    [InlineData("gravar")]
    [InlineData("ativar")]
    public async Task Uma_falha_no_meio_mantem_o_plano_anterior(string step)
    {
        using var sandbox = new Sandbox();
        var (manager, schemes, records) = Profiles(sandbox);
        schemes.Fail = step;
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => manager.ApplyAsync(CpuProfile.Eco, CancellationToken.None));
        Assert.Contains("mantido", error.Message, StringComparison.Ordinal);
        Assert.Equal((FakeSchemes.High, 2), (schemes.Selected, schemes.Plans.Count));
        Assert.Empty(records.Changes.Active());
        Assert.False(records.Store.Optimizations()[0].Verified);
        Assert.NotNull(records.Store.Optimizations()[0].Failure);
        Assert.Equal(CpuProfile.Original, manager.Current().Profile);
    }

    [Fact]
    public async Task Um_valor_ignorado_pelo_windows_nao_e_dado_como_aplicado()
    {
        using var sandbox = new Sandbox();
        var (manager, schemes, _) = Profiles(sandbox);
        schemes.IgnoreWrites = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => manager.ApplyAsync(CpuProfile.Eco, CancellationToken.None));
        Assert.Equal(FakeSchemes.High, schemes.Selected);
    }

    [Fact]
    public async Task Configuracao_ausente_no_windows_e_informada_e_nao_impede_o_resto()
    {
        using var sandbox = new Sandbox();
        var (manager, schemes, _) = Profiles(sandbox);
        schemes.Plans[FakeSchemes.High].Remove(PowerSetting.EnergyPreference);
        var record = await manager.ApplyAsync(CpuProfile.Eco, CancellationToken.None);
        Assert.Null(record.Changes.Single(c => c.Setting == PowerSetting.EnergyPreference).Confirmed);
        Assert.DoesNotContain(PowerSetting.EnergyPreference, manager.Supported());
        Assert.True(record.Verified);
    }

    [Fact]
    public async Task O_plano_escolhido_depois_pelo_usuario_prevalece()
    {
        using var sandbox = new Sandbox();
        var (manager, schemes, records) = Profiles(sandbox);
        await manager.ApplyAsync(CpuProfile.Eco, CancellationToken.None);
        schemes.Selected = PowerProfiles.WindowsBalanced;
        Assert.Equal(CpuProfile.Original, manager.Current().Profile);
        Assert.True(manager.CleanUp());
        Assert.Equal(PowerProfiles.WindowsBalanced, schemes.Selected);
        Assert.False(schemes.Exists(PowerProfiles.SchemeId));
        Assert.Empty(records.Changes.Active());
        Assert.False(manager.CleanUp());
    }

    [Fact]
    public async Task O_perfil_continua_reconhecido_ao_reabrir()
    {
        using var sandbox = new Sandbox();
        var (manager, schemes, records) = Profiles(sandbox);
        await manager.ApplyAsync(CpuProfile.Balanced, CancellationToken.None);
        var reopened = new PowerProfileManager(schemes, records.Changes, records.Store, _ => Task.FromResult<double?>(null));
        Assert.False(reopened.CleanUp());
        Assert.Equal(CpuProfile.Balanced, reopened.Current().Profile);
        await reopened.ApplyAsync(CpuProfile.WindowsDefault, CancellationToken.None);
        Assert.Equal((PowerProfiles.WindowsBalanced, false), (schemes.Selected, schemes.Exists(PowerProfiles.SchemeId)));
        await reopened.RestoreAsync();
        Assert.Equal(FakeSchemes.High, schemes.Selected);
    }

    [Fact]
    public async Task Desfazer_volta_um_passo_e_depois_ao_original()
    {
        using var sandbox = new Sandbox();
        var (manager, schemes, _) = Profiles(sandbox);
        await manager.ApplyAsync(CpuProfile.Eco, CancellationToken.None);
        await manager.ApplyAsync(CpuProfile.Gaming, CancellationToken.None);
        Assert.Equal("perfil Eco", await manager.UndoLastAsync());
        Assert.Equal(CpuProfile.Eco, manager.Current().Profile);
        Assert.Equal("Alto desempenho", await manager.UndoLastAsync());
        Assert.Equal(FakeSchemes.High, schemes.Selected);
    }

    [Fact]
    public async Task Um_ajuste_nao_provado_e_desfeito_na_abertura_seguinte()
    {
        using var sandbox = new Sandbox();
        var (manager, schemes, records) = Profiles(sandbox);
        await manager.ApplyAsync(CpuProfile.Balanced, CancellationToken.None);
        Assert.False(await manager.UndoUnprovenAsync());
        await manager.ApplyAsync(CpuProfile.Eco, CancellationToken.None, PowerProfileManager.Proving);
        Assert.True(await new PowerProfileManager(schemes, records.Changes, records.Store, _ => Task.FromResult<double?>(null)).UndoUnprovenAsync());
        Assert.Equal(CpuProfile.Balanced, manager.Current().Profile);
        Assert.False(await manager.UndoUnprovenAsync());
    }

    [Fact]
    public void O_guia_da_bios_so_oferece_o_que_o_modelo_tem()
    {
        var ryzen = CpuIdentity.Parse("AMD Ryzen 7 5800X 8-Core Processor", "AMD");
        Assert.Contains("Curve Optimizer", BiosGuide.Settings(ryzen, "B550"));
        Assert.DoesNotContain("Curve Optimizer", BiosGuide.Settings(ryzen, "A520"));
        Assert.Equal("Ryzen Master", BiosGuide.OfficialTool(ryzen)?.Name);
        Assert.Contains("B550M", BiosGuide.Steps(ryzen, "Gigabyte B550M AORUS ELITE")[1].Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Ajuste de tensão (undervolt)", BiosGuide.Settings(CpuIdentity.Parse("Intel(R) Core(TM) i5-12400F", "Intel"), "B660"));
        Assert.Empty(BiosGuide.Settings(CpuIdentity.Parse("AMD Ryzen 7 5800H", "AMD"), null));
        Assert.Null(BiosGuide.OfficialTool(CpuIdentity.Parse("Outro processador")));
    }

    [Fact]
    public void Anotacoes_da_bios_sao_guardadas_e_removidas()
    {
        using var sandbox = new Sandbox();
        var store = new CpuBoostStore(sandbox.Database);
        store.Save(new BiosNote { Id = "a", CreatedUtc = DateTime.UtcNow, Setting = "Eco Mode", Before = "Auto", After = "65 W" });
        Assert.Equal("65 W", Assert.Single(store.BiosNotes()).After);
        store.DeleteBiosNote("a");
        Assert.Empty(store.BiosNotes());
    }

    [Fact]
    public void O_relatorio_da_partida_recomenda_so_o_que_foi_medido()
    {
        var start = DateTime.UtcNow;
        var recorder = new T9Boost.Core.Performance.GameSessionRecorder("Jogo", start);
        for (var i = 0; i < 100; i++)
            recorder.Add(new LiveSample { TakenUtc = start.AddSeconds(i), CpuTemperature = 90, CpuLimit = new(90, "teste"), CpuThrottling = true, CpuWatts = i < 50 ? 100 : 120, CpuMhz = 4600, CpuEffectiveMhz = 4000, GpuPercent = 60 });
        var report = recorder.Finish(start.AddSeconds(100));
        Assert.Equal((100, 110, 120), (report.CpuWatts!.Minimum, report.CpuWatts.Average, report.CpuWatts.Maximum));
        Assert.Equal(4000, report.CpuAverageMhz);
        Assert.Null(report.GpuWatts);
        Assert.Contains("limite térmico", Assert.Single(T9Boost.Core.Performance.SessionAdvice.For(report)), StringComparison.Ordinal);
        Assert.Empty(T9Boost.Core.Performance.SessionAdvice.For(new() { Id = "x", Game = "Jogo", StartedUtc = start, FinishedUtc = start.AddMinutes(5) }));
    }
}
