using System.Globalization;
using System.Text;
using T9Boost.Core.Cs2;
using T9Boost.Core.Diagnostics;
using T9Boost.Core.Performance;
using T9Boost.Core.Persistence;
using T9Boost.Core.Recovery;

namespace T9Boost.Core.Tests;

public sealed class Cs2Tests : IDisposable
{
    private const string Video = """
        "video.cfg"
        {
        	"Version"		"17"
        	"VendorID"		"4318"
        	"DeviceID"		"9476"
        	"setting.defaultres"		"1920"
        	"setting.defaultresheight"		"1080"
        	"setting.refreshrate_numerator"		"180000"
        	"setting.refreshrate_denominator"		"1000"
        	"setting.fullscreen"		"1"
        	"setting.nowindowborder"		"0"
        	"setting.aspectratiomode"		"1"
        	"setting.mat_vsync"		"0"
        	// comentário do usuário
        	"setting.msaa_samples"		"8"
        	"setting.r_csgo_cmaa_enable"		"0"
        	"setting.videocfg_shadow_quality"		"3"
        	"setting.videocfg_dynamic_shadows"		"0"
        	"setting.videocfg_texture_detail"		"2"
        	"setting.r_texturefilteringquality"		"5"
        	"setting.shaderquality"		"1"
        	"setting.videocfg_particle_detail"		"3"
        	"setting.videocfg_ao_detail"		"3"
        	"setting.videocfg_parallax_detail"		"1"
        	"setting.videocfg_hdr_detail"		"-1"
        	"setting.videocfg_fsr_detail"		"0"
        	"setting.r_low_latency"		"0"
        	"setting.opcao_de_uma_versao_nova"		"7"
        }

        """;

    private readonly Sandbox _box = new();
    private readonly ChangeStore _changes;
    private readonly Memory _windows = new() { ["GameMode"] = "0" };
    private bool _running;

    public Cs2Tests() => _changes = new(_box.Database);
    public void Dispose() => _box.Dispose();

    // ---- Arquivo de vídeo

    [Theory]
    [InlineData("\n", false)]
    [InlineData("\r\n", true)]
    public void Editar_um_valor_preserva_todo_o_resto_do_arquivo(string ending, bool mark)
    {
        var text = Video.ReplaceLineEndings(ending);
        byte[] bytes = [.. mark ? Encoding.UTF8.GetPreamble() : [], .. Encoding.UTF8.GetBytes(text)];
        var document = ValveDocument.Parse(bytes)!;
        Assert.Equal(bytes, document.ToBytes());
        Assert.True(document.Set("setting.msaa_samples", "4"));
        var expected = text.Replace("\"setting.msaa_samples\"\t\t\"8\"", "\"setting.msaa_samples\"\t\t\"4\"");
        Assert.Equal([.. mark ? Encoding.UTF8.GetPreamble() : [], .. Encoding.UTF8.GetBytes(expected)], document.ToBytes());
        Assert.False(document.Set("setting.nao_existe", "1"));
        Assert.False(document.Set("setting.msaa_samples", "4\"\n\"sv_cheats\" \"1"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("isto não é uma configuração")]
    [InlineData("\"video.cfg\"\n{\n\t\"a\" \"1\"\n")]
    [InlineData("\"video.cfg\"\n{\n\t\"a\" \"1\" \"2\"\n}\n")]
    [InlineData("\"video.cfg\"\n{\n\t\"a\" \"1\"\n}\n}\n")]
    public void Arquivo_em_formato_desconhecido_nao_e_aberto(string text) => Assert.Null(ValveDocument.Parse(Encoding.UTF8.GetBytes(text)));

    [Fact]
    public void Chave_repetida_e_ambigua_e_nao_pode_ser_alterada()
    {
        var document = ValveDocument.Parse("\"config\"\n{\n\"a\"\n{\n\"fps_max\" \"1\"\n}\n\"b\"\n{\n\"fps_max\" \"2\"\n}\n}"u8)!;
        Assert.Null(document["fps_max"]);
        Assert.False(document.Set("fps_max", "3"));
    }

    [Fact]
    public void Le_resolucao_taxa_e_modo_de_tela()
    {
        var video = VideoSettings.Of(ValveDocument.Parse(Encoding.UTF8.GetBytes(Video))!);
        Assert.Equal(("1920 × 1080", 180.0, DisplayMode.FullScreen, "16:9"), (video.Resolution, video.RefreshHz, video.Mode, video.AspectRatio));
        Assert.Null(VideoSettings.Empty.RefreshHz);
    }

    // ---- Aplicar e desfazer

    [Fact]
    public void Aplicar_faz_copia_confere_e_desfaz()
    {
        var (manager, file) = Manager();
        var original = File.ReadAllBytes(file);
        var change = manager.Apply("Competitivo", [Edit(VideoOptions.Msaa, "4"), Edit(VideoOptions.Shadows, "2")])!;
        Assert.Equal(("4", "2"), (manager.Read(Cs2Target.Video, VideoOptions.Msaa), manager.Read(Cs2Target.Video, VideoOptions.Shadows)));
        Assert.Equal(original, File.ReadAllBytes(Assert.Single(Directory.GetFiles(Backups))));
        Assert.Null(manager.Apply("De novo", [Edit(VideoOptions.Msaa, "4")]));
        Assert.Equal(new RevertResult(2, []).Restored, manager.Revert(change).Restored);
        Assert.Equal(original, File.ReadAllBytes(file));
        Assert.Empty(manager.Active());
    }

    [Fact]
    public void Com_o_jogo_aberto_nada_e_gravado()
    {
        var (manager, file) = Manager();
        var original = File.ReadAllBytes(file);
        _running = true;
        Assert.Contains("Feche o Counter-Strike 2", Assert.Throws<InvalidOperationException>(() => manager.Apply("x", [Edit(VideoOptions.Msaa, "4")])).Message, StringComparison.Ordinal);
        Assert.Equal(original, File.ReadAllBytes(file));
        Assert.Empty(manager.Active());
    }

    [Fact]
    public void Falha_no_meio_desfaz_o_que_ja_tinha_sido_gravado()
    {
        var (manager, file) = Manager();
        var original = File.ReadAllBytes(file);
        _windows.Fails = true;
        Assert.Throws<InvalidOperationException>(() => manager.Apply("x", [Edit(VideoOptions.Msaa, "4"), new(Cs2Target.Windows, "GameMode", "", "1")]));
        Assert.Equal(original, File.ReadAllBytes(file));
        Assert.Equal("0", _windows["GameMode"]);
        Assert.Empty(manager.Active());
    }

    [Theory]
    [InlineData(VideoOptions.Msaa, "3")]
    [InlineData("setting.inventada", "1")]
    public void Valor_ou_opcao_que_o_menu_do_jogo_nao_tem_e_recusado(string key, string value)
    {
        var (manager, file) = Manager();
        var original = File.ReadAllBytes(file);
        Assert.Throws<InvalidOperationException>(() => manager.Apply("x", [Edit(key, value)]));
        Assert.Equal(original, File.ReadAllBytes(file));
    }

    [Fact]
    public void Mudanca_feita_pelo_usuario_depois_nao_e_sobrescrita()
    {
        var (manager, file) = Manager();
        var change = manager.Apply("x", [Edit(VideoOptions.Msaa, "4"), Edit(VideoOptions.Shadows, "2")])!;
        File.WriteAllText(file, File.ReadAllText(file).Replace("\"setting.msaa_samples\"\t\t\"4\"", "\"setting.msaa_samples\"\t\t\"2\""));
        var result = manager.Revert(change);
        Assert.Equal((1, VideoOptions.Msaa), (result.Restored, Assert.Single(result.Kept).Key));
        Assert.Equal(("2", "3"), (manager.Read(Cs2Target.Video, VideoOptions.Msaa), manager.Read(Cs2Target.Video, VideoOptions.Shadows)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Dois_ajustes_na_mesma_opcao_voltam_ao_original_em_qualquer_ordem(bool olderFirst)
    {
        var (manager, _) = Manager();
        var older = manager.Apply("primeiro", [Edit(VideoOptions.Msaa, "4")])!;
        Thread.Sleep(5);
        manager.Apply("segundo", [Edit(VideoOptions.Msaa, "2")]);
        if (olderFirst)
        {
            manager.Revert(older);
            Assert.Equal("2", manager.Read(Cs2Target.Video, VideoOptions.Msaa));
        }

        Assert.Empty(manager.RevertAll().Kept);
        Assert.Equal("8", manager.Read(Cs2Target.Video, VideoOptions.Msaa));
    }

    [Fact]
    public void Ajuste_conjunto_vira_um_registro_por_configuracao_e_cada_um_volta_sozinho()
    {
        var (manager, _) = Manager();
        manager.Split(manager.Apply("conjunto", [Edit(VideoOptions.Msaa, "2"), Edit(VideoOptions.Shaders, "0")])!);
        Assert.Equal(2, manager.Active().Count);
        manager.Revert(manager.Active().Single(c => Cs2SettingsManager.Edits(c)[0].Key == VideoOptions.Msaa));
        Assert.Equal("8", manager.Read(Cs2Target.Video, VideoOptions.Msaa));
        Assert.Equal("0", manager.Read(Cs2Target.Video, VideoOptions.Shaders));
        manager.RevertAll();
        Assert.Equal("1", manager.Read(Cs2Target.Video, VideoOptions.Shaders));
    }

    [Fact]
    public void Demos_baixadas_viram_comandos_prontos()
    {
        var replays = Path.Combine(_box.Root, "jogo", "game", "csgo", "replays");
        Sandbox.Write(Path.Combine(replays, "match730_1.dem"));
        Sandbox.Write(Path.Combine(replays, "com espaço.dem"));
        Assert.Equal(["playdemo replays/match730_1"], Cs2Locator.Replays(Path.Combine(_box.Root, "jogo")));
        Assert.Empty(Cs2Locator.Replays(Path.Combine(_box.Root, "vazio")));
    }

    [Fact]
    public void O_jogo_regravar_o_numero_em_outro_formato_nao_conta_como_mudanca()
    {
        var file = Sandbox.Write(Path.Combine(_box.Root, "convars.vcfg"), "\"config\"\n{\n\"convars\"\n{\n\"fps_max\" \"0\"\n}\n}\n");
        var manager = new Cs2SettingsManager(new Dictionary<Cs2Target, ICs2Target> { [Cs2Target.Convars] = new ValveFileTarget(() => file, () => false, Backups) }, _changes);
        var change = manager.Apply("limite", [new(Cs2Target.Convars, SettingKeys.FpsLimit, "", "240")])!;
        File.WriteAllText(file, File.ReadAllText(file).Replace("\"240\"", "\"240.000000\""));
        Assert.Empty(manager.Revert(change).Kept);
        Assert.Equal("0", manager.Read(Cs2Target.Convars, SettingKeys.FpsLimit));
    }

    // ---- Instalação

    [Fact]
    public void Encontra_o_jogo_em_outra_biblioteca_e_as_configuracoes_da_conta_ativa()
    {
        var (steam, game) = Steam();
        var found = Cs2Locator.Find(steam, 111)!;
        Assert.Equal((game, "1.42.0.2", "987", true, "Jogador", "-novid -high +mat_queue_mode 2"), (found.Directory, found.Version, found.Build, found.IsReady, found.Account, found.LaunchOptions));
        Assert.EndsWith(Path.Combine("userdata", "111", "730", "local", "cfg", "cs2_video.txt"), found.VideoFile!, StringComparison.Ordinal);
        Assert.Equal(["-high", "+mat_queue_mode"], LaunchOptions.Questionable(found.LaunchOptions).Select(q => q.Name));
        // Sem a Steam aberta, vale a última conta que entrou.
        Assert.Equal("Jogador", Cs2Locator.Find(steam, 0)!.Account);
    }

    [Fact]
    public void Executavel_apontado_a_mao_precisa_ser_mesmo_o_jogo()
    {
        var (_, game) = Steam();
        var executable = Path.Combine(game, "game", "bin", "win64", "cs2.exe");
        Assert.Equal(game, Cs2Locator.Find(null, null, executable)!.Directory);
        Assert.Null(Cs2Locator.Find(null, null, Sandbox.Write(Path.Combine(_box.Root, "falso", "cs2.exe"))));
        Assert.Null(Cs2Locator.Find(null, null));
    }

    // ---- Métricas

    [Fact]
    public void Metricas_seguem_as_formulas_documentadas()
    {
        var collector = new FrameCollector();
        // 990 quadros de 5 ms e 10 de 20 ms, um a cada cem.
        for (var i = 0; i < 1000; i++) collector.Add(new(1, "a", i % 100 == 99 ? 20 : 5) { GpuBusy = 2.5, UntilDisplayed = 3, PresentMode = "Hardware: Independent Flip", Runtime = "DXGI" });
        for (var i = 0; i < 300; i++) collector.Add(new(1, "painel", 16));
        var m = collector.Finish()!;
        Assert.Equal(1000, m.Frames);
        Assert.Equal(5.15, m.MeanMs, 3);
        Assert.Equal(1000 / 5.15, m.AverageFps, 2);
        Assert.Equal((200.0, 200.0, 5.0), (m.MedianFps, m.Low1, m.P99Ms));
        Assert.Null(m.Low01);
        Assert.Equal(20, m.WorstMs);
        Assert.Equal(Math.Sqrt((990 * 0.15 * 0.15 + 10 * 14.85 * 14.85) / 1000), m.DeviationMs, 3);
        Assert.Equal(2.5 / 5.15 * 100, m.GpuBusyPercent!.Value, 2);
        Assert.Equal((3.0, "Hardware: Independent Flip", "DXGI"), (m.UntilDisplayedMs, m.PresentMode, m.Runtime));
        Assert.Equal(10 / (5.15 / 60), m.StuttersPerMinute, 2);
    }

    [Fact]
    public void Um_a_mais_que_um_por_cento_de_quadros_lentos_aparece_no_low()
    {
        var collector = new FrameCollector();
        for (var i = 0; i < 1000; i++) collector.Add(new(1, "a", i < 11 ? 20 : 5));
        Assert.Equal(50, collector.Finish()!.Low1);
    }

    [Fact]
    public void Sem_dados_da_placa_de_video_o_valor_fica_indisponivel()
    {
        var collector = new FrameCollector();
        for (var i = 0; i < 100; i++) collector.Add(new(1, "a", 5));
        Assert.Null(collector.Finish());
        for (var i = 0; i < 200; i++) collector.Add(new(1, "a", 5));
        collector.Add(new(1, "a", 4000));
        var m = collector.Finish()!;
        Assert.Equal((null, null, null, 1), (m.GpuBusyPercent, m.UntilDisplayedMs, m.PresentMode, collector.Pauses));
    }

    [Fact]
    public void Leitor_do_PresentMon_entende_a_medicao_detalhada()
    {
        var reader = new PresentCsvReader();
        Assert.Null(reader.Read("Application,ProcessID,SwapChainAddress,Runtime,SyncInterval,PresentFlags,Dropped,TimeInSeconds,msInPresentAPI,msBetweenPresents,AllowsTearing,PresentMode,msUntilRenderComplete,msUntilDisplayed,msBetweenDisplayChange,msUntilRenderStart,msGPUActive"));
        Assert.Equal(new PresentedFrame(9, "0x1", 5.5) { GpuBusy = 4.25, UntilDisplayed = 6.5, PresentMode = "Hardware: Independent Flip", Runtime = "DXGI" },
            reader.Read("cs2.exe,9,0x1,DXGI,0,512,0,1.5,0.1,5.5,1,Hardware: Independent Flip,4.4,6.5,5.4,-1,4.25"));
        // Um quadro que não chegou à tela não tem esse tempo.
        Assert.Null(reader.Read("cs2.exe,9,0x1,DXGI,0,512,1,1.5,0.1,5.5,1,Hardware: Independent Flip,4.4,0,0,-1,4.25")!.Value.UntilDisplayed);
    }

    // ---- Decisão

    [Fact]
    public void Ganho_acima_do_criterio_e_da_variacao_e_validado()
    {
        var result = Judge(TestGoal.Performance, [Run(200, 120), Run(202, 121), Run(201, 119)], [Run(215, 130), Run(214, 131), Run(216, 129)]);
        Assert.Equal(Verdict.Beneficial, result.Verdict);
        Assert.Contains("+7", result.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public void Ganho_menor_que_a_variacao_natural_e_inconclusivo() =>
        Assert.Equal(Verdict.Inconclusive, Judge(TestGoal.Performance, [Run(180, 100), Run(200, 120), Run(220, 140)], [Run(190, 110), Run(212, 127), Run(230, 150)]).Verdict);

    [Fact]
    public void Diferenca_pequena_com_capturas_constantes_nao_tem_beneficio() =>
        Assert.Equal(Verdict.NoBenefit, Judge(TestGoal.Performance, [Run(200, 120), Run(201, 120), Run(200, 121)], [Run(202, 121), Run(201, 121), Run(202, 120)]).Verdict);

    [Fact]
    public void Ganho_de_media_com_low_pior_e_regressao() =>
        Assert.Equal(Verdict.Regression, Judge(TestGoal.Performance, [Run(200, 120), Run(201, 120), Run(200, 121)], [Run(220, 100), Run(221, 101), Run(220, 100)]).Verdict);

    [Fact]
    public void Ganho_com_aquecimento_incompativel_e_regressao()
    {
        var result = Judge(TestGoal.Performance, [Run(200, 120, 70), Run(201, 120, 71), Run(200, 121, 70)], [Run(220, 140, 80), Run(221, 141, 81), Run(220, 140, 80)]);
        Assert.Equal(Verdict.Regression, result.Verdict);
        Assert.Contains("esquentou", result.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public void Limite_de_FPS_e_julgado_pela_regularidade_e_nao_pela_media()
    {
        Cs2Capture[] free = [Run(300, 180, step: 1), Run(301, 181, step: 1.02), Run(299, 180, step: 1.01)], limited = [Run(180, 176, step: 0.2), Run(180, 175, step: 0.21), Run(180, 176, step: 0.2)];
        Assert.Equal(Verdict.Beneficial, Judge(TestGoal.Stability, free, limited).Verdict);
        Assert.Equal(Verdict.Regression, Judge(TestGoal.Performance, free, limited).Verdict);
    }

    [Fact]
    public void Latencia_so_e_julgada_quando_foi_medida()
    {
        Assert.Equal(Verdict.Inconclusive, Judge(TestGoal.Latency, [Run(200, 120), Run(201, 120), Run(200, 121)], [Run(199, 120), Run(200, 120), Run(199, 121)]).Verdict);
        Assert.Equal(Verdict.Beneficial, Judge(TestGoal.Latency, [Run(200, 120, shown: 9), Run(201, 120, shown: 9.1), Run(200, 121, shown: 9)], [Run(196, 120, shown: 6), Run(197, 120, shown: 6.1), Run(196, 121, shown: 6)]).Verdict);
    }

    [Fact]
    public void Poucas_capturas_ou_jogo_atualizado_no_meio_nao_provam_nada()
    {
        Assert.Equal(Verdict.Inconclusive, Judge(TestGoal.Performance, [Run(200, 120), Run(200, 120), Run(200, 120) with { Problem = "pausa" }], [Run(300, 200), Run(300, 200), Run(300, 200)]).Verdict);
        var updated = Run(300, 200) with { Conditions = new() { Game = "1.42.0.3" } };
        var result = Judge(TestGoal.Performance, [Run(200, 120), Run(200, 120), Run(200, 120)], [updated, updated, updated]);
        Assert.Contains("versão do jogo", result.Summary, StringComparison.Ordinal);
    }

    // ---- Gargalo e perfis

    [Fact]
    public void Gargalo_vem_do_tempo_da_placa_de_video_e_nao_do_uso_total_do_processador()
    {
        var readings = new CaptureReadings { CpuPercent = 35, BusiestThread = 88 };
        Assert.Equal(Bottleneck.Processor, BottleneckAnalyzer.Analyze(Frames(300, 180, busy: 60), readings).Kind);
        Assert.Equal(Bottleneck.VideoCard, BottleneckAnalyzer.Analyze(Frames(200, 150, busy: 98), readings).Kind);
        Assert.Equal(Bottleneck.Unknown, BottleneckAnalyzer.Analyze(Frames(200, 150), readings).Kind);
        Assert.Equal(Bottleneck.Temperature, BottleneckAnalyzer.Analyze(Frames(200, 150, busy: 98), readings with { CpuThrottled = 40 }).Kind);
        Assert.Equal(Bottleneck.FrameLimit, BottleneckAnalyzer.Analyze(Frames(239, 230, busy: 50), readings, fpsLimit: 240).Kind);
        Assert.Equal(Bottleneck.Background, BottleneckAnalyzer.Analyze(Frames(200, 150, busy: 60), readings with { OtherCpu = 35 }).Kind);
    }

    [Fact]
    public void Perfis_preservam_as_sombras_dinamicas_e_nunca_mudam_preferencias_pessoais()
    {
        var video = VideoSettings.Of(ValveDocument.Parse(Encoding.UTF8.GetBytes(Video))!);
        var machine = new Cs2Machine { IsNvidia = true, VideoMemory = 12L << 30, MonitorHz = 180, Measured = Frames(300, 214) };
        foreach (var profile in Enum.GetValues<Cs2Profile>())
        {
            var edits = Cs2Profiles.Plan(profile, video, machine, "0").SelectMany(o => o.Edits).ToList();
            Assert.Contains(edits, e => e.Key == VideoOptions.DynamicShadows && e.To == "1");
            Assert.DoesNotContain(edits, e => e.Key == VideoOptions.Shadows && e.To == "0");
            Assert.All(edits.Where(e => e.Target == Cs2Target.Video), e => Assert.True(VideoOptions.Find(e.Key)!.Accepts(e.To)));
            Assert.All(edits, e => Assert.NotEqual(e.From, e.To));
        }

        Assert.Equal("210", Cs2Profiles.Plan(Cs2Profile.StableFps, video, machine, "0").Single(o => o.Id == "limite").Edits[0].To);
        Assert.Equal("180", Cs2Profiles.Plan(Cs2Profile.ThermalSafe, video, machine, "0").Single(o => o.Id == "limite").Edits[0].To);
        Assert.DoesNotContain(Cs2Profiles.Plan(Cs2Profile.StableFps, video, machine, null), o => o.Id == "limite");
        Assert.DoesNotContain(Cs2Profiles.Plan(Cs2Profile.Competitive, video, machine with { IsNvidia = false }, "0"), o => o.Id == "reflex");
        Assert.Empty(Cs2Profiles.Plan(Cs2Profile.Competitive, VideoSettings.Empty, machine, null));
    }

    [Fact]
    public void Combinacao_da_Valve_para_G_Sync_nao_e_desfeita()
    {
        var video = VideoSettings.Of(ValveDocument.Parse(Encoding.UTF8.GetBytes(Video.Replace("mat_vsync\"\t\t\"0", "mat_vsync\"\t\t\"1").Replace("r_low_latency\"\t\t\"0", "r_low_latency\"\t\t\"1")))!);
        Assert.DoesNotContain(Cs2Profiles.Plan(Cs2Profile.Competitive, video, new() { IsNvidia = true }, "0"), o => o.Id == "sincronia");
        Assert.Contains(Cs2Profiles.Plan(Cs2Profile.Competitive, video, new() { IsNvidia = false }, "0"), o => o.Id == "sincronia");
    }

    [Fact]
    public void Automatico_prioriza_a_temperatura_e_a_energia_nao_e_oferecida_com_calor()
    {
        Assert.Equal(Cs2Profile.ThermalSafe, Cs2Profiles.Resolve(new() { ThermalRisk = true, Bottleneck = Bottleneck.VideoCard }).Profile);
        Assert.Equal(Cs2Profile.MaximumFps, Cs2Profiles.Resolve(new() { Bottleneck = Bottleneck.VideoCard }).Profile);
        Assert.DoesNotContain(Cs2Profiles.Experiments(VideoSettings.Empty, new() { ThermalRisk = true }, "0", false, null), o => o.Id == "energia");
        Assert.Contains(Cs2Profiles.Experiments(VideoSettings.Empty, new(), "0", false, null), o => o.Id == "energia");
    }

    // ---- Experimento e histórico

    [Fact]
    public void Teste_alternado_avanca_so_com_capturas_validas()
    {
        var test = Experiment();
        Assert.Equal(('A', 2), (test.Side, test.RemainingInBlock));
        test = test.With(Run(200, 120)).With(Run(10, 5) with { Problem = "pausa" });
        Assert.Equal((0, 1), (test.Block, test.RemainingInBlock));
        test = test.With(Run(201, 121));
        Assert.Equal((1, 'B'), (test.Block, test.Side));
        test = test.With(Run(220, 135)).With(Run(221, 136)).With(Run(200, 120)).With(Run(200, 121)).With(Run(220, 135));
        Assert.False(test.HasAllCaptures);
        test = test.With(Run(221, 134));
        Assert.True(test.HasAllCaptures);
        Assert.Equal((4, 4), (test.SideOf('A').Count, test.SideOf('B').Count));
        test = test.Judge(new(), DateTime.UtcNow);
        Assert.Equal((ExperimentStatus.Finished, Verdict.Beneficial), (test.Status, test.Verdict));
    }

    [Fact]
    public void Historico_guarda_tudo_e_exporta()
    {
        var store = new Cs2Store(_box.Database);
        var test = Experiment().With(Run(200.5, 120));
        store.Save(test);
        Assert.Equal((test.Id, 1, 'A'), (store.Running()!.Id, store.Running()!.Captures.Count, store.Running()!.Side));
        store.Save(test.Close(ExperimentStatus.Interrupted, DateTime.UtcNow));
        Assert.Null(store.Running());
        store.Save(new Cs2Benchmark { Id = "b", StartedUtc = DateTime.UtcNow, Captures = [Run(200, 120), Run(210, 125) with { Conditions = new() { Scenario = "=perigo;\"x\"" } }, Run(190, 110)] });
        Assert.Equal(200, store.Benchmarks()[0].Typical!.Frames.AverageFps);
        var csv = store.ToCsv().Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(5, csv.Length);
        Assert.Contains(csv, l => l.Contains("200,5", StringComparison.Ordinal));
        Assert.Contains(csv, l => l.Contains("\"'=perigo;\"\"x\"\"\"", StringComparison.Ordinal));
        using var json = System.Text.Json.JsonDocument.Parse(store.ToJson("T9Boost teste"));
        Assert.Equal(1, json.RootElement.GetProperty("Benchmarks").GetArrayLength());
        store.Session = new() { StartedUtc = DateTime.UtcNow, PowerApplied = true, Programs = [new("C:\\a.exe", 5, 7, 32)] };
        Assert.Equal(5, new Cs2Store(_box.Database).Session!.Programs[0].ProcessId);
        store.Session = null;
        Assert.Null(store.Session);
    }

    [Fact]
    public void Resultado_antigo_so_vale_para_a_mesma_mudanca_e_o_mesmo_computador()
    {
        var store = new Cs2Store(_box.Database);
        var optimization = new Cs2Optimization("msaa", "MSAA", "", "", "", OptimizationLevel.Recommended, TestGoal.Performance, [Edit(VideoOptions.Msaa, "4")]);
        store.Save(Experiment() with { Signature = optimization.Signature, Status = ExperimentStatus.Finished });
        Assert.NotNull(store.ResultOf(optimization));
        Assert.Null(store.ResultOf(optimization with { Edits = [Edit(VideoOptions.Msaa, "2")] }));
        Assert.Equal(["driver de vídeo", "versão do jogo"], new CaptureConditions { Driver = "1", Game = "a" }.ChangesTo(new() { Driver = "2", Game = "b", PowerPlan = "outro" }));
    }

    [Fact]
    public void Preferencias_antigas_ganham_os_padroes_do_CS2_Boost()
    {
        _box.Database.Execute("INSERT INTO settings(key, value) VALUES('app', '{\"LightTheme\":true}')");
        var settings = new SettingsStore(_box.Database).Current;
        Assert.True(settings.LightTheme);
        Assert.Equal((false, false, 3.0, 60), (settings.Cs2.GamingPower, settings.Cs2.ManageBackground, settings.Cs2.Criteria.AverageGain, settings.Cs2.Test.CaptureSeconds));
    }

    // ---- Recomendações

    [Fact]
    public void Steam_protecao_e_Windows_nunca_sao_oferecidos_para_fechar()
    {
        var windows = _box.Dir("Windows");
        var steam = _box.Dir("Steam");
        string? Reason(string path, bool window = true) => BackgroundCatalog.ReasonFor(path, window, [windows, steam]);
        Assert.NotNull(Reason(Path.Combine(_box.Root, "Google", "chrome.exe"), false));
        Assert.NotNull(Reason(Path.Combine(_box.Root, "Editor", "editor.exe")));
        Assert.Null(Reason(Path.Combine(_box.Root, "Fabricante", "servico.exe"), false));
        Assert.Null(Reason(Path.Combine(windows, "notepad.exe")));
        Assert.Null(Reason(Path.Combine(steam, "bin", "qualquer.exe")));
        Assert.Null(Reason(Path.Combine(_box.Root, "FACEIT", "faceitclient.exe")));
        Assert.Null(Reason(Path.Combine(_box.Root, "x", "T9Boost.exe")));
    }

    [Fact]
    public void Roteador_que_nao_responde_nao_e_perda_de_pacotes()
    {
        var silent = new NetworkReport { Adapter = "Ethernet" }.WithReplies([null, null, null]);
        Assert.Null(silent.LossPercent);
        var unstable = new NetworkReport { Adapter = "Wi-Fi", IsWireless = true }.WithReplies([2, 40, null, 3]);
        Assert.Equal((25.0, 40.0), (unstable.LossPercent, unstable.WorstMs));
        Assert.Contains(Cs2Advisor.Network(unstable), f => f.Id == "roteador" && f.Status == FindingStatus.Attention);
        Assert.DoesNotContain(Cs2Advisor.Network(silent), f => f.Status == FindingStatus.Attention);
    }

    [Fact]
    public void Opcao_do_Windows_sem_efeito_comprovado_pela_medicao_nao_e_recomendada()
    {
        var hardware = new HardwareInventory(new("Windows 11 Pro", "25H2", 26200, 1, "64 bits", null, DateTime.UtcNow), null, [new("NVIDIA GeForce RTX 3060", "NVIDIA", 12L << 30, "1", null, false, true)], [], null, new(null, null, null, null, null, null, null), [], [], [new("Monitor", 1920, 1080, 60, 180, true, null)]);
        var findings = Cs2Advisor.Windows(new() { GameMode = false, Recording = true }, hardware, VideoSettings.Empty, Frames(200, 100) with { PresentMode = "Hardware: Independent Flip" });
        Assert.Equal(FindingStatus.NoBenefit, findings.Single(f => f.Id == "janela").Status);
        Assert.Equal(["1", "0"], findings.Where(f => f.Edit is not null).Select(f => f.Edit!.To));
        Assert.Contains(Cs2Advisor.Hardware(hardware, null, null, VideoSettings.Empty), f => f.Id == "monitor" && f.Status == FindingStatus.Recommended);
    }

    // ---- Apoio

    private string Backups => Path.Combine(_box.Root, "copias");

    private (Cs2SettingsManager Manager, string File) Manager()
    {
        var file = Sandbox.Write(Path.Combine(_box.Root, "cs2_video.txt"), Video);
        return (new(new Dictionary<Cs2Target, ICs2Target> { [Cs2Target.Video] = new ValveFileTarget(() => file, () => _running, Backups), [Cs2Target.Windows] = _windows }, _changes), file);
    }

    private static SettingEdit Edit(string key, string to) => new(Cs2Target.Video, key, "", to);

    /// <summary>Caso visto na integração contínua: de 0,16 para 0,54 ms parecia 239% pior e escondia um ganho de 67%.</summary>
    [Fact]
    public void Irregularidade_que_ninguem_percebe_nao_decide_o_teste()
    {
        var after = new[] { Run(83.3, 77, step: 0.54), Run(83.2, 77, step: 0.53), Run(83.3, 76, step: 0.55) };
        Assert.Equal(Verdict.Beneficial, Judge(TestGoal.Performance, [Run(50, 47.6, step: 0.16), Run(50, 47.5, step: 0.17), Run(50.1, 47.6, step: 0.16)], after).Verdict);
        Assert.Equal(Verdict.Regression, Judge(TestGoal.Performance, [Run(200, 150, step: 0.5), Run(201, 150, step: 0.51), Run(200, 151, step: 0.5)], [Run(220, 160, step: 1.2), Run(221, 161, step: 1.25), Run(220, 160, step: 1.2)]).Verdict);
    }

    [Fact]
    public void Medicao_simples_e_detalhada_nunca_sao_comparadas_entre_si()
    {
        var detailed = Run(260, 180);
        detailed = detailed with { Frames = detailed.Frames with { PresentMode = "Hardware: Independent Flip" } };
        var result = Judge(TestGoal.Performance, [Run(200, 120), Run(201, 120), Run(200, 121)], [detailed, detailed, detailed]);
        Assert.Equal(Verdict.Inconclusive, result.Verdict);
        Assert.Empty(result.Lines);
    }

    private static ExperimentResult Judge(TestGoal goal, Cs2Capture[] before, Cs2Capture[] after) => Cs2Judge.Judge(goal, before, after, new());

    private static Cs2Experiment Experiment() => new() { Id = Guid.NewGuid().ToString("N"), StartedUtc = DateTime.UtcNow, OptimizationId = "msaa", Name = "MSAA", Signature = "s", Edits = [Edit(VideoOptions.Msaa, "4")] };

    private static FrameMetrics Frames(double average, double low, double? busy = null, double step = 0.5, double? shown = null) => new()
    {
        Frames = 6000, Seconds = 60, AverageFps = average, MedianFps = average, Low1 = low, MeanMs = 1000 / average, DeviationMs = 0.1, StepMs = step, GpuBusyPercent = busy, UntilDisplayedMs = shown,
    };

    private static Cs2Capture Run(double average, double low, double? celsius = null, double step = 0.5, double? shown = null) =>
        new() { Id = Guid.NewGuid().ToString("N"), StartedUtc = DateTime.UtcNow, Frames = Frames(average, low, step: step, shown: shown), Readings = new() { CpuTemperature = celsius } };

    private (string Steam, string Game) Steam()
    {
        var steam = _box.Dir("Steam");
        var library = _box.Dir("Jogos", "SteamLibrary");
        var game = _box.Dir("Jogos", "SteamLibrary", "steamapps", "common", "Counter-Strike Global Offensive");
        Sandbox.Write(Path.Combine(steam, "steamapps", "libraryfolders.vdf"), $"\"libraryfolders\"\n{{\n\"0\"\n{{\n\"path\" \"{library.Replace("\\", "\\\\")}\"\n}}\n}}");
        Sandbox.Write(Path.Combine(library, "steamapps", "appmanifest_730.acf"), "\"AppState\"\n{\n\"appid\" \"730\"\n\"StateFlags\" \"4\"\n\"buildid\" \"987\"\n\"installdir\" \"Counter-Strike Global Offensive\"\n}");
        Sandbox.Write(Path.Combine(game, "game", "bin", "win64", "cs2.exe"));
        Sandbox.Write(Path.Combine(game, "game", "csgo", "steam.inf"), "ClientVersion=2000955\nPatchVersion=1.42.0.2\nappID=730\n");
        Sandbox.Write(Path.Combine(steam, "userdata", "111", "730", "local", "cfg", "cs2_video.txt"), Video);
        Sandbox.Write(Path.Combine(steam, "userdata", "222", "730", "local", "cfg", "cs2_video.txt"), Video);
        Sandbox.Write(Path.Combine(steam, "userdata", "111", "config", "localconfig.vdf"), "\"UserLocalConfigStore\"\n{\n\"Software\"\n{\n\"Valve\"\n{\n\"Steam\"\n{\n\"apps\"\n{\n\"730\"\n{\n\"LaunchOptions\" \"-novid -high +mat_queue_mode 2\"\n}\n}\n}\n}\n}\n}");
        Sandbox.Write(Path.Combine(steam, "config", "loginusers.vdf"), $"\"users\"\n{{\n\"{(76561197960265728 + 111).ToString(CultureInfo.InvariantCulture)}\"\n{{\n\"AccountName\" \"entrada\"\n\"PersonaName\" \"Jogador\"\n\"MostRecent\" \"1\"\n}}\n}}");
        return (steam, game);
    }

    private sealed class Memory : ICs2Target
    {
        private readonly Dictionary<string, string> _values = [];
        public bool Fails { get; set; }
        public string this[string key] { get => _values[key]; set => _values[key] = value; }
        public string? Read(string key) => _values.GetValueOrDefault(key);

        public void Write(IReadOnlyDictionary<string, string> values)
        {
            if (Fails) throw new InvalidOperationException("recusado");
            foreach (var (key, value) in values) _values[key] = value;
        }
    }
}
