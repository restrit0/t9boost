using T9Boost.Core.Performance;

namespace T9Boost.Core.Tests;

public sealed class MagnetTests
{
    private static readonly ScreenArea Main = new("A", 0, 0, 1920, 1040, true), Left = new("B", -2560, -200, 0, 1240, false, 1.5);

    [Fact]
    public void Cada_posicao_pronta_atrai_e_volta_a_ser_ela_mesma()
    {
        foreach (var screen in new[] { Main, Left })
            foreach (var corner in Enum.GetValues<ScreenCorner>().Where(c => c != ScreenCorner.Free))
            {
                var (column, row) = Magnet.LinesOf(corner);
                var spot = Magnet.At(screen, column, row, 350, 110, 24);
                Assert.Equal(corner, spot.Corner);
                Assert.Equal(spot, Magnet.Land(screen, spot.X + 30, spot.Y - 20, 350, 110, 24));
                Assert.Equal((spot.X, spot.Y), Magnet.Attract(screen, spot.X + 10, spot.Y - 10, 350, 110, 24));
            }
    }

    [Fact]
    public void Longe_das_linhas_ou_sem_o_ima_qualquer_lugar_vale()
    {
        Assert.Equal(new(500, 300, MagnetLine.None, MagnetLine.None), Magnet.Land(Main, 500, 300, 350, 110, 12));
        Assert.Equal((500, 300), Magnet.Attract(Main, 500, 300, 350, 110, 12));
        Assert.Equal(new(5, 1, MagnetLine.None, MagnetLine.None), Magnet.Land(Main, 5, 1, 350, 110, 12, magnetic: false));
        Assert.Equal(new(1570, 0, MagnetLine.None, MagnetLine.None), Magnet.Land(Main, 1900, -80, 350, 110, 12, magnetic: false));
    }

    [Fact]
    public void Preso_so_na_borda_a_outra_direcao_continua_livre() =>
        Assert.Equal(new(1558, 300, MagnetLine.End, MagnetLine.None), Magnet.Land(Main, 1590, 300, 350, 110, 12));

    [Fact]
    public void A_atracao_nao_tem_saltos_nem_volta_para_tras()
    {
        var last = Magnet.Attract(Main, 0, 300, 350, 110, 12).X;
        for (var x = 1; x < 1570; x++)
        {
            var now = Magnet.Attract(Main, x, 300, 350, 110, 12).X;
            Assert.InRange(now - last, 0, 3.5);
            last = now;
        }
    }

    [Theory]
    [InlineData(400, 200)]
    [InlineData(300, 100)]
    [InlineData(360, 130)]
    public void Em_tela_minuscula_nunca_sai_dela(int width, int height)
    {
        var spot = Magnet.Land(new("C", 0, 0, width, height, true), 70, 40, 350, 110, 12);
        Assert.InRange(spot.X, 0, Math.Max(0, width - 350));
        Assert.InRange(spot.Y, 0, Math.Max(0, height - 110));
    }

    [Theory]
    [InlineData(60)]
    [InlineData(180)]
    public void A_mola_passa_um_pouco_e_para_logo_em_qualquer_taxa(int rate)
    {
        var spring = new Spring();
        spring.Start(100);
        var (frames, lowest) = (1, 0.0);
        while (spring.Step(0, 1.0 / rate))
        {
            frames++;
            lowest = Math.Min(lowest, spring.Value);
            Assert.True(frames < rate, "A mola não parou em um segundo.");
        }

        Assert.Equal(0, spring.Value);
        Assert.InRange(lowest, -12, -2);
        Assert.InRange(frames / (double)rate, 0.2, 0.6);
    }
}
