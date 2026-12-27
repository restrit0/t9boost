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
        store.Update(s => s with { StartMenu = new() { Style = StartStyle.Games, Pins = ["a", "b"] } });
        var saved = new SettingsStore(box.Database).Current.StartMenu;
        Assert.Equal(StartStyle.Games, saved.Style);
        Assert.Equal(["a", "b"], saved.Pins!);
    }
}
