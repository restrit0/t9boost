using T9Boost.Core.GpuBoost;
using T9Boost.Core.Persistence;
using T9Boost.Core.Recovery;

namespace T9Boost.Core.Tests;

/// <summary>
/// As decisões do GPU Boost contra uma placa e um driver simulados. Provam as regras, não o hardware: o comportamento de uma placa de
/// verdade só pode ser conferido em um computador com ela, e está listado em TESTING.md.
/// </summary>
public sealed class GpuBoostTests : IDisposable
{
    private const string Game = @"C:\Steam\cs2.exe";
    private readonly Sandbox _box = new();
    private readonly ChangeStore _changes;
    private readonly Driver _driver = new();
    private readonly GpuLimitManager _manager;

    public GpuBoostTests()
    {
        _changes = new(_box.Database);
        _manager = new(_driver, _changes);
    }

    public void Dispose() => _box.Dispose();

    // ---- Controle

    /// <param name="Cost">Uso da placa por quadro por segundo: 0,5 satura em 200 FPS.</param>
    private sealed record Scene(double Cost, double Cpu = 2000)
    {
        public (double Gpu, double Fps) At(int limit)
        {
            var fps = Math.Min(Math.Min(Cpu, 100 / Cost), limit == 0 ? double.MaxValue : limit);
            return (Math.Min(99, fps * Cost), fps);
        }
    }

    private sealed class Match(FrameLimitController controller)
    {
        private readonly Random _noise = new(7);
        public double Now { get; private set; }
        public List<(double Seconds, int From, int To)> Changes { get; } = [];

        public (double Gpu, double Fps) Play(Scene scene, double seconds, double noise = 2)
        {
            for (var end = Now + seconds; Now < end; Now += 2)
            {
                var (gpu, fps) = scene.At(controller.Limit);
                if (controller.Add(Now, Math.Clamp(gpu + (_noise.NextDouble() - 0.5) * 2 * noise, 0, 100), fps) is not { } decision) continue;
                Changes.Add((Now, controller.Limit, decision.Limit));
                controller.Applied(decision.Limit, Now);
            }

            return scene.At(controller.Limit);
        }
    }

    [Theory]
    [InlineData(70)]
    [InlineData(85)]
    [InlineData(95)]
    public void Placa_saturada_desce_em_passos_ate_a_meta_e_para(int target)
    {
        var controller = new FrameLimitController(new() { Target = target });
        var match = new Match(controller);
        var end = match.Play(new(0.5), 300);
        Assert.InRange(end.Gpu, target - 7, target + 4.5);
        Assert.NotEmpty(match.Changes);
        // Progressivo: nenhum passo passa de 10%, e entre dois há tempo para medir.
        Assert.All(match.Changes, c => Assert.True(c.To >= Math.Floor((c.From == 0 ? 200 : c.From) * 0.9), $"{c.From} -> {c.To}"));
        Assert.All(match.Changes.Zip(match.Changes.Skip(1)), p => Assert.True(p.Second.Seconds - p.First.Seconds >= 12));
        // Estável: depois de encontrar o ponto, nada mais muda.
        var settled = match.Changes.Count;
        match.Play(new(0.5), 1800);
        Assert.InRange(match.Changes.Count - settled, 0, 1);
    }

    [Fact]
    public void Placa_com_folga_nunca_recebe_limite()
    {
        var controller = new FrameLimitController(new());
        var match = new Match(controller);
        match.Play(new(0.2, Cpu: 300), 900); // O processador segura o jogo, com a placa em 60%.
        Assert.Empty(match.Changes);
        Assert.Equal(0, controller.Limit);
    }

    [Fact]
    public void Pico_curto_nao_mexe_no_limite()
    {
        var controller = new FrameLimitController(new());
        var match = new Match(controller);
        for (var i = 0; i < 20; i++)
        {
            match.Play(new(0.25, Cpu: 300), 30);
            match.Play(new(0.5), 4);
        }

        Assert.Empty(match.Changes);
    }

    [Fact]
    public void Cena_leve_devolve_o_fps_aos_poucos()
    {
        var controller = new FrameLimitController(new());
        var match = new Match(controller);
        match.Play(new(0.5), 300);
        var low = controller.Limit;
        var count = match.Changes.Count;
        var end = match.Play(new(0.35), 900);
        var raises = match.Changes.Skip(count).ToList();
        Assert.True(controller.Limit > low * 1.3, $"{low} -> {controller.Limit}");
        Assert.InRange(end.Gpu, 78, 89);
        Assert.All(raises, c => Assert.InRange(c.To, c.From + 1, (int)Math.Ceiling(c.From * 1.06)));
        Assert.All(raises.Zip(raises.Skip(1)), p => Assert.True(p.Second.Seconds - p.First.Seconds >= 30));
    }

    [Fact]
    public void Com_o_processador_segurando_o_limite_nao_sobe_a_toa()
    {
        var controller = new FrameLimitController(new());
        controller.Applied(200, 0);
        var match = new Match(controller);
        match.Play(new(0.3, Cpu: 150), 600);
        Assert.Empty(match.Changes);
    }

    [Fact]
    public void Subida_que_saturou_nao_e_repetida_logo_em_seguida()
    {
        var controller = new FrameLimitController(new());
        controller.Applied(160, 0);
        // A placa parece ter folga até 165 e satura logo acima, como quando ela muda de frequência.
        var (now, raised, reduced) = (0.0, 0, 0);
        for (; now < 280; now += 2)
        {
            var gpu = controller.Limit > 163 ? 97.0 : 75;
            if (controller.Add(now, gpu, controller.Limit) is not { } d) continue;
            if (d.Reason == LimitReason.Margin) raised++;
            else reduced++;
            controller.Applied(d.Limit, now);
        }

        Assert.Equal(1, reduced);
        Assert.InRange(raised, 1, 3);
        Assert.True(controller.Limit < 170);
    }

    [Fact]
    public void Limite_da_pessoa_e_o_teto()
    {
        var controller = new FrameLimitController(new()) { Ceiling = 180 };
        controller.Applied(170, 0);
        var match = new Match(controller);
        match.Play(new(0.1), 600);
        Assert.Equal(180, controller.Limit);
    }

    [Fact]
    public void Jogo_minimizado_ou_sem_leitura_nao_decide_nada()
    {
        var controller = new FrameLimitController(new());
        for (var now = 0.0; now < 300; now += 2)
            Assert.Null(now % 8 == 0 ? controller.Add(now, null, null) : controller.Add(now, 99, 200));
        // As leituras voltam depois de uma pausa: o que veio antes dela não conta.
        controller.Add(300, 99, 200);
        Assert.Null(controller.Add(320, 99, 200));
    }

    [Fact]
    public void Sem_como_aliviar_a_placa_o_limite_nao_passa_do_minimo()
    {
        var controller = new FrameLimitController(new());
        var match = new Match(controller);
        match.Play(new(1.6), 600); // 62 FPS com a placa cheia.
        Assert.True(controller.Limit is 0 or >= 60);
        Assert.True(controller.IsAtMinimum);
    }

    [Theory]
    [InlineData(146, 169, false)] // O jogo ignora o limite gravado, como no computador do usuário.
    [InlineData(146, 146, true)]
    [InlineData(146, 120, null)] // Menu, ou cena pesada: não prova nada.
    [InlineData(146, 152, null)]
    public void Aberto_com_o_limite_so_o_fps_medido_diz_se_ele_vale(int limit, double fps, bool? expected)
    {
        var opening = new OpeningVerifier(limit);
        for (var i = 0; i < 5; i++) opening.Add(fps);
        Assert.Null(opening.Obeys);
        opening.Add(null); // Fora do jogo.
        for (var i = 0; i < 5; i++) opening.Add(fps);
        Assert.Equal(expected, opening.Obeys);
    }

    [Fact]
    public void Um_pico_isolado_nao_condena_o_limite_da_abertura()
    {
        var opening = new OpeningVerifier(146);
        for (var i = 0; i < 40; i++) opening.Add(i % 5 == 0 ? 130 : 169);
        Assert.Null(opening.Obeys);
    }

    [Theory]
    [InlineData(98, 169, 0, 146)]
    [InlineData(98, 169, 140, 140)] // O limite que o usuário já usava é o teto.
    [InlineData(100, 62, 0, 60)]
    public void Limite_sugerido_leva_a_placa_a_meta_de_uma_vez(double gpu, double fps, int ceiling, int expected) =>
        Assert.Equal(expected, new LimitDecision(0, LimitReason.Saturated, gpu, fps).Sustainable(new(), ceiling));

    [Theory]
    [InlineData(0, 180, 180, true)]
    [InlineData(0, 180, 200, false)]
    [InlineData(200, 180, 200, false)]
    [InlineData(200, 180, 150, null)] // A cena ficou pesada: não prova nada.
    [InlineData(180, 190, 190, true)]
    [InlineData(180, 190, 180, false)]
    [InlineData(180, 183, 180, null)] // Perto demais para distinguir.
    public void Confere_se_o_jogo_obedeceu(int previous, int limit, double fps, bool? expected)
    {
        var verifier = new LimitVerifier(previous, limit, 100);
        for (var now = 100; now < 105; now++) verifier.Add(now, previous == 0 ? 220 : previous); // Ainda acomodando.
        Assert.False(verifier.IsDone);
        for (var now = 105; now < 150; now++) verifier.Add(now, fps + now % 2 * 0.5);
        Assert.True(verifier.IsDone);
        Assert.Equal(expected, verifier.Follows);
    }

    [Theory]
    [InlineData(0.5, 2000, 85)]
    [InlineData(0.5, 2000, 70)]
    [InlineData(0.31, 2000, 95)]
    public void Calibracao_encontra_o_maior_limite_que_cabe_na_meta(double cost, double cpu, int target)
    {
        var search = new CalibrationSearch(new() { Target = target });
        var scene = new Scene(cost, cpu);
        var (limit, steps) = (0, 0);
        while (search.Next(limit, scene.At(limit).Gpu, scene.At(limit).Fps) is { } next)
        {
            limit = next;
            Assert.True(++steps < 12);
        }

        Assert.NotNull(search.Best);
        Assert.InRange(scene.At(search.Best.Value).Gpu, target - 4, target + 2);
    }

    [Fact]
    public void Calibracao_sem_saturacao_nao_cria_limite()
    {
        var search = new CalibrationSearch(new());
        Assert.Null(search.Next(0, 62, 300));
        Assert.Null(search.Best);
    }

    [Fact]
    public void Driver_que_so_le_na_abertura_aprende_o_limite_da_proxima_partida()
    {
        var options = new ControlOptions();
        var scene = new Scene(0.5);
        var limit = 0;
        for (var match = 0; match < 6; match++)
        {
            var estimator = new SustainableEstimator(options);
            for (var i = 0; i < 300; i++) estimator.Add(scene.At(limit).Gpu, scene.At(limit).Fps);
            limit = estimator.Next(limit)!.Value;
        }

        Assert.InRange(scene.At(limit).Gpu, 81, 89);
        var idle = new SustainableEstimator(options);
        for (var i = 0; i < 300; i++) idle.Add(60, 300);
        Assert.Equal(0, idle.Next(0));
        Assert.Null(new SustainableEstimator(options).Next(170));
    }

    // ---- Cópia, gravação e volta

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(240)]
    public void Limite_e_gravado_e_o_original_volta_igual(int? own)
    {
        _driver.State = new("Counter-strike 2", own, own ?? 0);
        Assert.Equal(LimitOutcome.Done, _manager.Set(Game, 170));
        Assert.Equal(LimitOutcome.Done, _manager.Set(Game, 160));
        Assert.Equal(160, _driver.State.Own);
        Assert.Equal(160, _manager.Current());
        Assert.Equal(own ?? 0, _manager.Ceiling(Game));
        Assert.Single(_changes.Active());
        Assert.Equal(LimitOutcome.Done, _manager.Restore());
        Assert.Equal(own, _driver.State.Own);
        Assert.Equal("Counter-strike 2", _driver.State.Profile);
        Assert.Empty(_changes.Active());
        Assert.Null(_manager.Current());
    }

    [Fact]
    public void Perfil_criado_pelo_T9Boost_sai_na_restauracao()
    {
        _driver.State = new(null, null, 0);
        _manager.Set(Game, 170);
        Assert.NotNull(_driver.State.Profile);
        _manager.Restore();
        Assert.Null(_driver.State.Profile);
    }

    [Fact]
    public void Mudanca_feita_pela_pessoa_nunca_e_sobrescrita()
    {
        _driver.State = new("Counter-strike 2", 240, 240);
        _manager.Set(Game, 170);
        _driver.State = _driver.State with { Own = 144, Effective = 144 };
        Assert.Equal(LimitOutcome.ChangedOutside, _manager.Set(Game, 160));
        Assert.Equal(144, _driver.State.Own);
        Assert.Empty(_changes.Active());

        _manager.Set(Game, 130);
        _driver.State = _driver.State with { Own = 120, Effective = 120 };
        Assert.Equal(LimitOutcome.ChangedOutside, _manager.Restore());
        Assert.Equal(120, _driver.State.Own);
    }

    [Fact]
    public void Gravacao_que_falha_ou_nao_confirma_e_desfeita()
    {
        _driver.State = new("Counter-strike 2", 240, 240);
        _driver.FailWrites = 1;
        Assert.Throws<LimiterException>(() => _manager.Set(Game, 170));
        Assert.Equal(240, _driver.State.Own);
        Assert.Empty(_changes.Active());

        _driver.IgnoreWrites = true;
        Assert.Throws<LimiterException>(() => _manager.Set(Game, 170));
        Assert.Empty(_changes.Active());

        _driver.IgnoreWrites = false;
        _manager.Set(Game, 170);
        _driver.DistortWrites = 1; // Grava outra coisa: o valor anterior precisa voltar.
        Assert.Throws<LimiterException>(() => _manager.Set(Game, 160));
        Assert.Equal(170, _driver.State.Own);
        _manager.Restore();
        Assert.Equal(240, _driver.State.Own);
    }

    [Fact]
    public void Devolucao_que_falha_continua_registrada_e_e_tentada_de_novo()
    {
        _driver.State = new("Counter-strike 2", null, 0);
        _manager.Set(Game, 170);
        _driver.FailWrites = 1;
        Assert.Throws<LimiterException>(() => _manager.Restore());
        Assert.Single(_changes.Active());
        // O T9Boost foi aberto de novo, com o mesmo banco de dados.
        Assert.Equal(LimitOutcome.Done, new GpuLimitManager(_driver, new(_box.Database)).Restore());
        Assert.Null(_driver.State.Own);
        Assert.Empty(_changes.Active());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Queda_no_meio_da_gravacao_ainda_encontra_o_caminho_de_volta(bool written)
    {
        _driver.State = new("Counter-strike 2", 240, 240);
        _manager.Set(Game, 170);
        // O registro já dizia 160 quando o processo morreu, antes ou depois de o driver gravar.
        _changes.SetApplied(_changes.Active()[0].Id, "[160,170]");
        if (written) _driver.State = _driver.State with { Own = 160, Effective = 160 };
        Assert.Equal(LimitOutcome.Done, new GpuLimitManager(_driver, new(_box.Database)).Restore());
        Assert.Equal(240, _driver.State.Own);
    }

    [Fact]
    public void Driver_reinstalado_perde_o_limite_e_nada_e_gravado_de_volta()
    {
        _driver.State = new("Counter-strike 2", null, 0);
        _manager.Set(Game, 170);
        _driver.State = new("Counter-strike 2", null, 0);
        var writes = _driver.Writes;
        Assert.Equal(LimitOutcome.Done, _manager.Restore());
        Assert.Equal(writes, _driver.Writes);
        Assert.Empty(_changes.Active());
    }

    // ---- Rede ou imagem

    private static StabilityReport Play(Func<int, MatchTick> tick, int count = 60) => MatchStability.Report([.. Enumerable.Range(0, count).Select(tick)], 85);

    private static MatchTick Good(int i) => new(i * 2) { Gpu = 80 + i % 3, Fps = 200 + i % 5, RouterMs = 2 + i % 2, ProviderMs = 9 + i % 2, DriverPercent = 3 };

    [Fact]
    public void Diferencia_rede_de_imagem()
    {
        Assert.Equal(LagCause.Measuring, Play(Good, 5).Cause);
        Assert.Equal(LagCause.None, Play(Good).Cause);
        Assert.Equal(LagCause.Home, Play(i => i % 10 == 0 ? Good(i) with { RouterMs = null, RouterLost = true } : Good(i)).Cause);
        Assert.Equal(LagCause.Home, Play(i => i % 10 == 0 ? Good(i) with { RouterMs = 90 } : Good(i)).Cause);
        Assert.Equal(LagCause.Provider, Play(i => i % 10 == 0 ? Good(i) with { ProviderMs = 180 } : Good(i)).Cause);
        Assert.Equal(LagCause.Rendering, Play(i => i % 10 == 0 ? Good(i) with { Fps = 90 } : Good(i)).Cause);
        Assert.Equal(LagCause.Rendering, Play(i => Good(i) with { Gpu = 99 }).Cause);
        var both = Play(i => i % 4 == 0 ? Good(i) with { Gpu = 99, Fps = 90, RouterMs = 80 } : Good(i));
        Assert.Equal(LagCause.Both, both.Cause);
        Assert.True(both.Correlation > 0.9);
        Assert.Contains("juntos", both.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public void Roteador_que_nao_responde_nao_vira_perda_de_pacotes()
    {
        var report = Play(i => Good(i) with { RouterMs = null, RouterLost = true });
        Assert.Null(report.RouterLoss);
        Assert.Equal(LagCause.None, report.Cause);
        Assert.DoesNotContain("rede", report.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public void Drivers_que_ocupam_um_nucleo_sao_apontados() => Assert.Contains("Drivers", Play(i => Good(i) with { DriverPercent = 45 }).Summary, StringComparison.Ordinal);

    [Fact]
    public void Leituras_antigas_saem_da_janela()
    {
        var stability = new MatchStability(60);
        for (var i = 0; i < 30; i++) stability.Add(Good(i) with { Fps = i % 5 == 0 ? 60 : 200 });
        for (var i = 30; i < 90; i++) stability.Add(Good(i));
        Assert.Equal(LagCause.None, stability.Report().Cause);
    }

    // ---- Antes e depois, preferências

    [Theory]
    [InlineData(150, 8, 1.0, GpuVerdict.Better)]
    [InlineData(150, 10, 1.0, GpuVerdict.Same)]
    [InlineData(120, 12, 1.4, GpuVerdict.Worse)]
    public void Comparacao_so_afirma_o_que_foi_medido(double low, double p99, double step, GpuVerdict expected)
    {
        var before = new GpuMeasure { Fps = 200, Low1 = 150, P99Ms = 10, StepMs = 1, Gpu = 98 };
        Assert.Equal(expected, new GpuComparison(DateTime.UtcNow, before, new() { Limit = 170, Fps = 170, Low1 = low, P99Ms = p99, StepMs = step, Gpu = 85 }).Verdict);
    }

    [Fact]
    public void Preferencias_nascem_desligadas_e_o_aprendido_vale_so_para_a_mesma_placa_e_driver()
    {
        var store = new SettingsStore(_box.Database);
        Assert.False(store.Current.Gpu.Enabled);
        Assert.Equal(85, store.Current.Gpu.Target);
        store.Update(s => s with { Gpu = s.Gpu.For("RTX 3060, 1") with { Enabled = true, Limit = 170, Follows = true, Opens = true } });
        var saved = new SettingsStore(_box.Database).Current.Gpu;
        Assert.Equal(170, saved.For("RTX 3060, 1").Limit);
        Assert.True(saved.For("RTX 3060, 1").Follows);
        var updated = saved.For("RTX 3060, 2");
        Assert.True(updated is { Enabled: true, Limit: 0, Follows: null, Opens: null });
        var target = (saved with { Target = 75 }).For("RTX 3060, 1");
        Assert.True(target is { Limit: 0, Follows: true });
        Assert.Equal(95, new GpuBoostSettings { Target = 400 }.Clamped().Target);
    }

    private sealed class Driver : IFrameLimiter
    {
        public LimitState State { get; set; } = new("Counter-strike 2", null, 0);
        public int FailWrites { get; set; }
        public int DistortWrites { get; set; }
        public bool IgnoreWrites { get; set; }
        public int Writes { get; private set; }
        public string? Unavailable => null;
        public LimitState Read(string executable) => State;

        public void Write(string executable, int fps)
        {
            Begin();
            if (IgnoreWrites) return;
            if (DistortWrites-- > 0) fps++;
            State = new(State.Profile ?? "T9Boost", fps, fps);
        }

        public void Clear(string executable, bool removeProfile)
        {
            Begin();
            State = new(removeProfile ? null : State.Profile, null, 0);
        }

        private void Begin()
        {
            Writes++;
            if (FailWrites-- > 0) throw new LimiterException("O driver recusou.");
        }
    }
}
