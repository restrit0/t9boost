using T9Boost.Core.Games;
using T9Boost.Core.Persistence;
using T9Boost.Core.Programs;
using T9Boost.Core.StartMenu;
using T9Boost.Core.Widgets;

namespace T9Boost.Core.Tests;

public sealed class StartMenuTests
{
    private static readonly StartApp[] Apps =
    [
        new("Chrome", "Google Chrome", @"C:\Program Files\Google\Chrome\Application\chrome.exe"), new("7z", "7-Zip File Manager", @"C:\Program Files\7-Zip\7zFM.exe"),
        new("calc!App", "Calculadora"), new("voz", "Acesso de voz"), new("area", "Área de trabalho remota", @"C:\Windows\System32\mstsc.exe"), new(StartCatalog.Explorer, "Explorador de Arquivos"),
        new("code", "Visual Studio Code", @"C:\Apps\Code.exe"), new("steam", "Steam", @"C:\Steam\steam.exe"), new("riot", "VALORANT", @"C:\Riot\RiotClientServices.exe"),
    ];

    private static bool Tap(WinKeyTap tap, params (int Key, bool Down)[] keys)
    {
        var opened = false;
        foreach (var (key, down) in keys) opened |= tap.OnKey(key, down, othersHeld: false);
        return opened;
    }

    [Fact]
    public void So_a_tecla_windows_sozinha_abre_o_menu()
    {
        Assert.True(Tap(new(), (0x5B, true), (0x5B, false)));
        Assert.True(Tap(new(), (0x5C, true), (0x5C, false)));
        Assert.True(Tap(new(), (0x5B, true), (0x5B, true), (0x5B, true), (0x5B, false))); // Segurar repete a tecla.
        Assert.False(Tap(new(), (0x5B, true), (0x45, true), (0x45, false), (0x5B, false))); // Win+E
        Assert.False(Tap(new(), (0x5B, true), (0x5C, true), (0x5C, false), (0x5B, false)));
        Assert.False(Tap(new(), (0x5B, false)));
        Assert.False(Tap(new(), (0x45, true), (0x45, false)));
    }

    [Fact]
    public void Um_atalho_com_ctrl_ou_com_o_mouse_nao_abre_o_menu()
    {
        var tap = new WinKeyTap();
        tap.OnKey(0x5B, true, othersHeld: true);
        Assert.False(tap.OnKey(0x5B, false, othersHeld: true));
        tap.OnKey(0x5B, true, false);
        Assert.True(tap.IsHeld);
        tap.Cancel();
        Assert.False(tap.OnKey(0x5B, false, false));
        tap.OnKey(0x5B, true, false);
        tap.Reset();
        Assert.False(tap.IsHeld || tap.OnKey(0x5B, false, false));
        Assert.True(Tap(tap, (0x5B, true), (0x5B, false))); // O toque seguinte volta a valer.
    }

    [Fact]
    public void A_lista_so_tem_aplicativos_em_ordem()
    {
        var clean = StartCatalog.Clean(
        [
            .. Apps, new("calc!App", "Calculadora"), new("http://site", "Site do programa"), new("m", "Manual", @"C:\x\manual.pdf"), new("u", "Desinstalar o Jogo", @"C:\x\unins000.exe"),
            new("u2", "Uninstall Tool", @"C:\x\u.exe"), new(@"{6D809377}\Jogo\leia.txt", "Leia-me"), new("", "Sem identificador"), new("vazio", " "),
        ]);
        Assert.Equal(["7-Zip File Manager", "Acesso de voz", "Área de trabalho remota", "Calculadora", "Explorador de Arquivos", "Google Chrome", "Steam", "VALORANT", "Visual Studio Code"], clean.Select(a => a.Name));
        Assert.Equal(["7", "A", "C", "E", "G", "S", "V"], StartCatalog.Group(clean).Select(g => g.Letter));
        Assert.Equal(2, StartCatalog.Group(clean)[1].Apps.Count);
    }

    [Theory]
    [InlineData("calc", "Calculadora")]
    [InlineData("AREA", "Área de trabalho remota")]
    [InlineData("chrome", "Google Chrome")]
    [InlineData("vsc", "Visual Studio Code")]
    [InlineData("mstsc", "Área de trabalho remota")]
    [InlineData("studio visual", "Visual Studio Code")]
    public void A_pesquisa_encontra_o_que_se_espera(string text, string name) => Assert.Equal(name, StartCatalog.Search(Apps, text)[0].Name);

    [Fact]
    public void A_pesquisa_sem_resultado_fica_vazia()
    {
        Assert.Empty(StartCatalog.Search(Apps, "xyz"));
        Assert.Empty(StartCatalog.Search(Apps, "  "));
        Assert.Equal("Som", StartCatalog.SearchPages("vol")[0].Name);
        Assert.Equal("Tela de fundo", StartCatalog.SearchPages("papel de")[0].Name);
        Assert.Empty(StartCatalog.SearchPages("s"));
        Assert.All(StartCatalog.Pages, p => Assert.StartsWith("ms-settings:", p.Address, StringComparison.Ordinal));
        Assert.All(StartCatalog.Pages, p => Assert.Equal(StartCatalog.Normalize(p.Words), p.Words));
    }

    [Fact]
    public void Os_fixados_do_windows_sao_trazidos_na_mesma_ordem()
    {
        const string json = """
            {"pinnedList":[{"desktopAppLink":"%APPDATA%\\Microsoft\\Windows\\Start Menu\\Programs\\Steam\\Steam.lnk"},{"packagedAppId":"calc!App"},{"desktopAppId":"Chrome"},
            {"desktopAppLink":"%ALLUSERSPROFILE%\\x\\Outro nome.lnk"},{"secondaryTile":{"tileId":"1"}},{"packagedAppId":"nao-existe!App"},{"packagedAppId":"calc!App"}]}
            """;
        var pins = StartCatalog.ParseLayout(json);
        Assert.Equal(6, pins.Count);
        var found = StartCatalog.Match(Apps, pins, link => link.Contains("Outro", StringComparison.Ordinal) ? (null, @"C:\apps\code.exe") : (null, null));
        Assert.Equal(["steam", "calc!App", "Chrome", "code"], found);
        Assert.Empty(StartCatalog.ParseLayout("não é json"));
        Assert.Empty(StartCatalog.ParseLayout("[]"));
        Assert.Empty(StartCatalog.ParseLayout("""{"pinnedList":3}"""));
    }

    [Fact]
    public void As_sugestoes_vem_so_do_que_foi_aberto()
    {
        var now = new DateTime(2026, 12, 27, 0, 0, 0, DateTimeKind.Utc);
        LaunchRecord[] launches = [new(@"C:\APPS\code.exe", now.AddHours(-1)), new("calc!App", now), new("steam", now.AddDays(-3)), new("steam", now.AddDays(-9)), new("desconhecido", now)];
        Assert.Equal(["calc!App", "code", "steam"], StartCatalog.Suggest(Apps, launches, [], 4).Select(a => a.Id));
        Assert.Equal(["code"], StartCatalog.Suggest(Apps, launches, ["CALC!app"], 1).Select(a => a.Id));
        Assert.Empty(StartCatalog.Suggest(Apps, [], [], 4));
        Assert.Equal(["riot", "calc!App", "code", "steam", StartCatalog.Explorer], StartCatalog.FirstPins(Apps, ["riot"], launches));
        Assert.Equal(["code", "7z"], StartCatalog.Pinned(Apps, ["code", "removido", "7Z", "code"]).Select(a => a.Id));
    }

    [Fact]
    public void O_mes_comeca_na_segunda_e_a_saudacao_segue_a_hora()
    {
        var month = StartCatalog.Month(2026, 12);
        Assert.Equal((35, 0, 1, 31), (month.Count, month[0], month[1], month[31]));
        Assert.Equal(1, StartCatalog.Month(2026, 6)[0]); // Começou em uma segunda-feira.
        Assert.Equal(["Boa noite", "Bom dia", "Boa tarde", "Boa noite"], new[] { 4, 5, 12, 20 }.Select(h => StartCatalog.Greeting(new(2026, 12, 27, h, 0, 0))));
    }

    [Theory]
    [InlineData("30°", "Parc ensolarado", WeatherSky.PartlyCloudy, true, "30°C", "Parc ensolarado")]
    [InlineData("30°", "Parc ensolarado", WeatherSky.PartlyCloudy, true, "Widgets", "Widgets", "30°C", "Parc ensolarado")]
    [InlineData("30°", "Parc ensolarado", WeatherSky.PartlyCloudy, true, "Widgets 30°C Parc ensolarado")]
    [InlineData("30°", "Parc ensolarado", WeatherSky.PartlyCloudy, true, "Widgets, Clima: 30 °C, Parc ensolarado")]
    [InlineData("72°", "Mostly cloudy", WeatherSky.Cloudy, null, "72°F Mostly cloudy")]
    [InlineData("-3°", "Neve fraca", WeatherSky.Snow, null, "-3°C\nNeve fraca")]
    [InlineData("22°", "Pancadas de chuva com trovoadas", WeatherSky.Storm, null, "22°C", "Pancadas de chuva com trovoadas")]
    [InlineData("22°", "Limpo", WeatherSky.Clear, null, "22°C Limpo")]
    [InlineData("22°", "Ventania", null, null, "22°C Ventania")]
    [InlineData("22°", "", null, null, "22°C")]
    public void A_previsao_da_barra_e_lida_como_o_windows_mostra(string temperature, string condition, WeatherSky? sky, bool? day, params string[] texts) =>
        Assert.Equal(new TaskbarWeather(temperature, condition, sky, day), TaskbarWeather.Parse(texts));

    [Theory]
    [InlineData("Widgets")]
    [InlineData("Máxima de 35°C amanhã")]
    [InlineData("Amanhã 35°C")]
    [InlineData("35°C amanhã")]
    [InlineData("Chuva em breve", "Widgets")]
    [InlineData("A temperatura vai chegar a 35°C")]
    [InlineData("Dólar 5,30 +1,2%")]
    [InlineData()]
    public void Um_aviso_da_barra_nao_vira_a_temperatura_de_agora(params string[] texts) => Assert.Null(TaskbarWeather.Parse(texts));

    [Fact]
    public void Os_jogos_abrem_pela_propria_loja()
    {
        var cs = new InstalledGame("Counter-Strike 2", "Steam", "730", @"C:\x", null);
        var epic = new InstalledGame("Rocket League", "Epic Games", "Sugar", @"C:\y", null);
        var games = StartGames.Build([cs, epic], [.. Apps, new("cs", "Counter-Strike 2")], g => g.App?.Id == "riot" ? DateTime.UtcNow : null);
        Assert.Equal(["VALORANT", "Counter-Strike 2", "Rocket League", "Steam"], games.Select(g => g.Name));
        Assert.Equal(["Steam"], games.Where(StartGames.IsStore).Select(g => g.Name));
        Assert.Equal("steam://rungameid/730", StartGames.AddressOf(cs));
        Assert.Equal("com.epicgames.launcher://apps/Sugar?action=launch&silent=true", StartGames.AddressOf(epic));
        Assert.Null(StartGames.AddressOf(cs with { Id = "730/../x" }));
        Assert.Null(StartGames.AddressOf(epic with { Id = "a b&c" }));
    }

    [Fact]
    public void A_coluna_de_jogos_comeca_so_com_o_cs2_e_os_jogos_ja_fixados()
    {
        InstalledGame Steam(string name, string id) => new(name, "Steam", id, @"C:\x", null);
        StartApp samp = new("samp", "San Andreas Multiplayer", @"D:\Jogos\samp.exe"), bridge = new("ponte", "Poly Bridge");
        var installed = new[] { Steam("Counter-Strike 2", "730"), Steam("Poly Bridge", "367450"), Steam("Strikers Club", "9") };
        Assert.True(StartGames.IsGame(samp));
        Assert.Equal(["Steam:730", "samp"], StartGames.First(installed, [samp]));
        Assert.Equal(["Steam:730", "riot"], StartGames.First(installed, Apps));
        Assert.DoesNotContain("steam", StartGames.First(installed, Apps)); // A loja não é um jogo.
        Assert.DoesNotContain("Steam:9", StartGames.First(installed, [samp]));
        Assert.Equal(["Steam:730", "Steam:367450"], StartGames.First(installed, [bridge])); // O atalho fixado de um jogo da Steam.
        Assert.Equal("Counter-Strike 2", StartGames.Find("steam:730", installed, Apps)!.Name);
        Assert.Equal(samp, StartGames.Find("SAMP", installed, [samp])!.App);
        Assert.Null(StartGames.Find("Steam:1", installed, Apps)); // Desinstalado: fica guardado, sem aparecer.
        Assert.Empty(StartGames.First([], []));
    }

    [Fact]
    public void Mover_um_item_nao_perde_nem_repete_nenhum()
    {
        string[] keys = ["a", "some", "b", "c"];
        Assert.Equal(["some", "b", "a", "c"], StartOrder.Place(keys, "A", "c").Select(k => k.ToLowerInvariant()));
        Assert.Equal(["a", "some", "b", "c", "d"], StartOrder.Place(keys, "d", null));
        Assert.Equal(["c", "a", "some", "b"], StartOrder.Place(keys, "c", "a"));
        Assert.Same(keys, StartOrder.Place(keys, "b", "B"));
        Assert.Equal(["a", "some", "c", "b"], StartOrder.Place(keys, "b", "não existe"));
        Assert.Equal(["a", "some", "c"], StartOrder.Without(keys, "B"));
        Assert.True(StartOrder.Has(keys, "SOME"));
    }

    [Theory]
    [InlineData("Alerta de calor extremo", "Widgets 26°C Parc ensolarado", "Alerta de calor extremo")]
    [InlineData("Onda de calor", "Onda de calor")]
    [InlineData("Heat advisory", "Widgets, Heat advisory")]
    [InlineData(null, "Parc ensolarado", "26°C")]
    [InlineData(null, "Alerta: a bolsa de valores caiu e os analistas dizem o que esperar")]
    [InlineData(null)]
    public void O_alerta_da_barra_vem_com_as_palavras_do_windows(string? alert, params string[] texts) => Assert.Equal(alert, TaskbarWeather.AlertIn(texts));

    [Fact]
    public void Um_icone_com_a_cor_inteira_perde_o_contorno_claro()
    {
        byte[] straight = [242, 101, 88, 128, 242, 101, 88, 255, 0, 0, 0, 0];
        IconPixels.Premultiply(straight);
        Assert.Equal<byte>([121, 51, 44, 128, 242, 101, 88, 255, 0, 0, 0, 0], straight);
        var ready = straight.ToArray();
        IconPixels.Premultiply(ready); // Já pronto, não muda.
        Assert.Equal(straight, ready);
    }

    [Fact]
    public void Um_icone_pequeno_no_meio_da_imagem_e_recortado_com_ou_sem_moldura()
    {
        const int size = 96;
        byte[] Draw(Func<int, int, bool> shown, byte frame = 255)
        {
            var pixels = new byte[size * size * 4];
            for (var i = 0; i < size * size; i++) if (shown(i % size, i / size)) pixels.AsSpan(i * 4, 4).Fill(Line(i % size, i / size) ? frame : (byte)255);
            return pixels;
        }

        static bool Line(int x, int y) => x is 0 or 1 or 94 or 95 || y is 0 or 1 or 94 or 95;
        static bool Middle(int x, int y) => x is >= 32 and < 64 && y is >= 32 and < 64;
        foreach (var frame in new byte[] { 0, 20, 22, 60, 255 }) // Clara no tema claro e quase invisível no escuro.
        {
            var pixels = Draw((x, y) => Line(x, y) || Middle(x, y), frame);
            var place = Assert.NotNull(IconPixels.Small(pixels, size, size));
            Assert.Equal((31, 31, 34), place);
            var cut = IconPixels.Cut(pixels, size, place);
            Assert.Equal(34 * 34 * 4, cut.Length);
            Assert.Equal(32 * 32, Enumerable.Range(0, 34 * 34).Count(i => cut[(i * 4) + 3] == 255));
        }

        Assert.Null(IconPixels.Small(Draw((_, _) => true), size, size)); // Um quadrado cheio.
        Assert.Null(IconPixels.Small(Draw((x, y) => ((x - 48) * (x - 48)) + ((y - 48) * (y - 48)) is < 2300 and > 1900), size, size)); // Um anel.
        Assert.Null(IconPixels.Small(Draw((x, y) => Line(x, y) || (x > 3 && y > 60)), size, size)); // Um desenho com contorno próprio.
        Assert.Null(IconPixels.Small(new byte[size * size * 4], size, size));
    }

    [Fact]
    public void O_icone_escolhido_continua_depois_de_fechar_o_aplicativo()
    {
        using var sandbox = new Sandbox();
        new SettingsStore(sandbox.Database).Update(s => s with { StartMenu = s.StartMenu with { Icons = new Dictionary<string, string> { ["Steam:730"] = "a.png" } } });
        Assert.Equal("a.png", new SettingsStore(sandbox.Database).Current.StartMenu.Icons["Steam:730"]);
        new SettingsStore(sandbox.Database).Update(s => s with { StartMenu = s.StartMenu with { Icons = new Dictionary<string, string>() } });
        Assert.Empty(new SettingsStore(sandbox.Database).Current.StartMenu.Icons);
    }

    [Fact]
    public void O_mesmo_desenho_e_reconhecido_apesar_do_arredondamento()
    {
        byte[] one = [10, 20, 30, 255, 0, 0, 0, 0], near = [11, 20, 29, 255, 0, 0, 0, 0], other = [200, 20, 30, 255, 0, 0, 0, 0];
        Assert.True(IconPixels.IsSame(one, near));
        Assert.False(IconPixels.IsSame(one, other));
        Assert.False(IconPixels.IsSame(one, one.AsSpan(0, 4)));
    }

    [Theory]
    [InlineData(1280, 720, 198, 111)] // Vídeo.
    [InlineData(600, 600, 111, 111)] // Disco.
    [InlineData(480, 360, 148, 111)]
    [InlineData(720, 1280, 63, 111)] // Vídeo em pé.
    [InlineData(0, 0, 111, 111)] // Nada tocando.
    public void A_imagem_do_que_toca_aparece_inteira_e_no_proprio_formato(int width, int height, double shownWidth, double shownHeight) =>
        Assert.Equal((shownWidth, shownHeight), CoverShape.Fit(width, height, 198, 198 * 9 / 16.0));

    [Theory]
    [InlineData(45, 45, true)] // A miniatura do YouTube em 4:3.
    [InlineData(45, 0, false)] // Um céu escuro só em cima é da própria imagem.
    [InlineData(0, 0, false)]
    [InlineData(180, 180, false)] // Tudo escuro.
    public void So_as_faixas_pretas_iguais_em_cima_e_embaixo_saem(int top, int bottom, bool cuts)
    {
        const int width = 40, height = 360;
        var pixels = new byte[width * height * 4];
        for (var y = top; y < height - bottom; y++) for (var i = 0; i < width * 4; i++) pixels[(y * width * 4) + i] = 180;
        Assert.Equal(cuts ? (top + 1, height - top - bottom - 2) : (0, height), CoverShape.Visible(pixels, width, height));
    }

    [Fact]
    public void A_luz_atras_do_icone_tem_a_cor_dele_e_some_antes_da_borda()
    {
        const int size = 56;
        var icon = new byte[size * size * 4];
        for (var y = 0; y < size; y++) for (var x = 0; x < size; x++) (icon[(((y * size) + x) * 4) + (x < size / 2 ? 2 : 0)], icon[(((y * size) + x) * 4) + 3]) = (255, 255); // Vermelho à esquerda, azul à direita.
        var glow = IconPixels.Glow(icon, size, size);
        // Média de uma vizinhança: cada ponto sozinho leva um de dois tons vizinhos.
        (double Blue, double Red, double Alpha) At(int x, int y)
        {
            double[] sum = [0, 0, 0, 0];
            for (var v = y - 3; v <= y + 3; v++) for (var u = x - 3; u <= x + 3; u++) for (var c = 0; c < 4; c++) sum[c] += glow[(((v * IconPixels.GlowSize) + u) * 4) + c] / 49.0;
            return (sum[0], sum[2], sum[3]);
        }

        Assert.True(At(38, 61) is { Red: > 14, Blue: < 8 } && At(83, 61) is { Blue: > 14, Red: < 8 });
        Assert.True(At(38, 61).Alpha > At(24, 61).Alpha && At(24, 61).Alpha > At(12, 61).Alpha && At(24, 61).Alpha > 1);
        for (var i = 0; i < glow.Length; i += 4) Assert.True(glow[i + 3] <= 64 && Math.Max(glow[i], Math.Max(glow[i + 1], glow[i + 2])) <= glow[i + 3]);
        for (var i = 0; i < IconPixels.GlowSize; i++) Assert.True(At(Math.Clamp(i, 3, 118), 3).Alpha < 0.3 && At(3, Math.Clamp(i, 3, 118)).Alpha < 0.3);
    }

    [Fact]
    public void A_luz_nao_forma_faixas()
    {
        var icon = new byte[56 * 56 * 4];
        for (var i = 0; i < icon.Length; i += 4) (icon[i], icon[i + 1], icon[i + 2], icon[i + 3]) = (255, 100, 46, 255);
        var glow = IconPixels.Glow(icon, 56, 56);
        // Uma faixa é uma sequência comprida do mesmo tom. Do lado do ícone até a luz acabar, nenhuma pode aparecer.
        var longest = 0;
        for (var y = 50; y < 72; y++)
            for (int x = 15, run = 1; x < 42; x++)
            {
                run = glow[((y * IconPixels.GlowSize) + x) * 4] == glow[((y * IconPixels.GlowSize) + x - 1) * 4] ? run + 1 : 1;
                longest = Math.Max(longest, run);
            }

        Assert.InRange(longest, 1, 9);

        // E a média de cada coluna cai aos poucos, sem degrau de um tom inteiro.
        double Column(int x) => Enumerable.Range(40, 42).Average(y => glow[((y * IconPixels.GlowSize) + x) * 4]);
        for (var x = 6; x < 42; x++) Assert.InRange(Column(x) - Column(x - 1), -0.3, 2.2);
    }

    [Fact]
    public void A_luz_entra_no_fundo_sem_mudar_a_opacidade_nem_sair_do_lugar()
    {
        const int width = 300, height = 200;
        var ground = new byte[width * height * 4];
        for (var i = 0; i < ground.Length; i += 4) (ground[i], ground[i + 1], ground[i + 2], ground[i + 3]) = (14, 14, 14, 217);
        var glow = new byte[IconPixels.GlowSize * IconPixels.GlowSize * 4];
        Array.Fill(glow, (byte)10);
        IconPixels.Shine(ground, width, height, glow, (280, 100), IconPixels.GlowSize * 1.5, (200, 0, 290, height));
        byte At(int x, int y) => ground[((y * width) + x) * 4];
        Assert.Equal((24, 24, 14, 14), (At(280, 100), At(200, 100), At(199, 100), At(291, 100)));
        Assert.Equal((14, 24), (At(250, 4), At(250, 12)));
        for (var i = 3; i < ground.Length; i += 4) Assert.Equal(217, ground[i]);
    }

    [Fact]
    public void As_sobras_transparentes_de_uma_imagem_nao_contam()
    {
        var picture = new byte[40 * 20 * 4];
        for (var y = 5; y < 9; y++) for (var x = 10; x < 30; x++) picture[(((y * 40) + x) * 4) + 3] = 255;
        Assert.Equal((10, 5, 20, 4), IconPixels.Drawn(picture, 40, 20));
        Assert.Null(IconPixels.Drawn(new byte[16], 2, 2));
    }

    [Fact]
    public void Um_svg_fica_so_com_o_desenho()
    {
        static string? Clean(string text) => SvgCleaner.Clean(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(text))) is { } clean ? System.Text.Encoding.UTF8.GetString(clean) : null;
        var clean = Clean("""
            <?xml version="1.0"?><?xml-stylesheet href="http://x.test/a.css"?>
            <!DOCTYPE svg PUBLIC "-//W3C//DTD SVG 1.1//EN" "http://www.w3.org/Graphics/SVG/1.1/DTD/svg11.dtd" [<!ENTITY azul "#2b8cff">]>
            <svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink" onload="roubar()">
              <style>@import url(http://x.test/b.css); .a{fill:url(#g)} .b{fill:url('http://x.test/c')} .c{fill:u\rl(http://x.test/d)}</style>
              <script>alert(1)</script><foreignObject><p>oi</p></foreignObject>
              <image href="file:///C:/segredo.png"/><image xlink:href="http://x.test/e.png"/><image href="data:image/png;base64,AAAA"/>
              <use xlink:href="#g"/><a href="http://x.test"><circle class="a" r="5" fill="&azul;"/></a>
            </svg>
            """);
        Assert.NotNull(clean);
        Assert.All(new[] { "x.test", "file:", "script", "foreignObject", "onload", "DOCTYPE", "@import" }, bad => Assert.DoesNotContain(bad, clean, StringComparison.OrdinalIgnoreCase));
        Assert.All(new[] { "<circle", "#2b8cff", "url(#g)", "data:image/png", "href=\"#g\"" }, good => Assert.Contains(good, clean, StringComparison.Ordinal));
        Assert.Null(Clean("<html><body/></html>"));
        Assert.Null(Clean("não é um desenho"));
        var bomb = string.Concat(Enumerable.Range(1, 9).Select(i => $"<!ENTITY a{i} \"{string.Concat(Enumerable.Repeat($"&a{i - 1};", 10))}\">"));
        Assert.Null(Clean($"<!DOCTYPE svg [<!ENTITY a0 \"xxxxxxxxxx\">{bomb}]><svg xmlns=\"http://www.w3.org/2000/svg\"><text>&a9;</text></svg>"));
    }

    [Fact]
    public void Um_icone_preto_nao_vira_sombra_nem_luz()
    {
        var icon = new byte[32 * 48 * 4];
        for (var i = 3; i < icon.Length; i += 4) icon[i] = 255;
        Assert.All(IconPixels.Glow(icon, 32, 48), b => Assert.Equal(0, b));
        Assert.All(IconPixels.Glow([], 0, 0), b => Assert.Equal(0, b));
    }

    [Fact]
    public void A_cor_do_cartao_vem_do_icone()
    {
        byte[] Fill(params (byte B, byte G, byte R, byte A)[] points) => [.. Enumerable.Range(0, 64).Select(i => points[i % points.Length]).SelectMany(p => new[] { p.B, p.G, p.R, p.A })];
        var green = StartGames.ColorOf(Fill((40, 200, 60, 255), (0, 0, 0, 255), (0, 0, 0, 0)));
        Assert.True(green.Green > green.Red * 2 && green.Green > green.Blue * 2);
        var red = StartGames.ColorOf(Fill((70, 70, 255, 255), (60, 60, 250, 255), (255, 80, 60, 255)));
        Assert.True(red.Red > red.Blue && red.Red <= 205);
        Assert.Equal(((byte)62, (byte)78, (byte)104), StartGames.ColorOf(Fill((255, 255, 255, 255), (10, 10, 10, 255))));
    }

    [Fact]
    public void O_menu_original_e_o_padrao_e_a_escolha_fica_guardada()
    {
        using var box = new Sandbox();
        var store = new SettingsStore(box.Database);
        Assert.Equal(StartStyle.Original, store.Current.StartMenu.Style);
        Assert.Null(store.Current.StartMenu.Pins);
        store.Update(s => s with { StartMenu = new() { Style = StartStyle.Games, Pins = ["a", "b"], Games = ["Steam:730"] } });
        var saved = new SettingsStore(box.Database).Current.StartMenu;
        Assert.Equal(StartStyle.Games, saved.Style);
        Assert.Equal(["a", "b"], saved.Pins!);
        Assert.Equal(["Steam:730"], saved.Games!);
    }
}
