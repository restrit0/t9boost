using T9Boost.Core.Fans;
using T9Boost.Core.Persistence;

namespace T9Boost.Core.Tests;

public class FanBoostTests
{
    private const string Cpu = "cpu", Case = "case";
    private DateTime _now = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    private static FakeFans Board() => new FakeFans().Add(Cpu, "CPU Fan").Add(Case, "System Fan #1");

    private static FanPlan Plan(FanProfile profile = FanProfile.Balanced, bool smart = false, int slow = 5, params string[] ids) =>
        new(profile, [.. (ids.Length > 0 ? ids : [Cpu, Case]).Select(i => new FanAssignment(i, i == Cpu ? FanRole.Processor : FanRole.Case, FanSource.Processor, FanCurve.For(profile, i == Cpu ? FanRole.Processor : FanRole.Case, 90)))], smart, slow);

    private CoolingStatus Run(FanEngine engine, double? celsius, int seconds = 6, double load = 20, double? graphics = null)
    {
        CoolingStatus status = null!;
        for (var i = 0; i < seconds; i++) status = engine.Tick(new(celsius, null, graphics, load, 60, 90), _now = _now.AddSeconds(1));
        return status;
    }

    private static FanStatus Of(CoolingStatus s, string id) => s.Fans.Single(f => f.Id == id);

    // ---- Curvas

    [Theory]
    [InlineData(20, 30)]
    [InlineData(35, 35)]
    [InlineData(60, 70)]
    [InlineData(65, 80)]
    [InlineData(95, 100)]
    public void A_curva_interpola_entre_os_pontos(double celsius, double percent) => Assert.Equal(percent, FanCurve.Example.At(celsius), 6);

    [Fact]
    public void Curvas_que_deixariam_o_processador_sem_ventilacao_sao_recusadas()
    {
        static string? Problem(params (double, double)[] points) => new FanCurve([.. points.Select(p => new FanPoint(p.Item1, p.Item2))]).Problem(FanRole.Processor, 90);
        Assert.Null(Problem((40, 30), (80, 100)));
        Assert.NotNull(Problem((40, 30)));
        Assert.NotNull(Problem((40, 0), (80, 100)));
        Assert.NotNull(Problem((40, 60), (80, 50)));
        Assert.NotNull(Problem((40, 30), (90, 40)));
        Assert.NotNull(Problem((40, 30), (40, 100)));
        Assert.NotNull(Problem((40, 30), (80, 120)));
        Assert.NotNull(Problem((double.NaN, 30), (80, 100)));
    }

    [Fact]
    public void Os_perfis_prontos_sao_seguros_para_qualquer_limite()
    {
        foreach (var limit in new double?[] { null, 61, 70, 80, 89, 90, 95, 100, 105, 110 })
            foreach (var role in new[] { FanRole.Processor, FanRole.Case })
                foreach (var profile in Enum.GetValues<FanProfile>().Where(p => p != FanProfile.Bios))
                    Assert.True(FanCurve.For(profile, role, limit).Problem(role, limit) is null, $"{profile} {role} {limit}");
    }

    [Fact]
    public void Editar_a_curva_nunca_a_deixa_invertida_nem_abaixo_do_minimo()
    {
        var random = new Random(9);
        var curve = FanCurve.Example;
        for (var i = 0; i < 3000; i++)
        {
            curve = random.Next(4) switch { 0 => curve.Add(random.Next(0, 130)), 1 => curve.Remove(random.Next(-1, 14)), _ => curve.Move(random.Next(curve.Points.Count), random.Next(-50, 200), random.Next(-50, 200), FanRole.Processor) };
            Assert.InRange(curve.Points.Count, 2, FanCurve.MaximumPoints);
            Assert.All(curve.Points, p => Assert.True(p.Celsius is >= 20 and <= 100 && p.Percent is >= 30 and <= 100));
            for (var j = 1; j < curve.Points.Count; j++) Assert.True(curve.Points[j].Celsius > curve.Points[j - 1].Celsius && curve.Points[j].Percent >= curve.Points[j - 1].Percent);
        }
    }

    [Fact]
    public void Retirar_uma_ventoinha_a_solta_na_hora_inclusive_a_ultima_e_no_meio_do_turbo()
    {
        var now = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        CoolingStatus status = new("Simulado", FanProfile.Balanced, true, now.AddMinutes(4.5), [new("/a", "CPU Fan", 900, 50, 50, FanState.Controlled), new("/b", "System Fan #1", 900, 50, 50, FanState.Controlled)]);
        var all = new FanSettings().Update(status, 90, now);
        Assert.Equal([FanRequest.Plan, FanRequest.Turbo], all.Select(c => c.Request));
        Assert.Equal((2, 5), (all[1].Fans!.Count, all[1].Minutes));
        Assert.All(all, c => Assert.True(c.IsValid(90)));

        var one = new FanSettings().With(new("/a", FanNames.WaterCooler));
        var left = one.Update(status, 90, now);
        Assert.Equal(["/b"], left[0].Plan!.Fans.Select(f => f.Id));
        Assert.Equal(["/b"], left[1].Fans!);
        Assert.Equal([FanRequest.Release, FanRequest.EndTurbo], one.With(new("/b", Managed: false)).Update(status, 90, now).Select(c => c.Request));
        Assert.Empty(one.Update(status with { Profile = FanProfile.Bios, IsTurbo = false }, 90, now));
    }

    // ---- Controle

    [Fact]
    public void So_e_controlado_depois_da_releitura()
    {
        var board = Board();
        var engine = new FanEngine(board);
        engine.Apply(Plan());
        Assert.Equal(FanState.Applying, Of(Run(engine, 50, 1), Cpu).State);
        var status = Run(engine, 50, 3);
        Assert.Equal(FanState.Controlled, Of(status, Cpu).State);
        Assert.Equal(Of(status, Cpu).Requested, Of(status, Cpu).Percent);
    }

    [Fact]
    public void Um_comando_perdido_e_repetido()
    {
        var board = Board();
        board.Fans[Cpu].LostWrites = 3;
        var engine = new FanEngine(board);
        engine.Apply(Plan());
        Assert.Equal(FanState.Controlled, Of(Run(engine, 50, 8), Cpu).State);
    }

    [Fact]
    public void Quem_recusa_o_controle_volta_para_a_bios_e_isso_e_dito()
    {
        var board = Board();
        board.Fans[Cpu].IgnoresWrites = true;
        var engine = new FanEngine(board);
        engine.Apply(Plan());
        var status = Run(engine, 50, 12);
        Assert.Equal(FanState.Refused, Of(status, Cpu).State);
        Assert.Equal(FanState.Controlled, Of(status, Case).State);
        Assert.DoesNotContain(Cpu, engine.Owned);
    }

    [Fact]
    public void Acelera_na_hora_e_desacelera_devagar()
    {
        var board = Board();
        var engine = new FanEngine(board);
        engine.Apply(Plan(slow: 10));
        var cool = Of(Run(engine, 45, 10), Cpu).Requested!.Value;
        var hot = Of(Run(engine, 72, 4), Cpu).Requested!.Value;
        Assert.True(hot > cool + 20);
        Assert.Equal(hot, Of(Run(engine, 45, 5), Cpu).Requested);
        var after = Of(Run(engine, 45, 10), Cpu).Requested!.Value;
        Assert.True(after < hot && after > cool);
        Assert.InRange(Of(Run(engine, 45, 60), Cpu).Requested!.Value, cool - 1, cool + 6);
    }

    [Fact]
    public void Oscilacao_pequena_nao_muda_a_velocidade()
    {
        var board = Board();
        var engine = new FanEngine(board);
        engine.Apply(Plan(slow: 3));
        Run(engine, 62, 10);
        var writes = board.Fans[Cpu].Writes.Count;
        for (var i = 0; i < 40; i++) Run(engine, i % 2 == 0 ? 60 : 61, 1);
        Assert.True(board.Fans[Cpu].Writes.Count - writes <= 3, $"{board.Fans[Cpu].Writes.Count - writes} mudanças");
    }

    [Fact]
    public void Perto_do_limite_tudo_vai_a_cem_em_qualquer_perfil()
    {
        var board = Board();
        var engine = new FanEngine(board);
        engine.Apply(Plan(FanProfile.Silent));
        Run(engine, 45, 5);
        var status = Run(engine, 85, 1);
        Assert.All(board.Fans.Values, f => Assert.Equal(100, f.Written));
        Assert.True(status.IsProtecting);
    }

    [Fact]
    public void O_teste_nunca_vence_a_protecao()
    {
        var board = Board();
        var engine = new FanEngine(board);
        engine.Test([Cpu], 50);
        Run(engine, 50, 3);
        Assert.Equal(50, board.Fans[Cpu].Written);
        Run(engine, 86, 1);
        Assert.Equal(100, board.Fans[Cpu].Written);
        engine.EndTest();
        Run(engine, 50, 4);
        Assert.Null(board.Fans[Cpu].Written);
    }

    [Fact]
    public void Sem_temperatura_vai_a_cem_e_depois_devolve()
    {
        var board = Board();
        var engine = new FanEngine(board);
        engine.Apply(Plan());
        Run(engine, 50, 5);
        Run(engine, null, 4);
        Assert.Equal(100, board.Fans[Cpu].Written);
        var status = Run(engine, null, 16);
        Assert.Null(board.Fans[Cpu].Written);
        Assert.NotNull(status.Stopped);
        Assert.Empty(engine.Owned);
    }

    [Fact]
    public void A_bomba_nunca_e_alterada()
    {
        var board = Board().Add("pump", "Pump Fan").Add("aio", "AIO Pump");
        var engine = new FanEngine(board);
        engine.Turbo([Cpu, "pump", "aio"], null, _now);
        engine.Test(["pump"], 50);
        Run(engine, 80, 5);
        Assert.Empty(board.Fans["pump"].Writes);
        Assert.Empty(board.Fans["aio"].Writes);
        Assert.Equal(100, board.Fans[Cpu].Written);
    }

    [Fact]
    public void Canal_so_de_leitura_nao_recebe_comando()
    {
        var board = new FakeFans().Add(Cpu, "CPU Fan", f => f.CanControl = false);
        var engine = new FanEngine(board);
        engine.Turbo([Cpu], null, _now);
        Assert.Equal(FanState.ReadOnly, Of(Run(engine, 50), Cpu).State);
        Assert.Empty(board.Fans[Cpu].Writes);
    }

    [Fact]
    public void Ventoinha_que_para_por_falta_de_forca_recebe_um_minimo_maior()
    {
        var board = new FakeFans().Add(Cpu, "CPU Fan", f => f.StallsBelow = 45);
        var engine = new FanEngine(board);
        engine.Apply(Plan(FanProfile.Silent, ids: Cpu));
        var status = Run(engine, 40, 20);
        Assert.True(Of(status, Cpu).Rpm > 0);
        Assert.True(Of(status, Cpu).Requested >= 45);
        Assert.Equal(FanState.Controlled, Of(status, Cpu).State);
    }

    [Fact]
    public void Ventoinha_travada_e_apontada_mas_conector_vazio_nao()
    {
        var board = Board().Add("empty", "System Fan #2", f => f.Present = false);
        board.Fans["empty"].Rpm = 0;
        var engine = new FanEngine(board);
        engine.Apply(Plan(ids: [Cpu, Case, "empty"]));
        Run(engine, 50, 5);
        board.Fans[Case].Jammed = true;
        var status = Run(engine, 50, 20);
        Assert.Equal(FanState.Stopped, Of(status, Case).State);
        Assert.Equal(FanState.NoRotation, Of(status, "empty").State);
        Assert.Empty(board.Fans["empty"].Writes);
    }

    // ---- Turbo

    [Fact]
    public void Turbo_confere_a_resposta_e_volta_ao_perfil_no_fim()
    {
        var board = Board();
        var engine = new FanEngine(board);
        engine.Apply(Plan());
        var before = Of(Run(engine, 50, 10), Cpu).Requested;
        engine.Turbo([Cpu, Case], _now.AddMinutes(1), _now);
        var status = Run(engine, 50, 12);
        Assert.True(status.IsTurbo);
        Assert.All(status.Fans, f => Assert.Equal((100d, FanState.Controlled, FanResponse.Rose), (f.Requested!.Value, f.State, f.Response)));
        status = Run(engine, 50, 180);
        Assert.False(status.IsTurbo);
        Assert.InRange(Of(status, Cpu).Requested!.Value, before!.Value - 1, before.Value + 6);
        Assert.Equal(FanProfile.Balanced, status.Profile);
    }

    [Fact]
    public void Turbo_sobre_a_bios_devolve_para_a_bios()
    {
        var board = Board();
        var engine = new FanEngine(board);
        Run(engine, 50, 2);
        engine.Turbo([Cpu], null, _now);
        Run(engine, 50, 5);
        engine.EndTurbo();
        Assert.Equal(FanState.Automatic, Of(Run(engine, 50, 3), Cpu).State);
        Assert.Null(board.Fans[Cpu].Written);
    }

    [Fact]
    public void Turbo_nao_da_por_atendida_a_ventoinha_que_nao_reage()
    {
        var board = Board();
        board.Fans[Case].Jammed = true;
        board.Fans[Case].Rpm = 0;
        var engine = new FanEngine(board);
        Run(engine, 50, 2);
        engine.Turbo([Cpu, Case], null, _now);
        var status = Run(engine, 50, 14);
        Assert.Equal(FanResponse.Rose, Of(status, Cpu).Response);
        Assert.Equal(FanResponse.Flat, Of(status, Case).Response);
        Assert.Equal(FanState.NoRotation, Of(status, Case).State);
    }

    [Fact]
    public void No_maximo_e_ainda_quente_e_dito()
    {
        var engine = new FanEngine(Board());
        engine.Turbo([Cpu, Case], null, _now);
        Assert.False(Run(engine, 88, 40).IsOverwhelmed);
        var status = Run(engine, 88, 40);
        Assert.True(status.IsOverwhelmed);
        Assert.Contains(FanAdvisor.Evaluate(new(88, 15, 90, 1500, status)), f => f.Text == FanAdvisor.CoolingNotEnough);
    }

    // ---- Devolução

    [Fact]
    public void Devolucao_perdida_e_repetida_ate_conferir()
    {
        var board = Board();
        var engine = new FanEngine(board);
        engine.Apply(Plan());
        Run(engine, 50, 5);
        board.Fans[Cpu].LostRestores = 2;
        Assert.True(engine.ReleaseAll(() => { }));
        Assert.All(board.Fans.Values, f => Assert.Null(f.Written));
        Assert.Empty(engine.Owned);
    }

    [Fact]
    public void Devolucao_impossivel_deixa_em_cem_e_nunca_em_baixa()
    {
        var board = Board();
        var engine = new FanEngine(board);
        engine.Apply(Plan(FanProfile.Silent));
        Run(engine, 40, 5);
        board.Fans[Cpu].IgnoresRestore = true;
        Assert.False(engine.ReleaseAll(() => { }));
        Assert.Equal(100, board.Fans[Cpu].Written);
        Assert.Null(board.Fans[Case].Written);
    }

    [Fact]
    public void Voltar_para_a_bios_com_o_motor_ligado_tambem_confere()
    {
        var board = Board();
        var engine = new FanEngine(board);
        engine.Apply(Plan(FanProfile.Silent));
        Run(engine, 40, 5);
        board.Fans[Cpu].LostRestores = 1;
        board.Fans[Case].IgnoresRestore = true;
        engine.Apply(null);
        var status = Run(engine, 40, 15);
        Assert.Equal(FanState.Automatic, Of(status, Cpu).State);
        Assert.Equal((FanState.Unrestored, 100d), (Of(status, Case).State, board.Fans[Case].Written!.Value));
        board.Fans[Case].IgnoresRestore = false;
        engine.Apply(Plan()); // Continua podendo ser controlada de novo.
        Assert.Equal(FanState.Controlled, Of(Run(engine, 40, 5), Case).State);
    }

    [Fact]
    public void Depois_da_suspensao_o_perfil_e_escrito_de_novo()
    {
        var board = Board();
        var engine = new FanEngine(board);
        engine.Apply(Plan());
        Run(engine, 50, 5);
        Assert.True(engine.Suspend(() => { }));
        Assert.All(board.Fans.Values, f => Assert.Null(f.Written));
        Run(engine, 50, 3);
        Assert.All(board.Fans.Values, f => Assert.Null(f.Written));
        engine.Resume();
        Assert.Equal(FanState.Controlled, Of(Run(engine, 50, 4), Cpu).State);

        // Sem o aviso do Windows, o intervalo denuncia a suspensão, e o que o controlador esqueceu é reescrito.
        board.Fans[Cpu].Written = null;
        _now = _now.AddHours(3);
        Assert.Equal(FanState.Controlled, Of(Run(engine, 50, 3), Cpu).State);
    }

    // ---- Pedidos, preferências e arquivo

    [Fact]
    public void Pedidos_fora_das_listas_e_limites_sao_recusados()
    {
        Assert.True(new FanCommand(FanRequest.Plan) { Plan = Plan() }.IsValid(90));
        Assert.True(new FanCommand(FanRequest.Turbo) { Fans = [Cpu] }.IsValid(90));
        Assert.False(new FanCommand(FanRequest.Plan).IsValid(90));
        Assert.False(new FanCommand((FanRequest)99).IsValid(90));
        Assert.False(new FanCommand(FanRequest.Turbo) { Fans = [Cpu], Minutes = 9999 }.IsValid(90));
        Assert.False(new FanCommand(FanRequest.Test) { Fans = [Cpu], Value = 10 }.IsValid(90));
        Assert.False(new FanCommand(FanRequest.Graphics) { Value = double.NaN }.IsValid(90));
        FanCurve weak = new([new(40, 30), new(90, 40)]);
        Assert.False(new FanCommand(FanRequest.Plan) { Plan = Plan() with { Fans = [new(Cpu, FanRole.Processor, FanSource.Processor, weak)] } }.IsValid(90));
        Assert.False(new FanCommand(FanRequest.Plan) { Plan = Plan() with { Fans = [new(Cpu, FanRole.Pump, FanSource.Processor, FanCurve.Example)] } }.IsValid(90));
    }

    [Fact]
    public void O_nome_do_usuario_so_aumenta_o_cuidado()
    {
        Assert.Equal(FanRole.Pump, FanNames.RoleOf("System Fan #2", FanNames.WaterCooler));
        Assert.Equal(FanRole.Pump, FanNames.RoleOf("Pump Fan", "Fan traseira"));
        Assert.Equal(FanRole.Processor, FanNames.RoleOf("CPU Fan", "Fan traseira"));
        Assert.Equal(FanRole.Processor, FanNames.RoleOf("System Fan #1", "Cooler do processador"));
        Assert.Equal(FanRole.Case, FanNames.RoleOf("System Fan #1", ""));
    }

    [Fact]
    public void Preferencias_sobrevivem_a_gravacao_e_montam_o_plano()
    {
        using var folder = new Sandbox();
        var database = new Database(Path.Combine(folder.Root, "t9.db"));
        FanCurve own = new([new(35, 40), new(75, 100)]);
        new SettingsStore(database).Update(s => s with { Fans = s.Fans.With(new(Cpu, "Cooler", true, FanSource.Hottest, own)).With(new(Case, Managed: false)) });
        var saved = new SettingsStore(database).Current.Fans;
        FanStatus[] fans = [new(Cpu, "CPU Fan", 900, null, null, FanState.Automatic), new(Case, "System Fan #1", 700, null, null, FanState.Automatic)];
        var plan = saved.PlanFor(FanProfile.Custom, fans, 90)!;
        Assert.Equal((Cpu, FanSource.Hottest, own), (plan.Fans.Single().Id, plan.Fans[0].Source, plan.Fans[0].Curve));
        Assert.Null(plan.Problem(90));
        Assert.Null(saved.PlanFor(FanProfile.Bios, fans, 90));
    }

    [Fact]
    public void Perfil_exportado_volta_igual_e_arquivo_inseguro_e_recusado()
    {
        Dictionary<string, FanRole> known = new() { [Cpu] = FanRole.Processor };
        var original = new SavedFanProfile("Meu perfil", [new(Cpu, "Cooler", true, FanSource.Processor, FanCurve.Example)], true, 8);
        var back = FanProfileFile.Import(FanProfileFile.Export(original), known, 90);
        Assert.Equal((original.Name, original.Fans[0]), (back.Name, back.Fans[0]));
        foreach (var bad in new[] { "", "{}", "[1]", "null", """{"Name":"x","Fans":[null]}""", FanProfileFile.Export(original with { Fans = [new("outra", Curve: FanCurve.Example)] }), FanProfileFile.Export(original with { Fans = [new(Cpu, Curve: new([new(40, 0), new(90, 10)]))] }), new string('x', 70_000) })
            Assert.Throws<InvalidDataException>(() => FanProfileFile.Import(bad, known, 90));
    }

    // ---- Diagnóstico, avisos e jogos

    [Fact]
    public void O_caso_de_88_graus_com_pouco_uso_e_reconhecido()
    {
        var found = FanAdvisor.Evaluate(new(88, 15, 90, 750, null));
        Assert.Contains(found, f => f.Kind == FindingKind.Critical && f.Text.StartsWith("Temperatura anormalmente elevada", StringComparison.Ordinal));
        Assert.Equal((FindingKind.Hot, "Atenção térmica"), FanAdvisor.Classify(88, 90));
        Assert.Equal(["Temperatura baixa", "Temperatura moderada", "Temperatura elevada", "Atenção térmica", "No limite de operação"], new[] { 60d, 75, 84, 89, 90 }.Select(c => FanAdvisor.Classify(c, 90).Text));
        Assert.True(FanAdvisor.IsAtRisk(88, 90));
        Assert.False(FanAdvisor.IsAtRisk(70, 90));
    }

    [Fact]
    public void O_teste_de_resposta_nao_desacelera_com_calor()
    {
        Assert.Equal([50, 75, 100], FanTestResult.Allowed(50, 90, 80));
        Assert.Equal([75, 100], FanTestResult.Allowed(75, 90, 60));
        Assert.Equal([100], FanTestResult.Allowed(85, 90, 40));
        Assert.True(new FanTestResult("a", [(50, 800), (100, 1500)]).Responds);
        Assert.False(new FanTestResult("a", [(50, 800), (100, 810)]).Responds);
        Assert.False(new FanTestResult("a", [(50, 0), (100, 0)]).Responds);
    }

    [Fact]
    public void Cada_problema_e_avisado_uma_vez()
    {
        var alerts = new CoolingAlerts();
        CoolingStatus With(FanState state) => new("x", FanProfile.Balanced, false, null, [new(Cpu, "CPU Fan", 0, 100, 100, state)]);
        Assert.Single(alerts.Update(With(FanState.Stopped), f => f.Name, _now));
        Assert.Empty(alerts.Update(With(FanState.Stopped), f => f.Name, _now.AddSeconds(1)));
        Assert.Empty(alerts.Update(With(FanState.Controlled), f => f.Name, _now.AddSeconds(2)));
        Assert.Empty(alerts.Update(With(FanState.Stopped), f => f.Name, _now.AddSeconds(3)));
        alerts.Update(With(FanState.Controlled), f => f.Name, _now.AddMinutes(19));
        Assert.Single(alerts.Update(With(FanState.Stopped), f => f.Name, _now.AddMinutes(20)));
    }

    [Fact]
    public void O_perfil_de_jogos_so_sai_depois_de_esfriar()
    {
        var gaming = new GamingCooling();
        var keep = TimeSpan.FromMinutes(3);
        Assert.Equal(FanProfile.Gaming, gaming.Update(true, FanProfile.Silent, keep, 70, 90, _now));
        Assert.Null(gaming.Update(true, FanProfile.Gaming, keep, 70, 90, _now.AddMinutes(40)));
        var closed = _now.AddHours(1);
        Assert.Null(gaming.Update(false, FanProfile.Gaming, keep, 50, 90, closed));
        Assert.Null(gaming.Update(false, FanProfile.Gaming, keep, 75, 90, closed.AddMinutes(5)));
        Assert.Equal(FanProfile.Silent, gaming.Update(false, FanProfile.Gaming, keep, 60, 90, closed.AddMinutes(6)));
        Assert.Null(gaming.Update(false, FanProfile.Silent, keep, 60, 90, closed.AddMinutes(7)));
        gaming.Update(true, FanProfile.Silent, keep, 70, 90, _now);
        gaming.Cancel();
        Assert.Null(gaming.Update(false, FanProfile.Custom, keep, 40, 90, closed.AddHours(1)));
    }

    [Fact]
    public void Programas_que_disputam_as_ventoinhas_sao_reconhecidos()
    {
        var found = FanConflicts.Find(["explorer", "fancontrol", "GCC"]);
        Assert.Equal([("Fan Control", true), ("Gigabyte Control Center", false)], found.Select(c => (c.Name, c.Blocks)));
    }
}
