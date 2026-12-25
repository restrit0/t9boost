using System.Text.Json;
using System.Text.Json.Serialization;

namespace T9Boost.Core.Fans;

/// <summary>Função e nomes das ventoinhas. O nome do conector não prova onde a peça está: o lugar quem diz é o usuário.</summary>
public static class FanNames
{
    /// <summary>Nome sugerido que faz o T9Boost tratar o conector como bomba, que nunca é alterada.</summary>
    public const string WaterCooler = "Water cooler";

    public static IReadOnlyList<string> Suggestions { get; } = ["Cooler do processador", "Fan traseira", "Fan frontal superior", "Fan frontal inferior", "Fan superior", WaterCooler];

    public static FanRole RoleOf(string name) =>
        name.Contains("pump", StringComparison.OrdinalIgnoreCase) || name.Contains("AIO", StringComparison.Ordinal) || name.Contains("bomba", StringComparison.OrdinalIgnoreCase) || name.Contains("water", StringComparison.OrdinalIgnoreCase) ? FanRole.Pump
        : name.Contains("CPU", StringComparison.OrdinalIgnoreCase) ? FanRole.Processor : FanRole.Case;

    /// <summary>O nome dado pelo usuário só pode tornar o tratamento mais cuidadoso.</summary>
    public static FanRole RoleOf(string name, string? label) => (RoleOf(name), RoleOf(label ?? "")) switch
    {
        (FanRole.Pump, _) or (_, FanRole.Pump) => FanRole.Pump, (FanRole.Processor, _) => FanRole.Processor, _ when label?.Contains("processador", StringComparison.OrdinalIgnoreCase) == true => FanRole.Processor, _ => FanRole.Case,
    };
}

/// <param name="Id">Identificador do conector no controlador da placa-mãe.</param>
/// <param name="Managed">Falso deixa este conector sempre com a BIOS.</param>
/// <param name="Curve">Curva do perfil personalizado; nula usa a curva inicial.</param>
public sealed record FanPreference(string Id, string Label = "", bool Managed = true, FanSource? Source = null, FanCurve? Curve = null);

/// <summary>Perfil personalizado guardado pelo usuário. É também o conteúdo do arquivo exportado.</summary>
public sealed record SavedFanProfile(string Name, IReadOnlyList<FanPreference> Fans, bool Smart, int SlowDownSeconds);

/// <summary>Preferências do Fan Boost. O controle em si nunca é retomado sozinho: ele exige a autorização do Windows.</summary>
public sealed record FanSettings
{
    public FanProfile Profile { get; init; } = FanProfile.Balanced;
    public IReadOnlyList<FanPreference> Fans { get; init; } = [];

    /// <summary>Regras do Smart Cooling somadas à curva.</summary>
    public bool Smart { get; init; } = true;

    /// <summary>Espera antes de desacelerar, para não oscilar.</summary>
    public int SlowDownSeconds { get; init; } = 8;

    /// <summary>Troca para o perfil Jogos ao abrir um jogo, com o controle já ativo.</summary>
    public bool GamingCooling { get; init; }

    /// <summary>Resfriamento reforçado depois de fechar o jogo.</summary>
    public int GamingMinutes { get; init; } = 3;

    /// <summary>Duração do Turbo; zero mantém até desligar.</summary>
    public int TurboMinutes { get; init; } = 15;

    /// <summary>O usuário já leu e aceitou o aviso sobre bombas e o controle pelo Windows.</summary>
    public bool Accepted { get; init; }
    public IReadOnlyList<SavedFanProfile> Saved { get; init; } = [];

    public FanPreference Of(string id) => Fans.FirstOrDefault(f => f.Id == id) ?? new(id);
    public FanSettings With(FanPreference fan) => this with { Fans = [.. Fans.Where(f => f.Id != fan.Id), fan] };

    /// <summary>Ventoinhas que o T9Boost pode controlar neste computador.</summary>
    public IReadOnlyList<FanStatus> Managed(IEnumerable<FanStatus> fans) => [.. fans.Where(f => f.State != FanState.ReadOnly && Of(f.Id) is { Managed: true } own && FanNames.RoleOf(f.Name, own.Label) != FanRole.Pump)];

    /// <summary>
    /// Pedidos que levam uma mudança de preferência ao que já está em vigor. Uma ventoinha retirada, ou marcada como bomba, é solta na
    /// hora, inclusive no meio do Turbo ou quando era a última.
    /// </summary>
    public IReadOnlyList<FanCommand> Update(CoolingStatus status, double? limit, DateTime nowUtc)
    {
        List<FanCommand> commands = [];
        if (status.Profile != FanProfile.Bios) commands.Add(PlanFor(status.Profile, status.Fans, limit) is { } plan ? new(FanRequest.Plan) { Plan = plan } : new(FanRequest.Release));
        if (!status.IsTurbo) return commands;
        var fans = Managed(status.Fans).Select(f => f.Id).ToList();
        if (fans.Count == 0) commands.Add(new(FanRequest.EndTurbo));
        else commands.Add(new(FanRequest.Turbo) { Fans = fans, Minutes = status.TurboUntilUtc is { } until ? Math.Max(1, (int)Math.Ceiling((until - nowUtc).TotalMinutes)) : null });
        return commands;
    }

    /// <returns>Nulo no perfil da BIOS ou sem nenhuma ventoinha para controlar.</returns>
    public FanPlan? PlanFor(FanProfile profile, IEnumerable<FanStatus> fans, double? limit)
    {
        if (profile == FanProfile.Bios) return null;
        var list = Managed(fans).Select(f =>
        {
            var own = Of(f.Id);
            var role = FanNames.RoleOf(f.Name, own.Label);
            // Só a ventoinha do gabinete ajuda a placa de vídeo; o cooler do processador segue o processador.
            var source = profile == FanProfile.Custom && own.Source is { } chosen ? chosen : role == FanRole.Processor ? FanSource.Processor : FanSource.Hottest;
            return new FanAssignment(f.Id, role, source, profile == FanProfile.Custom && own.Curve is { } curve && curve.Problem(role, limit) is null ? curve : FanCurve.For(profile, role, limit));
        }).ToList();
        return list.Count == 0 ? null : new(profile, list, Smart, Math.Clamp(SlowDownSeconds, 0, 60));
    }
}

[JsonSerializable(typeof(SavedFanProfile))]
[JsonSourceGenerationOptions(UseStringEnumConverter = true, WriteIndented = true)]
internal sealed partial class FanJson : JsonSerializerContext;

public static class FanProfileFile
{
    public const int MaximumLength = 64 * 1024;

    public static string Export(SavedFanProfile profile) => JsonSerializer.Serialize(profile, FanJson.Default.SavedFanProfile);

    /// <summary>Confere tudo antes de aceitar: um arquivo de fora não pode trazer uma curva que deixe o processador sem ventilação.</summary>
    /// <param name="known">Conectores deste computador, com a função de cada um.</param>
    /// <exception cref="InvalidDataException">Com o motivo pronto para o usuário.</exception>
    public static SavedFanProfile Import(string json, IReadOnlyDictionary<string, FanRole> known, double? limit)
    {
        SavedFanProfile? profile;
        try
        {
            profile = json.Length > MaximumLength ? null : JsonSerializer.Deserialize(json, FanJson.Default.SavedFanProfile);
        }
        catch (JsonException)
        {
            profile = null;
        }

        if (profile is not { Fans: not null, Name: not null } || profile.Fans.Any(f => f?.Id is null || f.Curve is { Points: null } || f.Curve?.Points.Any(p => p is null) == true || f.Source is { } s && !Enum.IsDefined(s))) throw new InvalidDataException("Este arquivo não é um perfil do Fan Boost.");
        var fans = profile.Fans.Where(f => known.ContainsKey(f.Id)).DistinctBy(f => f.Id).ToList();
        if (fans.Count == 0) throw new InvalidDataException("Este perfil é de outra placa-mãe: nenhum conector dele existe aqui.");
        foreach (var fan in fans)
            if (fan.Curve?.Problem(known[fan.Id], limit) is { } problem) throw new InvalidDataException($"O perfil tem uma curva que não é segura. {problem}");
        var name = new string([.. profile.Name.Where(c => !char.IsControl(c)).Take(40)]).Trim();
        return new(name.Length > 0 ? name : "Importado", [.. fans.Select(f => f with { Label = new([.. (f.Label ?? "").Where(c => !char.IsControl(c)).Take(40)]) })], profile.Smart, Math.Clamp(profile.SlowDownSeconds, 0, 60));
    }
}
