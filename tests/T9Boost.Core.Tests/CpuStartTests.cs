using T9Boost.Core.Performance;

namespace T9Boost.Core.Tests;

public sealed class CpuStartTests
{
    private static readonly OverlaySettings Reading = new() { ReadCpuTemperature = true };

    [Theory]
    [InlineData(CpuPermission.Ready, false, CpuStart.Silent)]
    [InlineData(CpuPermission.Ready, true, CpuStart.Silent)]
    [InlineData(CpuPermission.Unknown, false, CpuStart.Silent)] // Logo depois de ligar o PC: espera pelo Windows, sem aviso.
    [InlineData(CpuPermission.Missing, false, CpuStart.AskAndKeep)]
    [InlineData(CpuPermission.Missing, true, CpuStart.No)]
    public void Com_a_autorizacao_guardada_nunca_ha_aviso_e_sem_ela_pede_uma_vez(CpuPermission permission, bool isPlaying, CpuStart expected) =>
        Assert.Equal(expected, CpuStartPolicy.Decide(Reading, hasDriver: true, permission, isPlaying));

    [Fact]
    public void Depois_de_uma_recusa_ou_falha_so_o_clique_pede_de_novo()
    {
        var refused = Reading with { CpuPromptProblem = "A autorização do Windows não foi concedida." };
        Assert.Equal(CpuStart.No, CpuStartPolicy.Decide(refused, true, CpuPermission.Missing, false));
        Assert.Equal(CpuStart.Silent, CpuStartPolicy.Decide(refused, true, CpuPermission.Ready, false));
    }

    [Fact]
    public void Quem_escolheu_o_aviso_continua_com_ele_e_quem_desligou_nao_ve_nada()
    {
        Assert.Equal(CpuStart.AskThisTime, CpuStartPolicy.Decide(Reading with { CpuPrompt = CpuPrompt.EveryTime }, true, CpuPermission.Missing, false));
        Assert.Equal(CpuStart.No, CpuStartPolicy.Decide(new(), true, CpuPermission.Ready, false));
        Assert.Equal(CpuStart.No, CpuStartPolicy.Decide(Reading, hasDriver: false, CpuPermission.Ready, false));
    }

    [Fact]
    public void Preferencias_antigas_pedem_uma_vez_so() => Assert.Equal((CpuPrompt.Once, null), (new OverlaySettings().CpuPrompt, new OverlaySettings().CpuPromptProblem));

    [Fact]
    public void O_leitor_que_cai_volta_algumas_vezes_e_depois_desiste()
    {
        var hour = TimeSpan.FromHours(1);
        var waits = Enumerable.Range(1, 5).Select(i => CpuStartPolicy.RetryAfter(i, explained: false, hour)).ToList();
        Assert.All(waits.Take(4), w => Assert.InRange(w!.Value, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(30)));
        Assert.Null(waits[4]);
        // Um processador que não informa a temperatura só merece outra chance com o Windows recém-iniciado.
        Assert.Null(CpuStartPolicy.RetryAfter(1, explained: true, hour));
        Assert.NotNull(CpuStartPolicy.RetryAfter(1, explained: true, TimeSpan.FromMinutes(1)));
        Assert.Null(CpuStartPolicy.RetryAfter(2, explained: true, TimeSpan.FromMinutes(1)));
    }
}
