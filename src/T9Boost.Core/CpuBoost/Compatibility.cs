using T9Boost.Core.Diagnostics;

namespace T9Boost.Core.CpuBoost;

public enum SupportLevel
{
    Available,
    Limited,
    RequiresBios,
    RequiresOfficialTool,
    NotSupported,
    Unknown,
}

public sealed record Capability(string Name, SupportLevel Level, string Explanation)
{
    public string LevelText => Level switch
    {
        SupportLevel.Available => "Disponível", SupportLevel.Limited => "Disponível com limitações", SupportLevel.RequiresBios => "Requer configuração na BIOS",
        SupportLevel.RequiresOfficialTool => "Requer ferramenta oficial", SupportLevel.NotSupported => "Não suportado", _ => "Não foi possível verificar",
    };
}

/// <summary>Tudo o que decide se um recurso existe neste computador.</summary>
/// <param name="ReaderRunning">O leitor administrativo de sensores está em funcionamento.</param>
/// <param name="SupportedSettings">Configurações de energia que o Windows aceitou ler no plano atual.</param>
public sealed record CompatibilityInput(CpuIdentity Cpu, string? Chipset, LiveSample? Sample, bool ReaderRunning, IReadOnlySet<PowerSetting> SupportedSettings)
{
    /// <summary>Situação das ventoinhas, quando o Fan Boost está ativo.</summary>
    public Fans.CoolingStatus? Cooling { get; init; }
}

/// <summary>Matriz calculada para este computador. Nenhum recurso é prometido só porque outro modelo da mesma marca o tem.</summary>
public static class Compatibility
{
    public static IReadOnlyList<Capability> Build(CompatibilityInput input)
    {
        var (cpu, chipset, sample, reader, settings) = input;
        List<Capability> list =
        [
            settings.Contains(PowerSetting.MaximumState)
                ? new("Perfis de energia", settings.Contains(PowerSetting.BoostMode) ? SupportLevel.Available : SupportLevel.Limited, settings.Contains(PowerSetting.BoostMode) ? "Aplicados pelo Windows, com efeito na hora e sem reiniciar." : "O Windows não oferece o controle do turbo neste computador; os demais ajustes funcionam.")
                : new("Perfis de energia", SupportLevel.NotSupported, "O Windows não oferece essas configurações neste computador."),
            Sensor("Temperatura do processador", sample?.CpuTemperature, reader),
            Sensor("Consumo e tensão", sample?.CpuWatts ?? sample?.CpuVolts, reader),
            Sensor("Frequência efetiva", sample?.CpuEffectiveMhz, reader),
            sample is { Fans.Count: > 0 } ? new("Leitura das ventoinhas", SupportLevel.Available, "Informada pela placa-mãe.")
                : reader ? new("Leitura das ventoinhas", SupportLevel.NotSupported, "O leitor não reconheceu os sensores desta placa-mãe.") : NeedsReader("Leitura das ventoinhas"),
            FanControl(input.Cooling),
        ];
        list.AddRange(cpu.Vendor switch { CpuVendor.Amd => Amd(cpu, chipset), CpuVendor.Intel => Intel(cpu, chipset), _ => [new("Ajustes avançados", SupportLevel.Unknown, "Este processador não foi reconhecido.")] });
        return list;
    }

    private static Capability FanControl(Fans.CoolingStatus? cooling)
    {
        const string name = "Controle das ventoinhas";
        if (cooling is null) return new(name, SupportLevel.Unknown, "Ative o Fan Boost para verificar.");
        if (cooling.Fans.Any(f => f.State == Fans.FanState.Controlled)) return new(name, SupportLevel.Available, "Comandos conferidos por releitura neste computador.");
        if (cooling.Fans.Any(f => f.State == Fans.FanState.Refused)) return new(name, SupportLevel.RequiresBios, "A placa-mãe não manteve o valor pedido pelo Windows.");
        return cooling.Fans.Any(f => f.State is not Fans.FanState.ReadOnly) ? new(name, SupportLevel.Limited, "O controlador é conhecido. A confirmação vem ao aplicar um perfil.") : new(name, SupportLevel.RequiresBios, "Este controlador só permite leitura pelo Windows.");
    }

    private static IEnumerable<Capability> Amd(CpuIdentity cpu, string? chipset)
    {
        var board = Chipsets.AllowsOverclock(chipset, CpuVendor.Amd);
        if (cpu.IsMobile)
        {
            yield return new("Ajustes avançados AMD", SupportLevel.NotSupported, "Em notebooks, os limites são definidos pelo fabricante do computador.");
            yield break;
        }

        const string tool = "Pela BIOS ou pelo Ryzen Master, o programa oficial da AMD. A AMD não publica uma forma de outro programa fazer isso.";
        yield return cpu.HasEcoMode switch { true => new("Eco Mode da AMD", SupportLevel.RequiresOfficialTool, tool), _ => Unconfirmed("Eco Mode da AMD") };
        yield return cpu.HasPbo switch
        {
            true when board == false => new("Precision Boost Overdrive", SupportLevel.NotSupported, $"O chipset {chipset} não permite."),
            true => new("Precision Boost Overdrive", SupportLevel.RequiresBios, tool), false => new("Precision Boost Overdrive", SupportLevel.NotSupported, "A AMD não libera neste modelo."), _ => Unconfirmed("Precision Boost Overdrive"),
        };
        yield return cpu.HasCurveOptimizer switch
        {
            true when board == false => new("Curve Optimizer (undervolt)", SupportLevel.NotSupported, $"O chipset {chipset} não permite."),
            true => new("Curve Optimizer (undervolt)", SupportLevel.RequiresBios, tool), false => new("Curve Optimizer (undervolt)", SupportLevel.NotSupported, "Existe a partir dos Ryzen série 5000."), _ => Unconfirmed("Curve Optimizer (undervolt)"),
        };
        yield return cpu.HasPbo == true && board != false ? new("Limites PPT, TDC e EDC", SupportLevel.RequiresBios, tool) : new("Limites PPT, TDC e EDC", SupportLevel.Unknown, "Depende do modelo e da placa-mãe.");
        yield return (cpu.Unlocked, board) switch
        {
            (false, _) => new("Overclock manual", SupportLevel.NotSupported, "A AMD não libera neste modelo."), (_, false) => new("Overclock manual", SupportLevel.NotSupported, $"O chipset {chipset} não permite."),
            (true, true) => new("Overclock manual", SupportLevel.RequiresBios, "Possível, mas não recomendado aqui: aumenta o calor e, em modelos com turbo alto, pode reduzir o desempenho em jogos."), _ => Unconfirmed("Overclock manual"),
        };
    }

    private static IEnumerable<Capability> Intel(CpuIdentity cpu, string? chipset)
    {
        var board = Chipsets.AllowsOverclock(chipset, CpuVendor.Intel);
        yield return cpu.Unlocked switch
        {
            true => new("Undervolt", SupportLevel.RequiresOfficialTool, "Pelo Intel XTU ou pela BIOS, se o fabricante da placa não tiver bloqueado."),
            false => new("Undervolt", SupportLevel.NotSupported, "Este modelo não é da linha desbloqueada."), _ => Unconfirmed("Undervolt"),
        };
        yield return cpu.IsMobile ? new("Limites PL1 e PL2", SupportLevel.Unknown, "Em notebooks, o fabricante define e pode bloquear.") : new("Limites PL1 e PL2", SupportLevel.RequiresBios, "Pela BIOS da placa-mãe, quando ela oferecer.");
        yield return (cpu.Unlocked, board) switch
        {
            (false, _) => new("Overclock manual", SupportLevel.NotSupported, "O multiplicador deste modelo é travado."), (_, false) => new("Overclock manual", SupportLevel.NotSupported, $"O chipset {chipset} não permite."),
            (true, _) => new("Overclock manual", SupportLevel.RequiresOfficialTool, "Pelo Intel XTU ou pela BIOS. Aumenta o calor."), _ => Unconfirmed("Overclock manual"),
        };
    }

    private static Capability Unconfirmed(string name) => new(name, SupportLevel.Unknown, "Este modelo não está entre os confirmados.");
    private static Capability NeedsReader(string name) => new(name, SupportLevel.Unknown, "Ative a leitura da temperatura para verificar.");
    private static Capability Sensor(string name, double? value, bool reader) => value is not null ? new(name, SupportLevel.Available, "Lida agora neste computador.")
        : reader ? new(name, SupportLevel.NotSupported, "O leitor está ativo, mas o processador não informou.") : NeedsReader(name);
}
