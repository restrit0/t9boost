using T9Boost.Core.Performance;

namespace T9Boost.Core.Tests;

public sealed class DesktopRateTests
{
    private readonly ManualClock _clock = new();
    private readonly DesktopRate _rate;

    public DesktopRateTests() => _rate = new(_clock);

    [Theory]
    [InlineData(60)]
    [InlineData(144)]
    [InlineData(180)]
    public void Ritmo_constante_nao_oscila_mesmo_com_entrega_em_blocos(int fps)
    {
        for (var block = 0; block < 40; block++)
        {
            _clock.Advance(TimeSpan.FromMilliseconds(200)); // O processo administrativo entrega a cada 200 ms.
            for (var i = 0; i < fps / 5; i++) _rate.Add("a", 1000.0 / fps);
            if (block < 10) continue;
            Assert.InRange(_rate.Current!.Value, fps - 1, fps + 1);
        }
    }

    [Fact]
    public void Sem_quadros_medidos_nao_ha_numero()
    {
        Assert.Null(_rate.Current);
        _clock.Advance(TimeSpan.FromMilliseconds(10_000));
        Assert.Null(_rate.Current);
        _rate.Add("a", 0);
        _rate.Add("a", 16);
        Assert.Null(_rate.Current); // Ainda não há um segundo medido.
    }

    [Fact]
    public void Tela_parada_leva_a_zero_e_a_volta_nao_mistura_o_que_passou()
    {
        for (var i = 0; i < 180; i++) _rate.Add("a", 10);
        Assert.InRange(_rate.Current!.Value, 99, 101);
        _clock.Advance(TimeSpan.FromMilliseconds(1000));
        Assert.InRange(_rate.Current!.Value, 45, 55);
        _clock.Advance(TimeSpan.FromMilliseconds(1500));
        Assert.Equal(0, _rate.Current);

        // Um quadro por segundo, como o do próprio painel atualizando os números.
        for (var i = 0; i < 5; i++)
        {
            _clock.Advance(TimeSpan.FromMilliseconds(1000));
            _rate.Add("a", 1000);
        }

        Assert.InRange(_rate.Current!.Value, 0.5, 1.5);
        for (var i = 0; i < 250; i++) _rate.Add("a", 10);
        Assert.InRange(_rate.Current!.Value, 99, 101);
    }

    [Fact]
    public void Com_varios_monitores_vale_o_mais_ativo_e_nunca_a_soma()
    {
        for (var i = 0; i < 400; i++) _rate.Add("180 Hz", 1000.0 / 180);
        for (var i = 0; i < 130; i++) _rate.Add("60 Hz", 1000.0 / 60);
        Assert.InRange(_rate.Current!.Value, 179, 181);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void Intervalo_invalido_e_ignorado(double gap)
    {
        _rate.Add("a", gap);
        _clock.Advance(TimeSpan.FromMilliseconds(3000));
        Assert.Null(_rate.Current);
    }
}
