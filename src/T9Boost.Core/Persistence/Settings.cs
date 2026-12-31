using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using T9Boost.Core.Files;
using T9Boost.Core.Performance;

namespace T9Boost.Core.Persistence;

public enum UpdateMode
{
    /// <summary>Não consulta o GitHub sem ação do usuário.</summary>
    Manual,

    /// <summary>Verifica e avisa; baixa e instala somente quando o usuário pedir.</summary>
    Notify,

    /// <summary>Verifica, baixa e valida em segundo plano; pergunta antes de instalar.</summary>
    Download,
}

/// <summary>Preferências do usuário. Os padrões são sempre os mais conservadores.</summary>
public sealed record AppSettings
{
    public bool OnboardingCompleted { get; init; }
    public bool LightTheme { get; init; }
    public bool SidebarCollapsed { get; init; }
    public bool MinimizeToTray { get; init; } = true;
    public bool SimulationMode { get; init; }

    /// <summary>Pastas pessoais autorizadas para análise de arquivos antigos e duplicatas.</summary>
    public IReadOnlyList<string> AuthorizedFolders { get; init; } = [];

    public int InactivityMonths { get; init; } = 5;

    /// <summary>Quando maior que zero, substitui o período em meses.</summary>
    public int InactivityDays { get; init; }

    public string QuarantineRoot { get; init; } = "";
    public int QuarantineRetentionDays { get; init; } = 30;
    public int QuarantineLimitGb { get; init; } = 200;

    /// <summary>Última escolha ao apagar arquivos pessoais: guardar na quarentena ou apagar de vez.</summary>
    public bool KeepInQuarantine { get; init; } = true;

    /// <summary>Resultados da análise que o usuário pediu para não ver mais. Não protege o arquivo: só o tira da lista.</summary>
    public IReadOnlyList<string> IgnoredItems { get; init; } = [];

    /// <summary>Exclusão definitiva ao fim do prazo. Só existe se for ligada explicitamente.</summary>
    public bool PurgeExpiredAutomatically { get; init; }

    /// <summary>Regras de limpeza autorizadas para a limpeza com um clique. Nulo = padrões seguros.</summary>
    public IReadOnlyList<string>? CleaningRules { get; init; }

    /// <summary>Revisão dos padrões de limpeza em que a seleção foi salva.</summary>
    public int CleaningRulesRevision { get; init; }

    public UpdateMode UpdateMode { get; init; } = UpdateMode.Notify;
    public bool IncludePreReleases { get; init; } = true;
    public string? SkippedVersion { get; init; }

    /// <summary>Revisão do padrão de inicialização com o Windows já aplicada. Impede que ele volte depois de desligado.</summary>
    public int StartupRevision { get; init; }

    public OverlaySettings Overlay { get; init; } = new();
    public PlacementSettings Placement { get; init; } = new();
    public Glass.GlassSettings Glass { get; init; } = new();
    public Fans.FanSettings Fans { get; init; } = new();
    public Widgets.DesktopSettings Desktop { get; init; } = new();
    public Cursors.CursorSettings Cursor { get; init; } = new();
    public StartMenu.StartMenuSettings StartMenu { get; init; } = new();
    public Cs2.Cs2Settings Cs2 { get; init; } = new();
    public GpuBoost.GpuBoostSettings Gpu { get; init; } = new();

    /// <summary>Executáveis que o usuário marcou como jogo ou como "não é um jogo".</summary>
    public IReadOnlyList<string> AddedGames { get; init; } = [];
    public IReadOnlyList<string> IgnoredGames { get; init; } = [];

    public const int CurrentStartupRevision = 1;

    /// <summary>
    /// Quem já usava o T9Boost passa, uma única vez, a iniciá-lo com o Windows para o painel aparecer sozinho. Em uma instalação nova,
    /// quem decide é a opção do instalador. Um registro existente, mesmo desativado no Gerenciador de Tarefas, é escolha do usuário.
    /// </summary>
    public bool ShouldStartWithWindows(bool alreadyRegistered) =>
        StartupRevision < CurrentStartupRevision && OnboardingCompleted && !alreadyRegistered && Overlay is { Enabled: true, OpenWithWindows: true };

    public DateTime CutoffUtc(DateTime nowUtc) => InactivityDays > 0 ? nowUtc.AddDays(-InactivityDays) : nowUtc.AddMonths(-Math.Max(1, InactivityMonths));
}

[JsonSerializable(typeof(AppSettings))]
[JsonSourceGenerationOptions(UseStringEnumConverter = true)]
internal sealed partial class SettingsJson : JsonSerializerContext;

public sealed class SettingsStore(Database database)
{
    private AppSettings? _current;

    public event Action<AppSettings>? Changed;

    public AppSettings Current => _current ??= Load();

    public void Update(Func<AppSettings, AppSettings> change)
    {
        var next = change(Current);
        database.Execute("INSERT INTO settings(key, value) VALUES('app', $v) ON CONFLICT(key) DO UPDATE SET value=$v",
            ("$v", JsonSerializer.Serialize(next, SettingsJson.Default.AppSettings)));
        _current = next;
        Changed?.Invoke(next);
    }

    private AppSettings Load()
    {
        var json = database.Query("SELECT value FROM settings WHERE key='app'", r => r.GetString(0)).FirstOrDefault();
        if (json is null) return new AppSettings();
        try
        {
            // O leitor gerado preenche com zero ou nulo o que falta no texto, e não com o padrão da classe. Por isso as preferências
            // gravadas são aplicadas sobre os padrões desta versão: uma opção criada em uma atualização nasce com o valor certo.
            var merged = JsonSerializer.SerializeToNode(new AppSettings(), SettingsJson.Default.AppSettings)!.AsObject();
            Apply(merged, JsonNode.Parse(json) as JsonObject ?? []);
            return merged.Deserialize(SettingsJson.Default.AppSettings)!;
        }
        catch (JsonException e)
        {
            Common.LocalLog.Error("Preferências ilegíveis; usando os padrões seguros.", e);
            return new AppSettings();
        }
    }

    private static void Apply(JsonObject target, JsonObject saved)
    {
        foreach (var (name, value) in saved)
            if (value is JsonObject inner && target[name] is JsonObject group) Apply(group, inner);
            else target[name] = value?.DeepClone();
    }
}

public sealed class ExclusionStore(Database database)
{
    public IReadOnlyList<UserExclusion> All() =>
        database.Query("SELECT path, kind FROM exclusions ORDER BY path", r => new UserExclusion(r.GetString(0), Enum.Parse<ExclusionKind>(r.GetString(1))));

    public void Add(string path, ExclusionKind kind)
    {
        if (!PathGuard.TryNormalize(path, out var normalized)) throw new ArgumentException("Caminho inválido.", nameof(path));
        database.Execute("INSERT INTO exclusions(path, kind, created_utc) VALUES($p, $k, $c) ON CONFLICT(path) DO UPDATE SET kind=$k",
            ("$p", normalized), ("$k", kind.ToString()), ("$c", DateTime.UtcNow.Ticks));
    }

    public void Remove(string path) => database.Execute("DELETE FROM exclusions WHERE path=$p", ("$p", path));
}

public sealed record StoragePoint(DateTime Day, long Total, long Free);
public sealed record HealthPoint(DateTime TakenUtc, int Score, int Findings);

/// <summary>Históricos de medições reais: espaço em disco (um ponto por dia) e saúde.</summary>
public sealed class HistoryStore(Database database)
{
    public void RecordStorage(string volume, long total, long free) =>
        database.Execute("INSERT INTO storage_history VALUES($v, $d, $t, $f) ON CONFLICT(volume, day) DO UPDATE SET total=$t, free=$f",
            ("$v", volume), ("$d", DateTime.UtcNow.Date.Ticks), ("$t", total), ("$f", free));

    public IReadOnlyList<StoragePoint> Storage(string volume) =>
        database.Query("SELECT day, total, free FROM storage_history WHERE volume=$v ORDER BY day", r => new StoragePoint(Database.FromTicks(r.GetInt64(0)), r.GetInt64(1), r.GetInt64(2)), ("$v", volume));

    public void RecordHealth(int score, int findings) =>
        database.Execute("INSERT OR REPLACE INTO health_history VALUES($t, $s, $f)", ("$t", DateTime.UtcNow.Ticks), ("$s", score), ("$f", findings));

    public IReadOnlyList<HealthPoint> Health(int limit) =>
        database.Query("SELECT taken_utc, score, findings FROM health_history ORDER BY taken_utc DESC LIMIT $n",
            r => new HealthPoint(Database.FromTicks(r.GetInt64(0)), r.GetInt32(1), r.GetInt32(2)), ("$n", limit));
}
