namespace T9Boost.Core.Fans;

/// <summary>Programas que também mandam nas ventoinhas.</summary>
public static class FanConflicts
{
    private static readonly (string Process, string Name, bool Always)[] Known =
    [
        ("FanControl", "Fan Control", true), ("SpeedFan", "SpeedFan", true), ("ArgusMonitor", "Argus Monitor", true), ("SIV", "System Information Viewer", true), ("AsusFanControlService", "ASUS Fan Control", true), ("AISuite3", "ASUS AI Suite", true),
        ("GCC", "Gigabyte Control Center", false), ("ArmouryCrate", "Armoury Crate", false), ("MSI Center", "MSI Center", false), ("DragonCenter", "Dragon Center", false),
    ];

    /// <param name="Blocks">Controla as ventoinhas sempre que está aberto. Os outros só se o recurso deles estiver em uso, o que a releitura percebe.</param>
    public sealed record Conflict(string Name, bool Blocks);

    public static IReadOnlyList<Conflict> Find(IEnumerable<string> processes)
    {
        var running = processes.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. Known.Where(k => running.Contains(k.Process)).Select(k => new Conflict(k.Name, k.Always))];
    }
}

/// <summary>Rotação medida em cada velocidade pedida.</summary>
public sealed record FanTestResult(string Name, IReadOnlyList<(double Percent, double? Rpm)> Steps)
{
    public string Text
    {
        get
        {
            var read = Steps.Where(s => s.Rpm is not null).ToList();
            if (read.Count == 0) return "Este conector não informa a rotação.";
            if (read.All(s => s.Rpm == 0)) return "Nenhuma rotação foi lida. O conector pode estar vazio ou a ventoinha não informar a rotação.";
            if (read.Count < 2) return "Só a velocidade máxima foi testada, porque o processador estava quente.";
            return Responds ? "Sua ventoinha está respondendo normalmente." : "A ventoinha não apresentou aumento de rotação após o comando.";
        }
    }

    public bool Responds => Steps.Where(s => s.Rpm > 0).ToList() is { Count: > 1 } read && read[^1].Rpm >= read[0].Rpm * 1.1;

    /// <summary>
    /// Velocidades que podem ser testadas agora. Perto do limite só se aumenta: nenhuma ventoinha é desacelerada com o processador quente.
    /// </summary>
    public static IReadOnlyList<double> Allowed(double celsius, double limit, double current) => (limit - celsius) switch
    {
        >= 25 => new double[] { 50, 75, 100 }, >= 12 => new double[] { 50, 75, 100 }.Where(s => s >= current || s == 100).ToArray(), _ => new double[] { 100 },
    };
}

public enum FindingKind
{
    Information,
    Good,
    Attention,
    Hot,
    Critical,
}

public sealed record CoolingFinding(FindingKind Kind, string Text);

/// <param name="Temperature">Média do último minuto.</param>
/// <param name="ProcessorRpm">Rotação da ventoinha do processador.</param>
public sealed record CoolingView(double? Temperature, double? Load, double? Limit, double? ProcessorRpm, CoolingStatus? Status)
{
    public IReadOnlyList<FanTestResult> Tests { get; init; } = [];
    public IReadOnlyList<FanConflicts.Conflict> Conflicts { get; init; } = [];
    public Func<FanStatus, string> NameOf { get; init; } = f => f.Name;
}

/// <summary>Diagnóstico da refrigeração. O que os sensores não provam aparece como possibilidade a verificar.</summary>
public static class FanAdvisor
{
    public const string CoolingNotEnough = "A refrigeração atual não está conseguindo controlar adequadamente a temperatura do processador. Verifique o cooler, a pasta térmica e a circulação de ar.";

    /// <summary>Faixas em relação ao limite do modelo. Em um limite de 90 °C: até 60, 75, 84 e 89 °C.</summary>
    public static (FindingKind Kind, string Text) Classify(double celsius, double limit) => Math.Round(limit - celsius) switch
    {
        >= 30 => (FindingKind.Good, "Temperatura baixa"), >= 15 => (FindingKind.Good, "Temperatura moderada"), > 5 => (FindingKind.Attention, "Temperatura elevada"), > 0 => (FindingKind.Hot, "Atenção térmica"), _ => (FindingKind.Critical, "No limite de operação"),
    };

    /// <summary>Risco térmico: nenhum ajuste que aumente o calor deve ser aplicado agora.</summary>
    public static bool IsAtRisk(double? celsius, double? limit) => celsius is { } c && limit is { } l && l - c <= 5;

    public static IReadOnlyList<CoolingFinding> Evaluate(CoolingView v)
    {
        List<CoolingFinding> found = [];
        var controlled = v.Status?.Fans.Where(f => f.State == FanState.Controlled).ToList() ?? [];
        var atMaximum = controlled.Count > 0 && controlled.All(f => f.Percent >= 97);
        if (v.Temperature is { } celsius && v.Limit is { } limit)
        {
            var margin = limit - celsius;
            var light = v.Load < 30;
            if (v.Status?.IsOverwhelmed == true) found.Add(new(FindingKind.Critical, CoolingNotEnough));
            else if (light && margin <= 20)
                found.Add(new(margin <= 5 ? FindingKind.Critical : FindingKind.Hot, "Temperatura anormalmente elevada para a atividade atual. Verifique a velocidade da ventoinha e o sistema de refrigeração."));
            else if (margin <= 5) found.Add(new(FindingKind.Hot, "O processador está perto do limite térmico com uso alto."));
            else if (margin <= 15) found.Add(new(FindingKind.Attention, "A temperatura está elevada, mas ainda abaixo da faixa de atenção."));
            else found.Add(new(FindingKind.Good, "A temperatura está adequada para o uso atual."));
            if (margin <= 15 && atMaximum)
            {
                if (v.Status?.IsOverwhelmed != true) found.Add(new(FindingKind.Hot, "A temperatura permanece elevada mesmo com a ventoinha em velocidade máxima."));
                found.Add(new(FindingKind.Information, "Verifique a instalação física do cooler. Encaixe, contato, pasta térmica, poeira, circulação de ar e capacidade do cooler são possibilidades: os sensores não dizem qual delas é."));
            }
        }
        else found.Add(new(FindingKind.Information, v.Temperature is null ? "A temperatura do processador não está sendo lida." : "O limite térmico deste processador não está entre os confirmados, por isso a temperatura não é classificada."));

        foreach (var conflict in v.Conflicts)
            found.Add(new(conflict.Blocks ? FindingKind.Attention : FindingKind.Information, conflict.Blocks ? $"{conflict.Name} está aberto e também controla as ventoinhas. Feche-o para usar o controle do T9Boost." : $"{conflict.Name} está aberto. Se o controle de ventoinhas dele estiver ligado, os dois vão disputar."));
        foreach (var test in v.Tests) found.Add(new(test.Responds ? FindingKind.Good : FindingKind.Attention, $"{test.Name}: {test.Text}"));

        if (v.Status is not { } status)
        {
            if (v.ProcessorRpm == 0) found.Add(new(FindingKind.Attention, "A ventoinha do processador informa 0 RPM. Confira se ela está girando: alguns coolers param em repouso ou usam outro conector."));
            return found;
        }

        if (status.Fans.Count == 0) found.Add(new(FindingKind.Information, "O T9Boost não reconheceu o controlador de ventoinhas desta placa-mãe. A configuração pode ser feita diretamente na BIOS."));
        foreach (var fan in status.Fans)
        {
            var name = v.NameOf(fan);
            var text = fan.State switch
            {
                FanState.Stopped => (FindingKind.Critical, $"{name}: girava e parou, mesmo em 100%. Confira o cabo e se algo está travando as pás."),
                FanState.Refused => (FindingKind.Attention, $"{name}: o valor pedido não se mantém. Outro programa ou a própria placa-mãe está no controle. A configuração pode precisar ser alterada diretamente na BIOS."),
                FanState.Unrestored => (FindingKind.Attention, $"{name}: a devolução à BIOS não pôde ser confirmada, então ela ficou em 100%. Reiniciar o PC devolve o controle."),
                FanState.ReadOnly when fan.Rpm > 0 => (FindingKind.Information, $"{name}: este canal permite monitoramento, mas não controle pelo Windows."),
                FanState.Controlled when fan.Response == FanResponse.Flat && fan.Rpm > 0 => (FindingKind.Attention, $"{name}: a ventoinha não apresentou aumento de rotação após o comando."),
                FanState.Controlled when fan.IsSlow => (FindingKind.Attention, $"{name}: a rotação caiu bastante sem o T9Boost pedir. Verifique poeira e o cabo."),
                _ => ((FindingKind, string)?)null,
            };
            if (text is { } t) found.Add(new(t.Item1, t.Item2));
        }

        return found;
    }
}

/// <summary>Avisos do Fan Boost: cada situação é avisada uma vez e só volta a ser depois de resolvida.</summary>
public sealed class CoolingAlerts
{
    private static readonly TimeSpan Quiet = TimeSpan.FromMinutes(10);
    private readonly HashSet<string> _active = [];
    private readonly Dictionary<string, DateTime> _said = [];

    public IReadOnlyList<string> Update(CoolingStatus status, Func<FanStatus, string> name, DateTime now)
    {
        Dictionary<string, string> current = [];
        if (status.Stopped is { } reason) current["parada"] = reason;
        if (status.IsOverwhelmed) current["insuficiente"] = FanAdvisor.CoolingNotEnough;
        foreach (var fan in status.Fans)
            switch (fan.State)
            {
                case FanState.Stopped: current["parou" + fan.Id] = $"{name(fan)} parou de girar mesmo em 100%. Confira o cabo da ventoinha."; break;
                case FanState.Refused: current["recusou" + fan.Id] = $"{name(fan)} não aceitou o controle e voltou para a BIOS."; break;
                case FanState.Unrestored: current["preso" + fan.Id] = $"{name(fan)} ficou em 100% porque a BIOS não reassumiu. Reiniciar o PC resolve."; break;
                case FanState.Controlled when fan.IsSlow: current["lenta" + fan.Id] = $"{name(fan)} está girando bem menos do que o normal."; break;
            }

        _active.RemoveWhere(k => !current.ContainsKey(k));
        List<string> result = [];
        foreach (var (key, text) in current)
        {
            if (!_active.Add(key) || _said.TryGetValue(key, out var last) && now - last < Quiet) continue;
            _said[key] = now;
            result.Add(text);
        }

        return result;
    }
}

/// <summary>Troca para o perfil Jogos durante a partida e volta ao anterior quando o computador esfria.</summary>
public sealed class GamingCooling
{
    private static readonly TimeSpan Longest = TimeSpan.FromMinutes(30);
    private FanProfile? _previous;
    private DateTime? _closed;

    /// <summary>Perfil a retomar no fim; nulo fora de uma partida.</summary>
    public FanProfile? Previous => _previous;

    /// <summary>O usuário escolheu outro perfil: a escolha dele vale.</summary>
    public void Cancel() => (_previous, _closed) = (null, null);

    /// <returns>Perfil a aplicar agora, ou nulo se nada muda.</returns>
    public FanProfile? Update(bool playing, FanProfile current, TimeSpan keep, double? celsius, double? limit, DateTime now)
    {
        if (playing)
        {
            _closed = null;
            if (_previous is not null || current is FanProfile.Gaming) return null;
            _previous = current;
            return FanProfile.Gaming;
        }

        if (_previous is not { } previous) return null;
        _closed ??= now;
        var elapsed = now - _closed.Value;
        var safe = celsius is { } c && c <= (limit ?? 90) - 25;
        if (elapsed < keep || !safe && elapsed < Longest) return null;
        Cancel();
        return previous;
    }
}
