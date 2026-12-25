using T9Boost.Core.CpuBoost;

namespace T9Boost.Windows.Tests;

public sealed class CpuBoostTests
{
    /// <summary>Copia, altera, ativa, lê de volta e apaga um plano de verdade. O plano da máquina termina como começou.</summary>
    [Fact]
    public void Ciclo_real_de_plano_de_energia()
    {
        var schemes = new WindowsPowerSchemes();
        var original = schemes.Active();
        var before = Enum.GetValues<PowerSetting>().ToDictionary(s => s, s => schemes.Read(original, s));
        Assert.False(schemes.Exists(PowerProfiles.SchemeId));
        try
        {
            schemes.Copy(original, PowerProfiles.SchemeId, "T9Boost teste");
            Assert.Equal("T9Boost teste", schemes.Name(PowerProfiles.SchemeId));
            schemes.Write(PowerProfiles.SchemeId, PowerSetting.BoostMode, new(0, 0));
            schemes.Activate(PowerProfiles.SchemeId);
            Assert.Equal(PowerProfiles.SchemeId, schemes.Active());
            Assert.Equal(new PowerValue(0, 0), schemes.Read(PowerProfiles.SchemeId, PowerSetting.BoostMode));
            Assert.Throws<InvalidOperationException>(() => schemes.Delete(PowerProfiles.SchemeId)); // O Windows recusa apagar o plano em uso.
        }
        finally
        {
            schemes.Activate(original);
            if (schemes.Exists(PowerProfiles.SchemeId)) schemes.Delete(PowerProfiles.SchemeId);
        }

        Assert.Equal(original, schemes.Active());
        Assert.False(schemes.Exists(PowerProfiles.SchemeId));
        Assert.All(before, v => Assert.Equal(v.Value, schemes.Read(original, v.Key)));
        Assert.Throws<InvalidOperationException>(() => schemes.Activate(Guid.NewGuid()));
    }

    [Fact]
    public async Task Frequencia_sob_carga_e_plausivel()
    {
        var mhz = await LoadedClock.MeasureAsync(CancellationToken.None);
        Assert.InRange(mhz ?? 0, 500, 8000);
    }

    [Fact]
    public void Erros_de_hardware_sao_consultados_no_registro_do_windows() => Assert.NotNull(SystemProbe.HardwareErrorsSince(DateTime.UtcNow.AddMinutes(-1)));

    [Fact]
    public async Task O_calculo_dos_testes_da_o_mesmo_resultado_neste_processador()
    {
        var load = new CpuLoad(CpuAffinity.Pin);
        foreach (var shape in Enum.GetValues<LoadShape>())
        {
            var totals = await load.RunAsync(Environment.ProcessorCount, shape, TimeSpan.FromMilliseconds(300), CancellationToken.None);
            Assert.True(totals is { Blocks: > 0, Errors: 0 }, shape.ToString());
        }
    }
}
