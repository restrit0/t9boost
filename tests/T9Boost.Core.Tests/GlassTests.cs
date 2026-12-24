using T9Boost.Core.Glass;
using T9Boost.Core.Persistence;
using Xunit;

namespace T9Boost.Core.Tests;

public sealed class GlassTests
{
    private static readonly GlassPart[] All = Enum.GetValues<GlassPart>();
    private static readonly DateTime Start = new(2026, 12, 24, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void O_padrao_e_desligado_leve_com_todos_os_componentes_e_suspensao_em_jogos()
    {
        using var sandbox = new Sandbox();
        var glass = new SettingsStore(new Database(Path.Combine(sandbox.Root, "t.db"))).Current.Glass;
        Assert.False(glass.Enabled);
        Assert.Equal(GlassLevel.Light, glass.Level);
        Assert.Equal(All, glass.Parts);
        Assert.True(glass.SuspendInGames);
    }

    [Fact]
    public void Preferencias_sao_lidas_de_volta()
    {
        using var sandbox = new Sandbox();
        var database = new Database(Path.Combine(sandbox.Root, "t.db"));
        new SettingsStore(database).Update(s => s with { Glass = s.Glass with { Enabled = true, Level = GlassLevel.Intense, Parts = [GlassPart.Taskbar] } });
        var glass = new SettingsStore(database).Current.Glass;
        Assert.True(glass is { Enabled: true, Level: GlassLevel.Intense, SuspendInGames: true });
        Assert.Equal([GlassPart.Taskbar], glass.Parts);
    }

    [Fact]
    public void O_catalogo_so_usa_origens_oficiais_e_hashes_completos()
    {
        Assert.Equal("github.com", GlassCatalog.SetupAddress.Host);
        Assert.StartsWith("/ramensoftware/windhawk/releases/", GlassCatalog.SetupAddress.AbsolutePath, StringComparison.Ordinal);
        Assert.All(GlassCatalog.Modules, m =>
        {
            Assert.All([m.Sha256X64, m.Sha256Arm64], h => Assert.Matches("^[0-9A-F]{64}$", h));
            Assert.All([m.Address(true), m.Address(false)], a => Assert.True(a is { Scheme: "https", Host: "mods.windhawk.net" }));
            Assert.True(GlassModule.IsOurs(m.FileName));
        });
        Assert.Equal(10, GlassCatalog.Modules.SelectMany(m => new[] { m.Sha256X64, m.Sha256Arm64 }).Distinct().Count());
        Assert.False(GlassModule.IsOurs("windows-11-taskbar-styler_1.11.2_123456.dll"));
        Assert.False(GlassModule.IsOurs(null));
    }

    [Fact]
    public void Somente_processos_da_interface_do_Windows_sao_alcancados()
    {
        Assert.Equal(new[] { "SearchApp.exe", "SearchHost.exe", "ShellExperienceHost.exe", "ShellHost.exe", "StartMenuExperienceHost.exe", "explorer.exe" }, GlassCatalog.Processes.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Cada_componente_tem_exatamente_um_modulo() => Assert.All(All, p => Assert.Single(GlassCatalog.Modules, m => m.Parts.Contains(p)));

    [Theory]
    [InlineData(GlassLevel.Light, true, "mica")]
    [InlineData(GlassLevel.Light, false, "mica")]
    [InlineData(GlassLevel.Balanced, true, "acrylic")]
    [InlineData(GlassLevel.Balanced, false, "micaAlt")]
    [InlineData(GlassLevel.Intense, true, "acrylicblur")]
    [InlineData(GlassLevel.Intense, false, "acrylic")] // O desfoque escuro é ilegível com texto preto.
    public void O_material_do_explorador_acompanha_nivel_e_tema(GlassLevel level, bool dark, string expected)
    {
        var plan = Assert.Single(GlassPlan.Build(level, [GlassPart.Explorer], dark));
        Assert.Equal(expected, Assert.Single(plan.Settings, s => s.Name == "backgroundTranslucentEffect").Value);
        Assert.DoesNotContain(plan.Settings, s => s.Name.StartsWith("styleConstants", StringComparison.Ordinal));
    }

    [Fact]
    public void Niveis_mais_fortes_sao_mais_transparentes()
    {
        var levels = Enum.GetValues<GlassLevel>().Select(GlassPlan.Strength).ToList();
        Assert.True(levels[0].Tint > levels[1].Tint && levels[1].Tint > levels[2].Tint);
        Assert.True(levels[0].Blur < levels[1].Blur && levels[1].Blur < levels[2].Blur);
        var tint = GlassPlan.Build(GlassLevel.Light, [GlassPart.Taskbar], true).Single().Settings.Single(s => s.Name == "styleConstants[0]").Value;
        Assert.Contains("TintOpacity=\"0.75\"", tint, StringComparison.Ordinal); // Ponto decimal, qualquer que seja o idioma.
    }

    [Theory]
    [InlineData(GlassLevel.Light, 4.5)]
    [InlineData(GlassLevel.Balanced, 4.5)]
    [InlineData(GlassLevel.Intense, 3)]
    public void O_texto_continua_legivel_sobre_uma_janela_toda_branca_ou_toda_preta(GlassLevel level, double minimum)
    {
        static double Luminance(double value) => value / 255 <= 0.04045 ? value / 255 / 12.92 : Math.Pow(((value / 255) + 0.055) / 1.055, 2.4);
        var tint = GlassPlan.Strength(level).Tint;
        var dark = (0x1F * tint) + (255 * (1 - tint)); // Texto branco, SystemChromeMediumColor escuro, janela branca atrás.
        var light = 0xE6 * tint; // Texto preto, SystemChromeMediumColor claro, janela preta atrás.
        Assert.True(1.05 / (Luminance(dark) + 0.05) >= minimum);
        Assert.True((Luminance(light) + 0.05) / 0.05 >= minimum);
    }

    [Fact]
    public void Notificacoes_e_configuracoes_rapidas_sao_independentes_no_mesmo_modulo()
    {
        static string Targets(params GlassPart[] parts) => string.Join('|', GlassPlan.Build(GlassLevel.Light, parts, true).Single().Settings.Where(s => s.Name.EndsWith(".target", StringComparison.Ordinal)).Select(s => s.Value));
        Assert.Contains("NotificationCenterGrid", Targets(GlassPart.Notifications), StringComparison.Ordinal);
        Assert.DoesNotContain("ControlCenterRegion", Targets(GlassPart.Notifications), StringComparison.Ordinal);
        Assert.Contains("ControlCenterRegion", Targets(GlassPart.QuickSettings), StringComparison.Ordinal);
        Assert.DoesNotContain("NotificationCenterGrid", Targets(GlassPart.QuickSettings), StringComparison.Ordinal);
        Assert.Contains("NotificationCenterGrid", Targets(GlassPart.QuickSettings, GlassPart.Notifications), StringComparison.Ordinal);
    }

    [Fact]
    public void Os_estilos_so_mudam_fundos_e_sao_numerados_em_sequencia()
    {
        foreach (var plan in GlassPlan.Build(GlassLevel.Intense, All, true).Where(p => p.Module != GlassCatalog.Menus))
        {
            var styles = plan.Settings.Where(s => s.Name.EndsWith(".styles[0]", StringComparison.Ordinal)).ToList();
            Assert.Equal(Enumerable.Range(0, styles.Count).Select(i => $"controlStyles[{i}].styles[0]"), styles.Select(s => s.Name));
            Assert.All(styles, s => Assert.Matches("^(Background|Fill|Visibility)(:)?=", s.Value));
            Assert.Equal("", plan.Settings.Single(s => s.Name == "theme").Value);
        }
    }

    [Fact]
    public void O_pedido_administrativo_vai_e_volta_e_recusa_o_que_nao_conhece()
    {
        var tokens = GlassPlan.ToTokens(GlassLevel.Balanced, [GlassPart.Taskbar, GlassPart.Explorer], dark: false);
        Assert.Equal(["Balanced", "light", "Explorer", "Taskbar"], tokens);
        Assert.Equal(["windows-11-file-explorer-styler", "windows-11-taskbar-styler"], GlassPlan.FromTokens(tokens)!.Select(p => p.Module.Id));
        foreach (var invalid in new[] { "", "Balanced", "Balanced,light", "balanced,light,Taskbar", "1,light,Taskbar", "Balanced,azul,Taskbar", "Balanced,light,cs2.exe", "Balanced,light,0", @"Balanced,light,..\x", "Balanced,light,Taskbar,Taskbar" })
            Assert.Null(GlassPlan.FromTokens(invalid.Split(',')));
    }

    [Theory]
    [InlineData("1.7.2", false)]
    [InlineData("1.7.3", true)]
    [InlineData("1.8", true)]
    [InlineData("2.0.0", false)]
    public void Versoes_conhecidas_do_Windhawk(string version, bool supported) => Assert.Equal(supported, GlassCatalog.Supports(Version.Parse(version)));

    [Fact]
    public void Ini_preserva_valores_com_aspas_sinais_de_igual_e_espacos()
    {
        var values = new Dictionary<string, string> { ["styleConstants[0]"] = "T9Glass=<WindhawkBlur TintColor=\"{ThemeResource X}\"/>", ["vazio"] = "", ["aspas"] = "\"a\"", ["pontas"] = " a " };
        var text = new IniDocument().Add("Mod", [new("Disabled", "1")]).Add("Settings", values).ToString();
        var read = IniDocument.Parse(text);
        Assert.All(values, v => Assert.Equal(v.Value, read.Get("settings", v.Key)));
        Assert.Equal("1", read.Get("Mod", "disabled"));
        Assert.Null(read.Get("Mod", "vazio"));
        Assert.Throws<ArgumentException>(() => new IniDocument().Add("Mod", [new("a", "1\r\n[Outra]")]));
        Assert.Throws<ArgumentException>(() => new IniDocument().Add("Mod", [new("a=b", "1")]));
    }

    [Fact]
    public void Situacao_do_motor_e_lida_dos_arquivos_dele()
    {
        var report = GlassModuleReport.Parse("4120_133_5678_windows-11-taskbar-styler", "explorer.exe|Loaded")!;
        Assert.Equal((4120, 5678, "windows-11-taskbar-styler", "explorer.exe", true), (report.Engine, report.Process, report.ModuleId, report.ProcessName, report.IsLoaded));
        Assert.Null(GlassModuleReport.Parse("qualquer", "explorer.exe|Loaded"));
        Assert.Null(GlassModuleReport.Parse("4120_133_5678_x", ""));
    }

    [Fact]
    public void Aplicado_exige_confirmacao_do_motor()
    {
        HashSet<string> running = ["explorer.exe", "ShellExperienceHost.exe"];
        GlassModuleReport Of(GlassModule m, string status) => new(1, 2, m.Id, m.Processes[0], status);
        Assert.Equal(GlassPartStatus.Applied, GlassStatus.Of(GlassCatalog.Taskbar, [Of(GlassCatalog.Taskbar, "Loaded")], running));
        Assert.Equal(GlassPartStatus.Failed, GlassStatus.Of(GlassCatalog.Taskbar, [Of(GlassCatalog.Taskbar, "Pending...")], running));
        Assert.Equal(GlassPartStatus.Failed, GlassStatus.Of(GlassCatalog.Taskbar, [Of(GlassCatalog.Explorer, "Loaded")], running));
        Assert.Equal(GlassPartStatus.WhenOpened, GlassStatus.Of(GlassCatalog.Notifications, [], running)); // Suspenso pelo Windows até abrir.
        Assert.Equal(GlassPartStatus.Failed, GlassStatus.Of(GlassCatalog.Notifications, [Of(GlassCatalog.Notifications, "Unloaded")], running));
    }

    [Fact]
    public void Falha_vale_para_a_versao_do_Windows_em_que_aconteceu()
    {
        var state = new GlassState().ForBuild("26200.1").Block(["a"]).Block(["a", "b"]);
        Assert.Equal(["a", "b"], state.Blocked);
        Assert.Equal(["a", "b"], state.ForBuild("26200.1").Blocked);
        Assert.Empty(state.ForBuild("26200.2").Blocked);
    }

    [Fact]
    public void Estado_sobrevive_e_arquivo_corrompido_nao_derruba()
    {
        using var sandbox = new Sandbox();
        var store = new GlassStateStore(Path.Combine(sandbox.Root, "Glass"));
        store.Update(s => s with { Host = GlassHostKind.Own, Created = ["a"], OriginalTransparency = 0, Changing = true });
        var read = new GlassStateStore(Path.Combine(sandbox.Root, "Glass")).Load();
        Assert.True(read is { Host: GlassHostKind.Own, OriginalTransparency: 0, Changing: true, Active: false });
        Assert.Equal(["a"], read.Created);
        File.WriteAllText(store.FilePath, "{ metade");
        Assert.Equal(GlassHostKind.None, store.Load().Host);
    }

    [Fact]
    public void Travamento_do_explorador()
    {
        const int crash = unchecked((int)0xC0000005);
        var rule = new ExplorerCrashRule();
        rule.Applied(Start);
        Assert.False(rule.Exited(0, Start.AddSeconds(5))); // Encerrado normalmente.
        Assert.False(rule.Exited(1, Start.AddSeconds(6))); // Reiniciado pelo Gerenciador de Tarefas.
        Assert.True(rule.Exited(crash, Start.AddSeconds(30)));
        rule.Applied(Start);
        Assert.False(rule.Exited(crash, Start.AddHours(1))); // Um travamento isolado, bem depois, não é atribuído ao efeito.
        Assert.False(rule.Exited(crash, Start.AddHours(2)));
        Assert.True(rule.Exited(crash, Start.AddHours(2).AddMinutes(5)));
    }

    [Fact]
    public void Suspensao_espera_o_jogo_se_firmar_e_nao_oscila()
    {
        var rule = new GameSuspension(TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(15));
        Assert.Null(rule.Observe(false, Start));
        Assert.Equal(TimeSpan.FromSeconds(3), rule.Observe(true, Start));
        Assert.Null(rule.Observe(false, Start.AddSeconds(2))); // Uma janela que abriu e fechou.
        Assert.Equal(TimeSpan.FromSeconds(3), rule.Observe(true, Start.AddSeconds(4)));
        Assert.Equal(TimeSpan.Zero, rule.Observe(true, Start.AddSeconds(7)));
        Assert.True(rule.IsSuspended);
        Assert.Equal(TimeSpan.FromSeconds(15), rule.Observe(false, Start.AddSeconds(60)));
        Assert.Null(rule.Observe(true, Start.AddSeconds(65))); // Mudou de mapa: o processo trocou e voltou.
        Assert.Equal(TimeSpan.FromSeconds(15), rule.Observe(false, Start.AddSeconds(70)));
        Assert.Equal(TimeSpan.Zero, rule.Observe(false, Start.AddSeconds(85)));
        Assert.False(rule.IsSuspended);
    }
}
