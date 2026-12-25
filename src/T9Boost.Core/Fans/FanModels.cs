namespace T9Boost.Core.Fans;

/// <param name="Rpm">Rotação; zero é uma leitura de parada e nulo é ausência de leitura.</param>
/// <param name="Percent">Controle em vigor; nulo quando a placa-mãe está no automático e não o informa.</param>
public sealed record FanChannel(string Id, string Name, double? Rpm, double? Percent, bool CanControl);

/// <summary>Um provedor de hardware. Declara o que sabe fazer em vez de prometer o que a placa não confirma.</summary>
public interface IFanHardware
{
    /// <summary>Controlador que atende as ventoinhas, para exibição.</summary>
    string Chip { get; }

    /// <summary>A leitura distingue o automático da BIOS do controle por programa. Sem isso, a devolução não pode ser confirmada.</summary>
    bool ReportsMode { get; }

    IReadOnlyList<FanChannel> Read();

    /// <summary>Pede uma velocidade. O resultado só vale depois de relido.</summary>
    void Write(string id, double percent);

    /// <summary>Devolve o conector ao estado de antes do primeiro pedido.</summary>
    void Restore(string id);
}

public sealed record FanAssignment(string Id, FanRole Role, FanSource Source, FanCurve Curve);

public sealed record FanPlan(FanProfile Profile, IReadOnlyList<FanAssignment> Fans, bool Smart, int SlowDownSeconds)
{
    /// <summary>Conferido dos dois lados do canal administrativo.</summary>
    public string? Problem(double? limit)
    {
        if (!Enum.IsDefined(Profile) || Profile == FanProfile.Bios || Fans is not { Count: > 0 and <= 32 }) return "Perfil de ventilação inválido.";
        if (SlowDownSeconds is < 0 or > 60 || Fans.DistinctBy(f => f.Id).Count() != Fans.Count) return "Perfil de ventilação inválido.";
        if (Fans.Any(f => !Enum.IsDefined(f.Role) || !Enum.IsDefined(f.Source) || f.Curve?.Points is null)) return "Perfil de ventilação inválido.";
        if (Fans.Any(f => f.Role == FanRole.Pump)) return "A bomba do water cooler não é alterada pelo T9Boost.";
        return Fans.Select(f => f.Curve.Problem(f.Role, limit)).FirstOrDefault(p => p is not null);
    }
}

public enum FanRequest
{
    Plan,

    /// <summary>Devolve tudo à BIOS.</summary>
    Release,
    Turbo,
    EndTurbo,
    Test,
    EndTest,

    /// <summary>Temperatura da placa de vídeo, que o processo administrativo não lê.</summary>
    Graphics,
}

/// <summary>Pedido que atravessa o canal administrativo. Só números e listas fechadas; o que não confere é recusado.</summary>
public sealed record FanCommand(FanRequest Request)
{
    public FanPlan? Plan { get; init; }
    public IReadOnlyList<string>? Fans { get; init; }

    /// <summary>Duração do Turbo; nulo mantém até o usuário desligar.</summary>
    public int? Minutes { get; init; }
    public double? Value { get; init; }

    public bool IsValid(double? limit) => Enum.IsDefined(Request) && Request switch
    {
        FanRequest.Plan => Plan is not null && Plan.Problem(limit) is null,
        FanRequest.Turbo => Fans is { Count: > 0 and <= 32 } && Minutes is null or > 0 and <= 240,
        FanRequest.Test => Fans is { Count: > 0 and <= 32 } && Value is >= FanEngine.MinimumTest and <= 100,
        FanRequest.Graphics => Value is > 0 and < 130,
        _ => true,
    };
}

public enum FanState
{
    /// <summary>Quem controla é a placa-mãe.</summary>
    Automatic,

    /// <summary>Pedido feito, ainda não confirmado pela releitura.</summary>
    Applying,

    /// <summary>A releitura confirmou o valor pedido.</summary>
    Controlled,
    ReadOnly,

    /// <summary>O conector informa zero: vazio, ventoinha parada de propósito ou com problema.</summary>
    NoRotation,

    /// <summary>Girava, recebeu velocidade e parou.</summary>
    Stopped,

    /// <summary>O valor pedido não se mantém: outro programa ou a própria placa o troca.</summary>
    Refused,

    /// <summary>A devolução à BIOS não pôde ser confirmada; a ventoinha ficou em 100%.</summary>
    Unrestored,
}

public enum FanResponse
{
    None,
    Waiting,
    Rose,

    /// <summary>Já estava perto do máximo quando o Turbo começou.</summary>
    AlreadyFast,
    Flat,
}

public sealed record FanStatus(string Id, string Name, double? Rpm, double? Percent, double? Requested, FanState State, FanResponse Response = FanResponse.None, double? RpmBefore = null, bool IsSlow = false);

/// <param name="TurboUntilUtc">Fim do Turbo; nulo com <paramref name="IsTurbo"/> significa até desligar.</param>
/// <param name="IsOverwhelmed">Tudo em 100% e, ainda assim, perto do limite.</param>
public sealed record CoolingStatus(string Chip, FanProfile Profile, bool IsTurbo, DateTime? TurboUntilUtc, IReadOnlyList<FanStatus> Fans)
{
    public bool IsProtecting { get; init; }
    public bool IsOverwhelmed { get; init; }

    /// <summary>O controle parou sozinho, com o motivo pronto para o usuário.</summary>
    public string? Stopped { get; init; }

    public bool IsControlling => Fans.Any(f => f.State is FanState.Applying or FanState.Controlled or FanState.Stopped);
}

/// <param name="Limit">Limite térmico confirmado do modelo.</param>
public readonly record struct CoolingInput(double? Processor, double? Board = null, double? Graphics = null, double? Load = null, double? Watts = null, double? Limit = null);
