using T9Boost.Core.Diagnostics;
using T9Boost.Core.Games;
using T9Boost.Core.Performance;
using T9Boost.Core.Persistence;

namespace T9Boost.Core.Tests;

public sealed class FrameTests
{
    [Fact]
    public void Ritmo_constante_da_o_fps_exato()
    {
        var frames = new FrameStatistics(new ManualClock());
        for (var i = 0; i < 1000; i++) frames.Add(10);
        var now = frames.Snapshot();
        Assert.Equal(100, now.Current!.Value, 0.5);
        Assert.Equal(100, now.Low1!.Value, 0.5);
        Assert.Equal(10, now.FrameMs!.Value, 0.01);
        Assert.Equal(0, frames.Totals()!.Spikes);
    }

    [Fact]
    public void Um_por_cento_low_reflete_os_quadros_lentos()
    {
        var frames = new FrameStatistics(new ManualClock());
        for (var i = 0; i < 10_000; i++) frames.Add(i % 50 == 49 ? 20 : 5); // 2% dos quadros a 20 ms.
        var totals = frames.Totals()!;
        Assert.Equal(50, frames.Snapshot().Low1!.Value, 0.5);
        Assert.Equal(50, totals.Low1!.Value, 0.5);
        Assert.Equal(50, totals.Low01!.Value, 0.5);
        Assert.Equal(1000 / 5.3, totals.Average, 0.5);
        Assert.Equal(200, totals.Spikes);
        Assert.Equal(20, totals.WorstMs);
    }

    [Fact]
    public void Sem_quadros_ou_com_poucos_nada_e_inventado()
    {
        var clock = new ManualClock();
        var frames = new FrameStatistics(clock);
        Assert.Equal(FrameSnapshot.Empty, frames.Snapshot());
        Assert.Null(frames.Totals());
        for (var i = 0; i < 100; i++) frames.Add(16);
        Assert.Null(frames.Snapshot().Low1);
        Assert.NotNull(frames.Snapshot().Current);
        clock.Advance(TimeSpan.FromSeconds(4)); // O jogo parou de apresentar quadros.
        Assert.Null(frames.Snapshot().Current);
    }

    [Fact]
    public void Carregamento_e_valores_invalidos_nao_contam_como_travamento()
    {
        var frames = new FrameStatistics(new ManualClock());
        for (var i = 0; i < 500; i++) frames.Add(8);
        foreach (var ms in new[] { 5000, double.NaN, -1, 0, double.PositiveInfinity }) frames.Add(ms);
        for (var i = 0; i < 500; i++) frames.Add(8);
        var totals = frames.Totals()!;
        Assert.Equal((1000L, 0), (totals.Frames, totals.Spikes));
        Assert.Equal(8, totals.WorstMs);
    }

    [Fact]
    public void Janela_do_um_por_cento_esquece_o_passado_e_o_total_nao()
    {
        var frames = new FrameStatistics(new ManualClock());
        for (var i = 0; i < 300; i++) frames.Add(50);
        for (var i = 0; i < 7000; i++) frames.Add(10); // 70 segundos.
        Assert.Equal(100, frames.Snapshot().Low1!.Value, 0.5);
        Assert.Equal(20, frames.Totals()!.Low1!.Value, 0.2);
    }

    [Fact]
    public void Csv_do_presentmon_e_lido_pelo_nome_das_colunas()
    {
        var reader = new PresentCsvReader();
        Assert.Null(reader.Read("warning: algo antes do cabeçalho"));
        Assert.Null(reader.Read("Application,ProcessID,SwapChainAddress,Runtime,SyncInterval,PresentFlags,Dropped,TimeInSeconds,msInPresentAPI,msBetweenPresents,AllowsTearing,PresentMode"));
        Assert.Equal(new PresentedFrame(4321, "0x1", 6.944), reader.Read("cs2.exe,4321,0x1,DXGI,0,512,0,1.5,0.1,6.944,1,Hardware: Independent Flip"));
        Assert.Null(reader.Read("cs2.exe,43"));
        Assert.Null(reader.Read("cs2.exe,4321,0x1,DXGI,0,512,0,1.5,0.1,NA,1,x"));
    }

    [Fact]
    public void Somente_a_superficie_principal_conta()
    {
        var main = new MainSwapChain();
        for (var i = 0; i < 100; i++)
        {
            main.Accept("jogo");
            if (i % 10 == 0) main.Accept("menu");
        }

        Assert.True(main.Accept("jogo"));
        Assert.False(main.Accept("menu"));
    }
}

public sealed class ThermalTests
{
    [Theory]
    [InlineData(100, 70, ThermalLevel.Normal)]
    [InlineData(100, 82, ThermalLevel.Elevated)]
    [InlineData(100, 92, ThermalLevel.NearLimit)]
    [InlineData(100, 98, ThermalLevel.Critical)]
    [InlineData(83, 70, ThermalLevel.Elevated)] // A mesma temperatura muda de situação conforme o modelo.
    public void Situacao_depende_do_limite_do_modelo(double limit, double celsius, ThermalLevel expected) =>
        Assert.Equal(expected, Thermals.Classify(celsius, new ThermalLimit(limit, "teste")));

    [Fact]
    public void Sem_limite_ou_sem_leitura_nao_ha_classificacao()
    {
        Assert.Equal(ThermalLevel.Unknown, Thermals.Classify(99, null));
        Assert.Equal(ThermalLevel.Unknown, Thermals.Classify(null, new ThermalLimit(90, "teste")));
        Assert.Equal(ThermalLevel.Unknown, Thermals.Classify(new DriveTemperature("SSD", 60, null, null)));
        Assert.Equal(ThermalLevel.NearLimit, Thermals.Classify(new DriveTemperature("SSD", 71, 70, 85)));
        Assert.Equal(ThermalLevel.Critical, Thermals.Classify(new DriveTemperature("SSD", 85, 70, 85)));
    }

    [Theory]
    [InlineData("AMD Ryzen 7 7800X3D 8-Core Processor", 89.0)]
    [InlineData("AMD Ryzen 7 5800X 8-Core Processor", 90.0)]
    [InlineData("AMD Ryzen 5 1600 Six-Core Processor", null)]
    [InlineData("AMD Ryzen 5 5600X 6-Core Processor", null)] // As fontes divergem: fica sem cor.
    [InlineData("Intel(R) Core(TM) i5-12400F", null)]
    [InlineData(null, null)]
    public void Limite_da_amd_so_existe_para_modelo_confirmado(string? name, double? expected) => Assert.Equal(expected, Thermals.ForProcessor(name, null)?.Celsius);

    [Fact]
    public void Limite_informado_pelo_processador_tem_preferencia_e_valor_absurdo_e_recusado()
    {
        Assert.Equal(100, Thermals.ForProcessor("Intel(R) Core(TM) i5-12400F", new(60, 100, null))!.Celsius);
        Assert.Null(Thermals.ForProcessor("Intel(R) Core(TM) i5-12400F", new(60, 12, null)));
    }

    [Fact]
    public void Historico_mantem_extremos_com_memoria_limitada()
    {
        var history = new ThermalHistory(16);
        for (var i = 0; i < 1000; i++) history.Add(40 + i % 40);
        history.Add(null);
        Assert.Null(history.Current);
        Assert.Equal((40.0, 79.0, 59.5), (history.Minimum, history.Maximum, history.Average!.Value));
        Assert.InRange(history.Points.Count, 4, 16);
        Assert.All(history.Points, p => Assert.InRange(p, 40, 79));
    }

    [Fact]
    public void Alerta_exige_leituras_seguidas_e_nao_se_repete_logo()
    {
        var clock = new ManualClock();
        var alert = new ThermalAlert(clock);
        bool Hot(double celsius = 95) => alert.Update(celsius, ThermalLevel.Critical, AlertSensitivity.Critical, 0);
        Assert.False(Hot());
        Assert.False(Hot());
        Assert.True(Hot());
        Assert.True(alert.IsActive);
        Assert.False(Hot());
        clock.Advance(TimeSpan.FromMinutes(11));
        Assert.True(Hot());
        Assert.False(alert.Update(50, ThermalLevel.Normal, AlertSensitivity.Critical, 0));
        Assert.False(alert.IsActive);
        for (var i = 0; i < 5; i++) Assert.False(alert.Update(99, ThermalLevel.Critical, AlertSensitivity.Off, 60));
        clock.Advance(TimeSpan.FromMinutes(11));
        for (var i = 0; i < 2; i++) alert.Update(76, ThermalLevel.Unknown, AlertSensitivity.Critical, 75);
        Assert.True(alert.Update(76, ThermalLevel.Unknown, AlertSensitivity.Critical, 75)); // Valor próprio funciona sem limite conhecido.
    }
}

public sealed class OverlayTests
{
    private static readonly ScreenArea Main = new("A", 0, 0, 1920, 1040, true), Left = new("B", -2560, -200, 0, 1240, false, 1.5);

    [Theory]
    [InlineData(ScreenCorner.TopLeft, 12, 12)]
    [InlineData(ScreenCorner.TopRight, 1558, 12)]
    [InlineData(ScreenCorner.BottomLeft, 12, 918)]
    [InlineData(ScreenCorner.BottomRight, 1558, 918)]
    [InlineData(ScreenCorner.Top, 785, 12)]
    [InlineData(ScreenCorner.Center, 785, 465)]
    [InlineData(ScreenCorner.Right, 1558, 465)]
    public void Cantos(ScreenCorner corner, int x, int y) => Assert.Equal((x, y), OverlayPlacement.Resolve(new() { Corner = corner }, Main, 350, 110));

    [Fact]
    public void Soltar_perto_do_canto_encaixa_e_no_meio_guarda_a_proporcao()
    {
        ScreenArea[] screens = [Main, Left];
        Assert.Equal((ScreenCorner.BottomRight, "A"), Where(OverlayPlacement.Drop(new(), screens, 1540, 905, 350, 110)));
        Assert.Equal((ScreenCorner.TopLeft, "B"), Where(OverlayPlacement.Drop(new(), screens, -2550, -190, 525, 165)));
        var free = OverlayPlacement.Drop(new(), screens, 700, 400, 350, 110);
        Assert.Equal((ScreenCorner.Free, "A"), Where(free));
        Assert.Equal((700, 400), OverlayPlacement.Resolve(free, Main, 350, 110));
        // A mesma preferência continua dentro da tela depois de trocar a resolução.
        var (x, y) = OverlayPlacement.Resolve(free, new("A", 0, 0, 1280, 680, true), 350, 110);
        Assert.InRange(x, 0, 930);
        Assert.InRange(y, 0, 570);

        static (ScreenCorner, string) Where(OverlaySettings s) => (s.Corner, s.Monitor);
    }

    [Fact]
    public void Monitor_desconectado_volta_ao_principal_e_nunca_fica_fora_da_tela()
    {
        Assert.Same(Main, OverlayPlacement.Choose([Left, Main], "sumiu"));
        Assert.Same(Left, OverlayPlacement.Choose([Main, Left], "B"));
        Assert.Equal((0, 0), OverlayPlacement.Resolve(new() { Corner = ScreenCorner.BottomRight }, new("C", 0, 0, 300, 100, true), 350, 110));
        Assert.Equal((0, 0), OverlayPlacement.Resolve(new() { Corner = ScreenCorner.Free, X = double.NaN, Y = -4 }, Main, 350, 110));
    }

    [Theory]
    [InlineData(null, CpuDriverStatus.Missing)]
    [InlineData("texto", CpuDriverStatus.Missing)]
    [InlineData("2.0.1.0", CpuDriverStatus.Outdated)]
    [InlineData("2.1.0.0", CpuDriverStatus.Ready)]
    [InlineData("2.2.0.0", CpuDriverStatus.Ready)]
    public void Driver_do_processador_e_classificado_pela_versao(string? registered, CpuDriverStatus expected) => Assert.Equal(expected, CpuDriver.Classify(registered));

    [Fact]
    public void Ajuste_de_uma_versao_mais_nova_nao_impede_o_T9Recovery()
    {
        using var box = new Sandbox();
        var changes = new Core.Recovery.ChangeStore(box.Database);
        var driver = changes.Add(Core.Recovery.ChangeKind.Driver, "PawnIO", "PawnIO", "", "2.2.0");
        changes.Add(Core.Recovery.ChangeKind.Startup, "Outro", "x", "", "");
        box.Database.Execute("UPDATE changes SET kind='Futuro' WHERE name='Outro'");
        Assert.Equal(driver.Id, Assert.Single(changes.Active()).Id);
    }

    [Fact]
    public void Painel_minimizado_volta_inteiro_uma_unica_vez()
    {
        var restored = new OverlaySettings { IsMinimized = true, ScalePercent = 120 }.Restored();
        Assert.Equal((false, 120), (restored.IsMinimized, restored.ScalePercent));
        Assert.True((restored with { IsMinimized = true }).Restored().IsMinimized);
    }

    [Fact]
    public void Inicializacao_com_o_Windows_e_ligada_uma_unica_vez_para_quem_ja_usava()
    {
        var used = new AppSettings { OnboardingCompleted = true };
        Assert.True(used.ShouldStartWithWindows(alreadyRegistered: false));
        Assert.False(used.ShouldStartWithWindows(alreadyRegistered: true));
        Assert.False(new AppSettings().ShouldStartWithWindows(alreadyRegistered: false));
        Assert.False((used with { StartupRevision = AppSettings.CurrentStartupRevision }).ShouldStartWithWindows(false));
        Assert.False((used with { Overlay = new() { Enabled = false } }).ShouldStartWithWindows(false));
        Assert.False((used with { Overlay = new() { OpenWithWindows = false } }).ShouldStartWithWindows(false));
    }

    [Fact]
    public void Preferencias_de_uma_versao_anterior_recebem_os_padroes_do_painel()
    {
        using var box = new Sandbox();
        new SettingsStore(box.Database).Update(s => s with { LightTheme = true });
        // Retira o painel do que foi gravado, como em um banco criado antes dele.
        var (key, json) = box.Database.Query("SELECT key, value FROM settings", r => (r.GetString(0), r.GetString(1))).Single();
        var node = System.Text.Json.Nodes.JsonNode.Parse(json)!.AsObject();
        Assert.True(node.Remove("Overlay") || node.Remove("overlay"));
        box.Database.Execute("UPDATE settings SET value = $v WHERE key = $k", ("$v", node.ToJsonString()), ("$k", key));

        var settings = new SettingsStore(box.Database).Current;
        Assert.True(settings.LightTheme);
        Assert.Equal(new OverlaySettings(), settings.Overlay);
        Assert.False(settings.Overlay.OpenWithGames || settings.Overlay.ReadCpuTemperature);

        // Também quando falta só uma opção dentro do grupo.
        node["Overlay"] = new System.Text.Json.Nodes.JsonObject { ["ScalePercent"] = 150 };
        box.Database.Execute("UPDATE settings SET value = $v", ("$v", node.ToJsonString()));
        Assert.Equal(new OverlaySettings { ScalePercent = 150 }, new SettingsStore(box.Database).Current.Overlay);
    }
}

public sealed class SessionTests
{
    [Fact]
    public void Partida_e_resumida_gravada_e_lida()
    {
        using var box = new Sandbox();
        var start = new DateTime(2026, 5, 1, 20, 0, 0, DateTimeKind.Utc);
        var recorder = new GameSessionRecorder("Jogo", start);
        for (var i = 0; i < 60; i++)
        {
            recorder.Add(new LiveSample { TakenUtc = start.AddSeconds(i), CpuPercent = 50, GpuPercent = i % 2 == 0 ? 90 : 100, GpuTemperature = 60 + i % 11, GpuThrottling = i >= 50 });
            for (var f = 0; f < 100; f++) recorder.Frames.Add(10);
        }

        var store = new GameSessionStore(box.Database);
        store.Add(recorder.Finish(start.AddMinutes(1)));
        var saved = Assert.Single(new GameSessionStore(box.Database).Recent(10));
        Assert.Equal(("Jogo", TimeSpan.FromMinutes(1)), (saved.Game, saved.Duration));
        Assert.Equal((100.0, 6000L), (Math.Round(saved.Frames!.Average), saved.Frames.Frames));
        Assert.Equal((50.0, 95.0), (saved.CpuAverage, saved.GpuAverage));
        Assert.Equal((60.0, 70.0), (saved.GpuTemperature!.Minimum, saved.GpuTemperature.Maximum));
        Assert.Equal(10, saved.GpuThrottledSeconds);
        Assert.Null(saved.CpuTemperature); // Não havia sensor: nada é preenchido.
        Assert.Null(saved.CpuThrottledSeconds);
    }

    [Theory]
    [InlineData("/jogos/qualquer/Game.exe", true, 60.0, true)]
    [InlineData("/jogos/qualquer/Game.exe", false, 60.0, false)] // Em janela, só pela lista do Windows ou do usuário.
    [InlineData("/jogos/qualquer/Game.exe", true, 3.0, false)]
    [InlineData("/jogos/qualquer/Game.exe", true, null, false)]
    [InlineData("/programas/chrome.exe", true, 80.0, false)] // Vídeo em tela cheia.
    [InlineData("/programas/VLC.exe", true, 80.0, false)]
    [InlineData("/windows/System32/algo.exe", true, 80.0, false)]
    public void Programa_em_tela_inteira_que_desenha_em_3d_e_tratado_como_jogo(string path, bool covers, double? gpu, bool expected) =>
        Assert.Equal(expected, GameHeuristics.IsLikelyGame(new(Path.GetFullPath(path), covers, gpu), Path.GetFullPath("/windows")));

    [Fact]
    public void Jogos_conhecidos_sao_reconhecidos_pelo_executavel()
    {
        Assert.Equal("Counter-Strike 2", KnownGames.Find("cs2.exe"));
        Assert.Null(KnownGames.Find("explorer.exe"));
        Assert.Null(KnownGames.Find("steam.exe"));
    }
}

/// <summary>Relógio que só anda quando o teste manda.</summary>
internal sealed class ManualClock : TimeProvider
{
    private DateTimeOffset _now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => _now;
    public override long GetTimestamp() => _now.Ticks;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public void Advance(TimeSpan time) => _now += time;
}
