namespace T9Boost.Core.CpuBoost;

/// <summary>Um valor que o usuário mudou na BIOS. O T9Boost não lê nem grava a BIOS: quem informa é o usuário.</summary>
public sealed record BiosNote
{
    public required string Id { get; init; }
    public DateTime CreatedUtc { get; init; }
    public required string Setting { get; init; }
    public required string Before { get; init; }
    public required string After { get; init; }
    public string Board { get; init; } = "";
}

public sealed record GuideStep(int Number, string Title, string Text);

/// <summary>
/// Orientação para os ajustes que só existem na BIOS ou no programa do fabricante. Os nomes das opções são os da AMD e da Intel; o
/// caminho até elas muda com a placa e a versão da BIOS, por isso nenhum menu é inventado aqui.
/// </summary>
public static class BiosGuide
{
    public const string RyzenMaster = "https://www.amd.com/en/products/software/ryzen-master.html";
    public const string IntelXtu = "https://www.intel.com/content/www/us/en/download/17881/intel-extreme-tuning-utility-intel-xtu.html";

    public static IReadOnlyList<string> Settings(CpuIdentity cpu, string? chipset)
    {
        var board = Chipsets.AllowsOverclock(chipset, cpu.Vendor);
        List<string> list = [];
        if (cpu is { Vendor: CpuVendor.Amd, IsMobile: false })
        {
            if (cpu.HasEcoMode == true) list.Add("Eco Mode");
            if (cpu.HasCurveOptimizer == true && board != false) list.Add("Curve Optimizer");
            if (cpu.HasPbo == true && board != false) list.AddRange(["Precision Boost Overdrive", "Limite PPT", "Limite TDC", "Limite EDC"]);
        }
        else if (cpu is { Vendor: CpuVendor.Intel, IsMobile: false })
        {
            list.AddRange(["Limite PL1", "Limite PL2"]);
            if (cpu.Unlocked == true && board != false) list.Add("Ajuste de tensão (undervolt)");
        }

        if (list.Count > 0) list.Add("Curva das ventoinhas");
        return list;
    }

    /// <summary>Programa oficial do fabricante, quando ele atende este modelo.</summary>
    public static (string Name, string Url, string Note)? OfficialTool(CpuIdentity cpu) => cpu switch
    {
        { Vendor: CpuVendor.Amd, IsMobile: false, HasPbo: true } => ("Ryzen Master", RyzenMaster, "Programa gratuito da AMD. Faz Eco Mode, PBO e Curve Optimizer sem entrar na BIOS."),
        { Vendor: CpuVendor.Intel, Unlocked: true } => ("Intel XTU", IntelXtu, "Programa gratuito da Intel. Ele não funciona com a Integridade de Memória do Windows ligada; não desligue essa proteção para usá-lo, prefira a BIOS."),
        _ => null,
    };

    public static IReadOnlyList<GuideStep> Steps(CpuIdentity cpu, string board)
    {
        var name = board.Length > 0 ? board : "a sua placa-mãe";
        (string, string)[] steps =
        [
            ("Meça o ponto de partida", "Faça o benchmark completo na aba Benchmark. É com ele que a mudança será comparada."),
            ("Tenha o caminho de volta", $"No manual de {name}, localize o procedimento para limpar a CMOS (Clear CMOS). Se o PC não ligar depois de uma mudança, é ele que devolve os valores de fábrica. O T9Boost não consegue desfazer nada na BIOS."),
            ("Abra a BIOS", "Em Configurações do Windows > Sistema > Recuperação, use a Inicialização avançada e escolha Solução de Problemas > Opções Avançadas > Configurações de Firmware UEFI."),
            ("Encontre a opção", cpu.Vendor == CpuVendor.Amd
                ? "Procure pelos nomes Precision Boost Overdrive, Curve Optimizer ou Eco Mode. A posição muda com a versão da BIOS: siga o manual da placa e, se não encontrar, não mude outra coisa no lugar."
                : "Procure pelos nomes Long Duration e Short Duration Power Limit. A posição muda com a versão da BIOS: siga o manual da placa e, se não encontrar, não mude outra coisa no lugar."),
            ("Anote antes de mudar", "Fotografe a tela com o valor original e registre-o aqui embaixo."),
            ("Mude uma coisa só, e pouco", cpu.HasCurveOptimizer == true
                ? "Eco Mode é o caminho mais simples para reduzir o calor. No Curve Optimizer, comece com 5 negativo em todos os núcleos e avance de 5 em 5. Valores altos copiados da internet, como 30 negativo, travam muitos processadores."
                : "Prefira reduzir limites de consumo a mexer em tensão, e em passos pequenos. Não copie valores da internet: cada processador é diferente."),
            ("Volte e teste", "De novo no Windows, rode o teste de estabilidade por 30 minutos e o benchmark completo, e compare. Com qualquer erro, volte o passo anterior."),
        ];
        return [.. steps.Select((s, i) => new GuideStep(i + 1, s.Item1, s.Item2))];
    }
}
