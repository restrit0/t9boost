using System.Globalization;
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
    public void Preferencias_de_um_recurso_retirado_nao_impedem_a_leitura_das_outras()
    {
        using var sandbox = new Sandbox();
        var database = new Database(Path.Combine(sandbox.Root, "t.db"));
        new SettingsStore(database).Update(s => s);
        database.Execute("UPDATE settings SET value='{\"Experience\":{\"Enabled\":true,\"Profile\":\"Lite\"},\"Glass\":{\"Enabled\":true}}' WHERE key='app'");
        Assert.True(new SettingsStore(database).Current.Glass.Enabled);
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
        Assert.Equal(GlassCatalog.Modules.Count * 2, GlassCatalog.Modules.SelectMany(m => new[] { m.Sha256X64, m.Sha256Arm64 }).Distinct().Count());
        Assert.False(GlassModule.IsOurs("windows-11-taskbar-styler_1.11.2_123456.dll"));
        Assert.False(GlassModule.IsOurs(null));
    }

    [Fact]
    public void Somente_processos_da_interface_do_Windows_sao_alcancados()
    {
        Assert.Equal(new[] { "SearchApp.exe", "SearchHost.exe", "ShellExperienceHost.exe", "ShellHost.exe", "StartMenuExperienceHost.exe", "explorer.exe" }, GlassCatalog.Processes.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Cada_componente_tem_um_modulo_de_aparencia_e_so_a_barra_tem_o_de_altura()
    {
        Assert.All(All, p => Assert.Single(GlassCatalog.Modules, m => !GlassCatalog.IsOptional(m) && m.Parts.Contains(p)));
        Assert.Equal([GlassPart.Taskbar], GlassCatalog.TaskbarSize.Parts);
        Assert.Equal(GlassCatalog.Taskbar, GlassCatalog.For(GlassPart.Taskbar));
    }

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

    [Theory]
    [InlineData(GlassLevel.Light, false)]
    [InlineData(GlassLevel.Balanced, true)]
    [InlineData(GlassLevel.Intense, false)]
    public void Junto_com_a_barra_o_explorador_fica_transparente_em_qualquer_nivel(GlassLevel level, bool dark)
    {
        string Material(params GlassPart[] parts) => GlassPlan.Build(level, parts, dark, new()).Single(p => p.Module == GlassCatalog.Explorer).Settings.Single(s => s.Name == "backgroundTranslucentEffect").Value;
        Assert.Equal("acrylicblur", Material(GlassPart.Explorer, GlassPart.Taskbar));
    }

    [Theory]
    [InlineData(TaskbarMode.Glass, 45, 15, true, 0x731F1F1Fu)]
    [InlineData(TaskbarMode.Dock, 45, 0, true, 0x731F1F1Fu)]
    [InlineData(TaskbarMode.Dock, 100, 15, false, 0xFFE6E6E6u)]
    [InlineData(TaskbarMode.Dock, 0, 15, true, 0x011F1F1Fu)] // Com alfa zero, o Windows ignoraria o desfoque.
    [InlineData(TaskbarMode.DarkDock, 60, 0, true, 0x99100C0Bu)]
    [InlineData(TaskbarMode.DarkDock, 60, 0, false, 0x99E6E6E6u)] // No tema claro, o texto das pastas é preto.
    public void As_pastas_recebem_a_opacidade_o_desfoque_e_a_cor_da_barra(TaskbarMode mode, int opacity, int blur, bool dark, uint color)
    {
        var fill = FolderFill.For(new() { Dock = new DockSettings().Preset(mode, GlassLevel.Light) with { Opacity = opacity, Blur = blur } }, dark)!.Value;
        Assert.Equal((opacity, blur > 0, color), (fill.Opacity, fill.Blur, fill.Color));
    }

    [Theory]
    [InlineData(TaskbarMode.Transparent)]
    [InlineData(TaskbarMode.IconsOnly)]
    public void Modos_sem_fundo_deixam_as_pastas_sem_fundo(TaskbarMode mode)
    {
        var fill = FolderFill.For(new() { Dock = new DockSettings().Preset(mode, GlassLevel.Balanced) }, true)!.Value;
        Assert.Equal((0, false, 0u), (fill.Opacity, fill.Blur, fill.Color >> 24));
    }

    [Fact]
    public void As_pastas_so_acompanham_com_as_duas_partes_ligadas()
    {
        Assert.Null(FolderFill.For(new() { Parts = [GlassPart.Taskbar, GlassPart.StartMenu] }, true));
        Assert.Null(FolderFill.For(new() { Parts = [GlassPart.Explorer] }, true)); // Barra original do Windows.
    }

    [Theory]
    [InlineData(TaskbarMode.Glass, 45, 15, true, 0x1F, 45, 15, false)] // De ponta a ponta, a barra não tem borda.
    [InlineData(TaskbarMode.Dock, 30, 0, true, 0x1F, 30, 0, true)]
    [InlineData(TaskbarMode.Dock, 70, 40, false, 0xE6, 70, 40, true)]
    [InlineData(TaskbarMode.DarkDock, 88, 0, true, 0x0B, 88, 0, false)]
    [InlineData(TaskbarMode.DarkDock, 88, 0, false, 0x0B, 88, 0, false)] // Escuro também no tema claro, como a barra.
    [InlineData(TaskbarMode.Glass, 0, 0, true, 0x1F, 0, 0, false)]
    public void O_painel_recebe_a_cor_a_opacidade_e_o_desfoque_da_barra(TaskbarMode mode, int opacity, int blur, bool dark, int red, int expected, int amount, bool edge)
    {
        var fill = PanelFill.For(Bar(mode, opacity, blur), dark)!.Value;
        Assert.Equal((red, expected, amount, edge), (fill.Red, fill.Opacity, fill.Blur, fill.HasEdge));
        Assert.Equal(red < 128, fill.IsDark);
    }

    [Theory]
    [InlineData(TaskbarMode.Transparent)]
    [InlineData(TaskbarMode.IconsOnly)]
    public void Modos_sem_fundo_deixam_o_painel_sem_fundo(TaskbarMode mode)
    {
        var fill = PanelFill.For(new() { Enabled = true, Dock = new DockSettings().Preset(mode, GlassLevel.Balanced) }, true)!.Value;
        Assert.Equal((0, 0, false), (fill.Opacity, fill.Blur, fill.HasEdge));
    }

    [Theory]
    [InlineData(TaskbarMode.Glass, 0)]
    [InlineData(TaskbarMode.Glass, 20)]
    [InlineData(TaskbarMode.Glass, 45)]
    [InlineData(TaskbarMode.DarkDock, 10)]
    [InlineData(TaskbarMode.Transparent, 0)]
    public void O_painel_aparece_sobre_preto_liso_e_sobre_branco_liso(TaskbarMode mode, int opacity)
    {
        var argb = PanelFill.For(Bar(mode, opacity, 15), true)!.Value.Argb;
        double alpha = (argb >> 24) / 255.0, tone = argb & 255;
        Assert.True(alpha * tone >= 10); // Sobre preto.
        Assert.True(255 - ((alpha * tone) + ((1 - alpha) * 255)) >= 10); // Sobre branco.
    }

    [Fact]
    public void Com_opacidade_inteira_a_cor_do_painel_e_a_da_barra() => Assert.Equal(0xFF1F1F1Fu, PanelFill.For(Bar(TaskbarMode.Glass, 100, 15), true)!.Value.Argb);

    [Fact]
    public void O_painel_fica_original_sem_o_Windows_Glass_ou_com_a_barra_original()
    {
        Assert.Null(PanelFill.For(Bar(TaskbarMode.Glass, 45, 15) with { Enabled = false }, true));
        Assert.Null(PanelFill.For(Bar(TaskbarMode.Glass, 45, 15) with { Parts = [GlassPart.Explorer] }, true));
    }

    [Fact]
    public void O_formato_da_barra_nao_muda_o_painel()
    {
        var bar = Bar(TaskbarMode.Dock, 45, 15);
        Assert.Equal(PanelFill.For(bar, true), PanelFill.For(bar with { Dock = bar.Dock with { Height = 60, Radius = 4, IconSize = 40, Bottom = 20 } }, true));
    }

    [Fact]
    public void Sem_o_desfoque_pedido_o_painel_nunca_fica_so_com_as_letras()
    {
        var bar = Bar(TaskbarMode.Glass, 45, 15);
        Assert.Equal((60, 0), Read(PanelFill.For(bar, true, suspended: true)));
        Assert.Equal((60, 0), Read(PanelFill.For(Bar(TaskbarMode.Glass, 0, 15), true, suspended: true)));
        Assert.Equal((80, 0), Read(PanelFill.For(Bar(TaskbarMode.Glass, 80, 15), true, suspended: true)));
        Assert.Equal((0, 0), Read(PanelFill.For(Bar(TaskbarMode.Glass, 0, 0), true, suspended: true))); // Escolheu ficar sem desfoque.
        Assert.Equal((100, 0), Read(PanelFill.For(bar, true, transparency: false)));
        Assert.Equal((45, 0), Read(PanelFill.For(Bar(TaskbarMode.Glass, 45, 0), true, transparency: false))); // Só opacidade não depende do Windows.

        static (int, int) Read(PanelFill? fill) => (fill!.Value.Opacity, fill.Value.Blur);
    }

    [Fact]
    public void Cada_intensidade_chega_ao_painel()
    {
        var fills = Enum.GetValues<GlassLevel>().Select(l => PanelFill.For(new() { Enabled = true, Level = l, Dock = GlassPlan.WithStrength(new(), l) }, true)!.Value).ToList();
        Assert.Equal(fills.OrderByDescending(f => f.Opacity), fills);
        Assert.Equal(fills.OrderBy(f => f.Blur), fills);
        Assert.Equal(3, fills.Distinct().Count());
    }

    private static GlassSettings Bar(TaskbarMode mode, int opacity, int blur) => new() { Enabled = true, Dock = new DockSettings().Preset(mode, GlassLevel.Light) with { Opacity = opacity, Blur = blur } };

    [Fact]
    public void Niveis_mais_fortes_sao_mais_transparentes()
    {
        var levels = Enum.GetValues<GlassLevel>().Select(GlassPlan.Strength).ToList();
        Assert.True(levels[0].Tint > levels[1].Tint && levels[1].Tint > levels[2].Tint);
        Assert.True(levels[0].Blur < levels[1].Blur && levels[1].Blur < levels[2].Blur);
        var tint = GlassPlan.Build(GlassLevel.Light, [GlassPart.Taskbar], true).First().Settings.Single(s => s.Name == "styleConstants[0]").Value;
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
        foreach (var plan in GlassPlan.Build(GlassLevel.Intense, All, true).Where(p => p.Module != GlassCatalog.Menus && !GlassCatalog.IsOptional(p.Module)))
        {
            var styles = plan.Settings.Where(s => s.Name.EndsWith(".styles[0]", StringComparison.Ordinal)).ToList();
            Assert.Equal(Enumerable.Range(0, styles.Count).Select(i => $"controlStyles[{i}].styles[0]"), styles.Select(s => s.Name));
            Assert.All(styles, s => Assert.Matches("^((Background|Fill|Visibility)(:)?=|Opacity=0$)", s.Value));
            Assert.Equal("", plan.Settings.Single(s => s.Name == "theme").Value);
        }
    }

    [Fact]
    public void O_pedido_administrativo_vai_e_volta_e_recusa_o_que_nao_conhece()
    {
        var tokens = GlassPlan.ToTokens(GlassLevel.Balanced, [GlassPart.Taskbar, GlassPart.Explorer], dark: false);
        Assert.Equal(["Balanced", "light", "Explorer", "Taskbar"], tokens);
        Assert.Equal(["windows-11-file-explorer-styler", "windows-11-taskbar-styler", "taskbar-icon-pop-up-animation"], GlassPlan.FromTokens(tokens)!.Select(p => p.Module.Id));
        foreach (var invalid in new[] { "", "Balanced", "Balanced,light", "balanced,light,Taskbar", "1,light,Taskbar", "Balanced,azul,Taskbar", "Balanced,light,cs2.exe", "Balanced,light,0", @"Balanced,light,..\x", "Balanced,light,Taskbar,Taskbar" })
            Assert.Null(GlassPlan.FromTokens(invalid.Split(',')));
    }

    [Fact]
    public void A_barra_flutuante_vai_e_volta_no_pedido_e_recusa_valores_fora_dos_limites()
    {
        var dock = new DockSettings { Height = 60, IconSize = 32, Spacing = 20, Opacity = 30, Blur = 25, Radius = 24, Bottom = 12, TrayGap = 16, Side = 10, Padding = 6, Zoom = 50, Hidden = TaskbarItems.Search | TaskbarItems.Widgets, Tray = TrayPlacement.Beside };
        var tokens = GlassPlan.ToTokens(GlassLevel.Light, [GlassPart.Taskbar], dark: true, dock);
        Assert.Equal(["Light", "dark", "Taskbar", "dock-Dock-Beside-1-5-60-32-20-30-25-24-12-16-10-6-50"], tokens);
        Assert.Equal(dock, DockSettings.FromToken(tokens[^1]));
        Assert.Equal([GlassCatalog.Taskbar, GlassCatalog.TaskbarSize, GlassCatalog.TaskbarZoom], GlassPlan.FromTokens(tokens)!.Select(p => p.Module));
        Assert.Equal([GlassCatalog.Taskbar, GlassCatalog.TaskbarZoom], GlassPlan.FromTokens([.. tokens, "original-height"])!.Select(p => p.Module));
        Assert.Equal([GlassCatalog.Taskbar, GlassCatalog.TaskbarZoom], GlassPlan.FromTokens(tokens, resized: false)!.Select(p => p.Module));
        var full = dock with { Mode = TaskbarMode.Transparent, Enabled = false };
        Assert.Equal(full, DockSettings.FromToken(GlassPlan.ToTokens(GlassLevel.Light, [GlassPart.Taskbar], true, full)[^1]));
        Assert.Equal([GlassCatalog.Taskbar, GlassCatalog.TaskbarZoom], GlassPlan.Build(GlassLevel.Light, [GlassPart.Taskbar], true, full).Select(p => p.Module));
        Assert.Equal(["Light", "dark", "Explorer"], GlassPlan.ToTokens(GlassLevel.Light, [GlassPart.Explorer], true, dock));
        foreach (var invalid in new[]
        {
            "dock-Beside-60-32-20-30-25-24-12-16", "dock-Dock-Beside-1-5-600-32-20-30-25-24-12-16-10-6-50", "dock-0-Beside-1-5-60-32-20-30-25-24-12-16-10-6-50", "dock-Dock-Beside-1-5-60-32-20-30-25-24-12-16-10-6-+50", "dock-Dock-Beside-1-5-60-32-20-30-25-24-12-16-10-6", "dock-Dock-Beside-1-5-60-32-20-30-25-24-12-16-10-6-90",
            "dock-Dock-Beside-1-5-60-32-20-30-25-24-12-16-10-6-50-1", "dock-Dock-Beside-2-5-60-32-20-30-25-24-12-16-10-6-50", "dock-Dock-Beside-0-5-60-32-20-30-25-24-12-16-10-6-50", "dock-Dock-Beside-1-16-60-32-20-30-25-24-12-16-10-6-50",
            "dock-Dock-Beside-1-5-40-40-20-30-25-20-12-16-10-6-50", "dock-Dock-Beside-1-05-60-32-20-30-25-24-12-16-10-6-50",
        })
            Assert.Null(GlassPlan.FromTokens(["Light", "dark", "Taskbar", invalid]));
        Assert.Null(GlassPlan.FromTokens(["Light", "dark", "Explorer", tokens[^1]]));
        Assert.Null(GlassPlan.FromTokens(["Light", "dark", "Taskbar", "original-height"]));
        Assert.Null(GlassPlan.FromTokens(["Light", "dark", "original-height"]));
    }

    [Fact]
    public void A_barra_flutuante_ajusta_altura_icones_e_forma()
    {
        var dock = new DockSettings { Height = 56, IconSize = 30, Spacing = 16, Bottom = 10, Radius = 20, Opacity = 35, Blur = 22, Zoom = 30 };
        var plans = GlassPlan.Build(GlassLevel.Light, [GlassPart.Taskbar], true, dock);
        string Size(string name) => plans.Single(p => p.Module == GlassCatalog.TaskbarSize).Settings.Single(s => s.Name == name).Value;
        Assert.Equal(("70", "30", "46"), (Size("TaskbarHeight"), Size("IconSize"), Size("TaskbarButtonWidth")));
        var shape = plans.Single(p => p.Module == GlassCatalog.Taskbar).Settings;
        Assert.Contains(shape, s => s.Value.Contains("BlurAmount=\"22\"", StringComparison.Ordinal) && s.Value.Contains("TintOpacity=\"0.35\"", StringComparison.Ordinal));
        Assert.Contains(shape, s => s.Value == "CornerRadius=20");
        Assert.Contains(shape, s => s is { Name: "clickThroughTaskbar", Value: "1" });
        var targets = shape.Where(s => s.Name.EndsWith(".target", StringComparison.Ordinal)).ToList();
        Assert.Equal(Enumerable.Range(0, targets.Count).Select(i => $"controlStyles[{i}].target"), targets.Select(t => t.Name));
        // De início só saem os fundos originais, substituídos pelo novo, e o botão de widgets do Windows, que abriria um vão na barra.
        Assert.Equal(["Rectangle#BackgroundFill", "Rectangle#BackgroundStroke", "Taskbar.AugmentedEntryPointButton#AugmentedEntryPointButton"], targets.Where(t => shape.Any(s => s.Name == t.Name.Replace(".target", ".styles[0]", StringComparison.Ordinal) && s.Value == "Visibility=Collapsed")).Select(t => t.Value.Split(" > ")[^1]).Order(StringComparer.Ordinal));
        // Sem o módulo de altura, cabe nos 48 pixels normais do Windows.
        var original = GlassPlan.Build(GlassLevel.Light, [GlassPart.Taskbar], true, dock, resized: false).First().Settings;
        Assert.Contains(original, s => s.Value == "CornerRadius=20");
        Assert.DoesNotContain(GlassPlan.Build(GlassLevel.Light, [GlassPart.Taskbar], true, dock with { Mode = TaskbarMode.Glass, Enabled = false }).First().Settings, s => s.Name == "clickThroughTaskbar");
    }

    [Theory]
    [InlineData(28, 18, 40, 140)]
    [InlineData(28, 18, 80, 177)] // Daí em diante o ícone cobriria o vizinho.
    [InlineData(40, 8, 80, 124)]
    [InlineData(28, 18, 0, 0)]
    public void O_zoom_salta_da_barra_sem_ocupar_tela_nem_cobrir_o_vizinho(int icon, int spacing, int zoom, int scale)
    {
        var dock = new DockSettings { IconSize = icon, Spacing = spacing, Zoom = zoom };
        var plans = GlassPlan.Build(GlassLevel.Light, [GlassPart.Taskbar], true, dock);
        Assert.Equal("64", plans.Single(p => p.Module == GlassCatalog.TaskbarSize).Settings.Single(s => s.Name == "TaskbarHeight").Value);
        var module = plans.SingleOrDefault(p => p.Module == GlassCatalog.TaskbarZoom);
        Assert.Equal(zoom > 0, module is not null); // Desligado, o módulo nem é carregado.
        if (module is null) return;
        Assert.Equal(scale.ToString(CultureInfo.InvariantCulture), module.Settings.Single(s => s.Name == "maxScale").Value);
        Assert.Equal("1", module.Settings.Single(s => s.Name == "hdAppIcons").Value);
        Assert.Equal("0", module.Settings.Single(s => s.Name == "animateTray").Value);
        Assert.True(((icon * scale / 100.0) + (icon * (1 + (0.65 * (scale - 100) / 100.0)))) / 2 <= icon + spacing);
        // Na barra inteira do Windows há espaço de sobra entre os botões: vale o que o usuário pediu.
        var original = int.Parse(GlassPlan.Build(GlassLevel.Light, [GlassPart.Taskbar], true, dock, resized: false).Single(p => p.Module == GlassCatalog.TaskbarZoom).Settings.Single(s => s.Name == "maxScale").Value, CultureInfo.InvariantCulture);
        Assert.Equal(100 + zoom, original);
    }

    private static List<GlassSetting> Bar(DockSettings dock) => [.. GlassPlan.Build(GlassLevel.Balanced, [GlassPart.Taskbar], true, dock).First().Settings];

    [Theory]
    [InlineData(TaskbarMode.Dock, true, true)]
    [InlineData(TaskbarMode.DarkDock, true, true)]
    [InlineData(TaskbarMode.IconsOnly, true, false)]
    [InlineData(TaskbarMode.Transparent, false, false)]
    [InlineData(TaskbarMode.Glass, false, true)]
    public void Cada_modo_da_barra_define_forma_e_fundo(TaskbarMode mode, bool floating, bool background)
    {
        var dock = new DockSettings().Preset(mode, GlassLevel.Balanced);
        Assert.Equal(dock, dock.Normalize());
        Assert.Equal((mode, floating, background), (dock.Mode, dock.Enabled, dock.HasBackground));
        var bar = Bar(dock);
        Assert.Equal(background, !bar.Single(s => s.Value.StartsWith("T9Dock=", StringComparison.Ordinal)).Value.Contains("Transparent", StringComparison.Ordinal));
        Assert.Equal(floating, bar.Any(s => s.Name == "clickThroughTaskbar"));
        // Miniaturas e excedentes continuam legíveis mesmo sem fundo na barra, e nada muda a opacidade dos ícones.
        Assert.DoesNotContain("Transparent", bar.Single(s => s.Value.StartsWith("T9Flyout=", StringComparison.Ordinal)).Value, StringComparison.Ordinal);
        // O quadro cinza atrás dos ícones some em todos os modos; o traço que mostra os programas abertos fica.
        var hidden = Assert.Single(bar, s => s.Value.StartsWith("Opacity=", StringComparison.Ordinal));
        Assert.Equal("Opacity=0", hidden.Value);
        Assert.All(bar.Single(s => s.Name == hidden.Name.Replace("styles[0]", "target", StringComparison.Ordinal)).Value.Split(", "), t => Assert.EndsWith("> Border#BackgroundElement", t, StringComparison.Ordinal));
        Assert.DoesNotContain(bar, s => s.Value.Contains("RunningIndicator", StringComparison.Ordinal));
        Assert.Equal(mode == TaskbarMode.DarkDock, bar.Any(s => s.Value == "RequestedTheme=2"));
    }

    [Fact]
    public void Transparencia_total_combina_com_a_barra_centralizada()
    {
        var dock = new DockSettings().Preset(TaskbarMode.Transparent, GlassLevel.Balanced) with { Enabled = true, Hidden = TaskbarItems.Search };
        Assert.Equal(dock, dock.Normalize());
        var bar = Bar(dock);
        Assert.Contains(bar, s => s.Value == "T9Dock=<SolidColorBrush Color=\"Transparent\"/>");
        Assert.Contains(bar, s => s.Name == "clickThroughTaskbar");
        Assert.Contains(bar, s => s.Value == "Taskbar.SearchBoxButton");
        Assert.Contains(bar, s => s.Value.EndsWith("SearchUx.SearchUI.SearchButtonControl", StringComparison.Ordinal));
        Assert.DoesNotContain(bar, s => s.Value.Contains("TaskViewButton", StringComparison.Ordinal));
        // Só ícones esconde os botões; sair dele os traz de volta. Uma escolha própria é mantida nos outros modos.
        var icons = dock.Preset(TaskbarMode.IconsOnly, GlassLevel.Balanced);
        Assert.Equal(TaskbarItems.All, icons.Hidden);
        Assert.Equal(TaskbarItems.Widgets, icons.Preset(TaskbarMode.Dock, GlassLevel.Balanced).Hidden);
        Assert.Equal(TaskbarItems.None, icons.Preset(TaskbarMode.Glass, GlassLevel.Balanced).Hidden);
        Assert.Equal(TaskbarItems.Search, dock.Preset(TaskbarMode.DarkDock, GlassLevel.Balanced).Hidden);
        // Preferência gravada antes dos modos: barra inteira.
        Assert.Equal(TaskbarMode.Glass, new DockSettings { Enabled = false }.Normalize().Mode);
    }

    [Fact]
    public void Expressoes_da_barra_flutuante_tem_chaves_e_parenteses_fechados()
    {
        foreach (var tray in Enum.GetValues<TrayPlacement>())
            foreach (var resized in new[] { true, false })
                foreach (var value in GlassPlan.Build(GlassLevel.Light, [GlassPart.Taskbar], true, new DockSettings { Tray = tray, Hidden = TaskbarItems.All }, resized).First().Settings.Select(s => s.Value))
                {
                    Assert.Equal(value.Count(c => c == '('), value.Count(c => c == ')'));
                    Assert.Equal(value.Count(c => c == '{'), value.Count(c => c == '}'));
                    Assert.Equal(0, value.Count(c => c == '`') % 2);
                }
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
    public void Falha_passageira_nunca_desliga_a_barra_para_sempre()
    {
        var now = new DateTime(2026, 12, 28, 12, 0, 0, DateTimeKind.Utc);
        Assert.Null(new GlassState().RetryAt("41"));
        Assert.Equal(0, new GlassState().Block([], "41", now, false).Failures);
        Assert.Equal(DateTime.MinValue, new GlassState { Blocked = ["a"] }.RetryAt("41")); // Gravado por uma versão que não tentava de novo.

        var doubt = new GlassState().Block(["a"], "41", now, crashed: false);
        Assert.Equal(now.AddMinutes(5), doubt.RetryAt("41"));
        Assert.Equal(DateTime.MinValue, doubt.RetryAt("42"));
        Assert.Equal(now.AddDays(1), new GlassState().Block(["a"], "41", now, crashed: true).RetryAt("41"));

        var third = (doubt with { Blocked = [] }).Block(["a"], "41", now.AddMinutes(6), false).Block(["a"], "41", now.AddMinutes(12), false);
        Assert.Equal(3, third.Failures);
        Assert.Null(third.RetryAt("41"));
        Assert.Equal(DateTime.MinValue, third.RetryAt("42"));
        Assert.Equal(1, third.Block(["a"], "41", now.AddDays(8), false).Failures);
    }

    [Fact]
    public void Falha_vale_para_a_versao_do_Windows_em_que_aconteceu()
    {
        var state = new GlassState().ForBuild("26200.1").Block(["a"], "41", DateTime.UnixEpoch, false).Block(["a", "b"], "41", DateTime.UnixEpoch, false);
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

    [Fact]
    public void O_modulo_da_barra_que_vem_no_aplicativo_e_o_do_catalogo()
    {
        var module = GlassCatalog.TaskbarZoom;
        var folder = Path.Combine(Root(), "src", "T9Boost.Windows", "Glass", "Modulos");
        foreach (var arm in new[] { false, true })
            Assert.Equal(module.Sha256(arm), Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(Path.Combine(folder, arm ? "barra-arm64.dll" : "barra-64.dll")))));

        // Os arquivos das versões anteriores têm outro nome e são retirados, mesmo com o módulo ainda em uso.
        var before = GlassCatalog.Retired.Where(m => m.Id == module.Id).ToList();
        Assert.Equal(5, before.Append(module).Select(m => m.FileName).Distinct().Count());
        Assert.Same(module, GlassCatalog.Find(before[0].Id));
        Assert.Single(GlassCatalog.Modules, m => m.Build is not null);

        static string Root()
        {
            var folder = new DirectoryInfo(AppContext.BaseDirectory);
            while (!File.Exists(Path.Combine(folder!.FullName, "T9Boost.slnx"))) folder = folder.Parent;
            return folder.FullName;
        }
    }
}
