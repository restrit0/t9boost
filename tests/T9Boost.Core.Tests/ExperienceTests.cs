using T9Boost.Core.Cursors;
using T9Boost.Core.Experience;
using T9Boost.Core.Glass;
using T9Boost.Core.Search;
using T9Boost.Core.Widgets;

namespace T9Boost.Core.Tests;

public class ExperienceTests
{
    [Theory]
    [InlineData("2+2", 4)]
    [InlineData("2 + 3 * 4", 14)]
    [InlineData("(2+3)*4", 20)]
    [InlineData("-3^2", -9)]
    [InlineData("2^3^2", 512)]
    [InlineData("10/4", 2.5)]
    [InlineData("1.234,5 + 0,5", 1235)]
    [InlineData("1,5 x 2", 3)]
    [InlineData("200 + 10%", 220)]
    [InlineData("200 - 10%", 180)]
    [InlineData("15% de 200", 30)]
    [InlineData("50 * 10%", 5)]
    [InlineData("100 + 50 * 10%", 105)]
    [InlineData("(10%) + 1", 1.1)]
    [InlineData("raiz 16 + 1", 5)]
    [InlineData("√(9) * 2", 6)]
    [InlineData("2 - -3", 5)]
    public void Contas(string text, double expected) => Assert.Equal(expected, Calculator.Evaluate(text)!.Value, 9);

    [Theory]
    [InlineData("42")]
    [InlineData("")]
    [InlineData("2+")]
    [InlineData("(2+3")]
    [InlineData("1/0")]
    [InlineData("raiz(-1)")]
    [InlineData("notepad")]
    [InlineData("pi")]
    [InlineData("1,2,3+1")]
    [InlineData("2 xadrez")]
    public void O_que_nao_e_conta_continua_sendo_pesquisa(string text) => Assert.Null(Calculator.Evaluate(text));

    [Fact]
    public void Conta_com_aninhamento_excessivo_e_recusada()
    {
        Assert.Null(Calculator.Evaluate(new string('(', 90) + "1+1" + new string(')', 90)));
        Assert.Null(Calculator.Evaluate(new string('-', 150) + "1+1"));
        Assert.Equal("1.234,5", Calculator.Format(1234.5));
        Assert.Equal("0,3", Calculator.Format(0.1 + 0.2));
    }

    [Theory]
    [InlineData("10 km em milhas", "6,21371192 mi")]
    [InlineData("100 C para F", "212 °F")]
    [InlineData("-40 f em c", "-40 °C")]
    [InlineData("2tb em gb", "2.048 GB")]
    [InlineData("1,5 h em minutos", "90 min")]
    [InlineData("1 polegada em cm", "2,54 cm")]
    public void Conversoes(string text, string expected) => Assert.Equal(expected, UnitConverter.Convert(text)!.Value.Text);

    [Theory]
    [InlineData("10 km em kg")]
    [InlineData("-300 c em k")]
    [InlineData("10 dolares em reais")]
    [InlineData("10 km")]
    public void Conversoes_impossiveis(string text) => Assert.Null(UnitConverter.Convert(text));

    [Fact]
    public void A_pesquisa_ordena_pelo_mais_proximo()
    {
        int Score(string query, string name) => SearchText.Score(SearchText.Fold(query), SearchText.Fold(name));
        Assert.True(Score("cód", "Código") > Score("cod", "Visual Studio Code"));
        Assert.True(Score("studio", "Visual Studio Code") > Score("tudio", "Visual Studio Code"));
        Assert.True(Score("vsc", "Visual Studio Code") > 0);
        Assert.True(Score("code vis", "Visual Studio Code") > 0);
        Assert.Equal(0, Score("xyz", "Visual Studio Code"));
        Assert.Equal(0, Score("", "Calculadora"));
    }

    [Theory]
    [InlineData("youtube.com", "https://youtube.com/")]
    [InlineData("https://github.com/restrit0/t9boost", "https://github.com/restrit0/t9boost")]
    [InlineData("relatorio.pdf", null)]
    [InlineData("2.5", null)]
    [InlineData("file:///c:/windows", null)]
    [InlineData("javascript://a.com/%0aalert(1)", null)]
    [InlineData("https://usuario:senha@site.com", null)]
    [InlineData("dois sites.com", null)]
    public void Enderecos(string text, string? expected) => Assert.Equal(expected, SearchText.Address(text)?.AbsoluteUri);

    [Fact]
    public void As_paginas_de_configuracoes_sao_unicas_e_so_ms_settings()
    {
        Assert.All(SettingsCatalog.Pages, p => Assert.StartsWith("ms-settings:", p.Address, StringComparison.Ordinal));
        Assert.Equal(SettingsCatalog.Pages.Count, SettingsCatalog.Pages.Select(p => p.Address).Distinct().Count());
        Assert.All(SettingsCatalog.Pages, p => Assert.Equal(p.Words, SearchText.Fold(p.Words)));
    }

    [Fact]
    public void Historico_nao_repete_tem_limite_e_pode_ser_desligado()
    {
        var spotlight = new SpotlightSettings();
        for (var i = 0; i < 20; i++) spotlight = spotlight.Remember($"busca {i}");
        spotlight = spotlight.Remember("BUSCA 15");
        Assert.Equal(SpotlightSettings.HistoryLimit, spotlight.History.Count);
        Assert.Equal("BUSCA 15", spotlight.History[0]);
        Assert.Single(spotlight.History, h => h.EndsWith("15", StringComparison.Ordinal));
        Assert.Empty(new SpotlightSettings { KeepHistory = false }.Remember("segredo").History);
    }

    [Fact]
    public void Um_tema_vai_e_volta_sem_levar_nada_do_computador()
    {
        var theme = new ExperienceTheme
        {
            Name = "Meu tema", Profile = ExperienceProfile.Full, Glass = true, GlassLevel = GlassLevel.Balanced, GlassParts = [GlassPart.Explorer, GlassPart.Taskbar], Widgets = true, Cursor = true, CursorStyle = CursorStyle.MacOS, CursorSize = 3,
            Corners = new() { TopLeft = CornerAction.MissionControl }, WidgetLooks = [new(WidgetKind.Clock, new() { Enabled = true, Monitor = @"\\.\DISPLAY2", X = 0.5 })],
        };
        var back = ExperienceTheme.Parse(theme.ToJson())!;
        Assert.DoesNotContain("DISPLAY2", back.ToJson(), StringComparison.Ordinal);
        Assert.Equal((theme.Name, theme.Profile, theme.GlassLevel, theme.Dock, theme.Surface, theme.MenuBar, theme.Corners, theme.CursorSize), (back.Name, back.Profile, back.GlassLevel, back.Dock, back.Surface, back.MenuBar, back.Corners, back.CursorSize));
        Assert.Equal(theme.GlassParts, back.GlassParts);
        Assert.Equal(0.5, Assert.Single(back.WidgetLooks).Look.X);
    }

    [Theory]
    [InlineData("")]
    [InlineData("não é json")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("""{"Version":99}""")]
    [InlineData("""{"Version":1,"Profile":"Inventado"}""")]
    public void Um_arquivo_que_nao_e_tema_e_recusado(string json) => Assert.Null(ExperienceTheme.Parse(json));

    [Fact]
    public void Valores_absurdos_de_um_tema_voltam_para_os_limites()
    {
        var theme = ExperienceTheme.Parse("""{"Version":1,"Name":"\u0007","Profile":77,"Surface":{"Opacity":900,"Blur":-5,"Radius":999},"Corners":{"TopLeft":55},"Dock":{"Height":9999},"GlassParts":[0,0,99],"WidgetLooks":[null,{"Kind":99,"Look":{}},{"Kind":0}],"CursorSize":400}""")!;
        Assert.Equal(("Tema importado", ExperienceProfile.Balanced, 100, 0, 36), (theme.Name, theme.Profile, theme.Surface.Opacity, theme.Surface.Blur, theme.Surface.Radius));
        Assert.False(theme.Corners.Any);
        Assert.Equal(DockSettings.HeightRange.Maximum, theme.Dock.Height);
        Assert.Single(theme.GlassParts);
        Assert.Empty(theme.WidgetLooks);
        Assert.Equal(15, theme.CursorSize);
    }

    [Fact]
    public void Os_perfis_mudam_a_aparencia_e_mantem_as_escolhas()
    {
        var mine = new ExperienceSettings { ControlCenterHotkey = "Ctrl+Alt+Q", MenuBar = new() { ShowSystem = true }, Corners = new() { TopLeft = CornerAction.Lock } };
        var lite = mine.With(ExperienceProfile.Lite);
        Assert.Equal((0, 0, false), (lite.Surface.Blur, lite.Surface.Shadow, lite.Surface.Animations));
        Assert.Equal((mine.ControlCenterHotkey, true, mine.Corners), (lite.ControlCenterHotkey, lite.MenuBar.ShowSystem, lite.Corners));
        Assert.True(mine.With(ExperienceProfile.Full).Surface.Blur > new SurfaceSettings().Blur);
        Assert.All(Enum.GetValues<ExperienceProfile>(), p => Assert.Equal(mine.With(p), mine.With(p).Normalize() with { Spotlight = mine.With(p).Spotlight }));
    }

    private static Pixels Solid(int width, int height, byte value) => new([.. Enumerable.Repeat(value, width * height * 4)], width, height);

    /// <summary>Metade preta, metade branca, com a divisão no meio.</summary>
    private static Pixels Halves(int size)
    {
        var image = Solid(size, size, 0);
        for (var y = 0; y < size; y++) for (var x = size / 2; x < size; x++) Array.Fill(image.Data, (byte)255, ((y * size) + x) * 4, 4);
        return image;
    }

    [Fact]
    public void O_vidro_desfoca_sem_mudar_uma_cor_lisa()
    {
        var plain = LiquidGlass.Render(Solid(60, 50, 120), 10, 8, 6, 1);
        Assert.Equal((40, 30), (plain.Width, plain.Height));
        Assert.All(plain.Data.Chunk(4), p => Assert.Equal([120, 120, 120, 255], p));
        var soft = LiquidGlass.Blur(Halves(64), 8);
        var row = Enumerable.Range(0, 64).Select(x => (int)soft.Data[((32 * 64) + x) * 4]).ToList();
        Assert.Equal(row.Order(), row);
        Assert.Equal((0, 255), (row[0], row[63]));
        Assert.InRange(row[31], 80, 128);
        Assert.Equal(Halves(64).Data, LiquidGlass.Blur(Halves(64), 0).Data);
    }

    [Fact]
    public void A_lente_dobra_so_perto_da_borda()
    {
        // Listras verticais fora do centro: sem desfoque, uma diferença só pode vir da lente.
        var source = Solid(80, 80, 0);
        for (var y = 0; y < 80; y++) for (var x = 0; x < 80; x++) Array.Fill(source.Data, (byte)(x * 3), ((y * 80) + x) * 4, 3);
        Pixels flat = LiquidGlass.Render(source, 10, 0, 8, 0), bent = LiquidGlass.Render(source, 10, 0, 8, 1);
        int At(Pixels p, int x) => p.Data[((30 * 60) + x) * 4];
        Assert.Equal(At(flat, 30), At(bent, 30));
        Assert.True(At(bent, 0) < At(flat, 0));
        Assert.True(At(bent, 59) > At(flat, 59));
        var piece = source.Crop(70, 5, 20, 3);
        Assert.Equal((20, 3, 210, 237, 237), (piece.Width, piece.Height, piece.Data[0], piece.Data[9 * 4], piece.Data[19 * 4]));
        Assert.Throws<ArgumentException>(() => LiquidGlass.Render(Solid(10, 10, 0), 5, 1, 1, 1));
    }

    [Fact]
    public void O_texto_escolhido_sempre_tem_contraste()
    {
        for (var v = 0; v <= 255; v++)
        {
            var back = LiquidGlass.Luminance((byte)v, (byte)v, (byte)v);
            var contrast = LiquidGlass.NeedsLightText(back) ? 1.05 / (back + 0.05) : (back + 0.05) / 0.05;
            Assert.True(contrast >= 4.5, $"{v}: {contrast}");
        }

        Assert.Equal(1, LiquidGlass.Luminance(Solid(2, 2, 255)), 6);
        Assert.Equal(0.5, LiquidGlass.Tinted(1, 0, 0.5), 6);
    }

    [Fact]
    public void Um_canto_aciona_uma_vez_e_so_de_novo_depois_de_sair()
    {
        IReadOnlyList<Bounds> screens = [new(0, 0, 1920, 1080), new(1920, 0, 3840, 1080)];
        var corners = new HotCornerSettings { TopLeft = CornerAction.MissionControl, TopRight = CornerAction.ControlCenter, BottomRight = CornerAction.Lock };
        var tracker = new HotCornerTracker();
        CornerAction Move(int x, int y, bool down = false) => tracker.Update(x, y, down, screens, corners);
        Assert.Equal(CornerAction.None, Move(0, 0));
        Assert.Equal(CornerAction.MissionControl, Move(0, 1));
        for (var i = 0; i < 5; i++) Assert.Equal(CornerAction.None, Move(0, 0));
        Assert.Equal(CornerAction.None, Move(20, 20));
        Assert.Equal(CornerAction.None, Move(0, 0));
        Assert.Equal(CornerAction.None, Move(300, 300));
        Assert.Equal(CornerAction.None, Move(0, 0));
        Assert.Equal(CornerAction.MissionControl, Move(0, 0));
        Move(500, 500);
        // Encostado no outro monitor é passagem; o canto de fora vale.
        foreach (var _ in Enumerable.Range(0, 3)) Assert.Equal(CornerAction.None, Move(1919, 0));
        Move(3839, 0);
        Assert.Equal(CornerAction.ControlCenter, Move(3839, 0));
        Move(2000, 500);
        // Arrastando uma janela até o canto, nada acontece.
        foreach (var _ in Enumerable.Range(0, 3)) Assert.Equal(CornerAction.None, Move(3839, 1079, down: true));
        // Canto sem ação.
        foreach (var _ in Enumerable.Range(0, 3)) Assert.Equal(CornerAction.None, Move(0, 1079));
        // Só de passagem.
        Move(3839, 1079);
        Assert.Equal(CornerAction.None, Move(3700, 1000));
    }

    [Theory]
    [InlineData("relatório final", "\"relatório*\" AND \"final*\"")]
    [InlineData("a' OR 1=1 --", "\"a*\" AND \"OR*\" AND \"1*\" AND \"1*\"")]
    [InlineData("x\") DROP", "\"x*\" AND \"DROP*\"")]
    public void A_consulta_ao_indice_so_recebe_palavras(string text, string expected)
    {
        var query = IndexQuery.Build(text, contents: true, 500)!;
        Assert.Equal(2, query.Split(expected).Length - 1);
        Assert.StartsWith("SELECT TOP 50 ", query, StringComparison.Ordinal);
        Assert.Equal(6, query.Count(c => c == '\''));
        Assert.Null(IndexQuery.Build("*%'\"", contents: false, 5));
    }
}
