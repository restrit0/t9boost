using System.Text.Json;
using System.Text.Json.Serialization;
using T9Boost.Core.Common;

namespace T9Boost.Core.Glass;

/// <summary>Quem fornece o motor que aplica o efeito.</summary>
public enum GlassHostKind
{
    /// <summary>Nada foi preparado ainda.</summary>
    None,

    /// <summary>Cópia particular do T9Boost, na pasta de dados dele, sem administrador.</summary>
    Own,

    /// <summary>Windhawk que o usuário já tinha instalado no Windows. Cada mudança pede administrador.</summary>
    Installed,

    /// <summary>Windhawk portátil do próprio usuário, em uso.</summary>
    Portable,
}

/// <summary>O que o T9Boost de fato fez, separado das preferências. É o que permite desfazer tudo e só o que é dele.</summary>
public sealed record GlassState
{
    public GlassHostKind Host { get; init; }

    /// <summary>Pasta do Windhawk portátil do usuário, quando é ele que está em uso.</summary>
    public string? PortableRoot { get; init; }

    /// <summary>Módulos criados pelo T9Boost. Qualquer outro pertence ao usuário e nunca é alterado.</summary>
    public IReadOnlyList<string> Created { get; init; } = [];

    /// <summary>Último pedido aplicado e confirmado, para voltar a ele se uma mudança falhar.</summary>
    public IReadOnlyList<string> Applied { get; init; } = [];

    /// <summary>Versão das configurações geradas para esse pedido.</summary>
    public int Plan { get; init; }

    /// <summary>Até quando as falhas do Explorador já foram examinadas.</summary>
    public DateTime CheckedUtc { get; init; }

    /// <summary>Módulos desligados por falha, até a próxima tentativa.</summary>
    public IReadOnlyList<string> Blocked { get; init; } = [];

    /// <summary>Versão do T9Boost em que falharam. Nulo nos estados de versões que nunca tentavam de novo.</summary>
    public string? BlockedBy { get; init; }
    public DateTime BlockedUtc { get; init; }

    /// <summary>A falha derrubou o Explorador, e não só ficou sem confirmação.</summary>
    public bool BlockedByCrash { get; init; }

    /// <summary>Falhas seguidas nesta versão do T9Boost.</summary>
    public int Failures { get; init; }

    /// <summary>Versão do Windows, com revisão, em que o efeito foi confirmado ou reprovado.</summary>
    public string Build { get; init; } = "";

    /// <summary>Valor original de "Efeitos de transparência" do Windows quando o T9Boost precisou ligá-lo.</summary>
    public int? OriginalTransparency { get; init; }

    /// <summary>O efeito está aplicado, ou deveria estar assim que a sessão começar.</summary>
    public bool Active { get; init; }

    /// <summary>Uma mudança começou e não terminou. Se isto continuar gravado na próxima abertura, ela foi interrompida.</summary>
    public bool Changing { get; init; }

    /// <summary>Os efeitos estão desligados enquanto um jogo está aberto.</summary>
    public bool Suspended { get; init; }

    /// <summary>Depois de uma atualização do Windows, o que falhou na versão anterior ganha uma nova e única tentativa.</summary>
    public GlassState ForBuild(string build) => Build == build ? this : this with { Build = build, Blocked = [], Failures = 0 };

    public GlassState Block(IEnumerable<string> modules, string app, DateTime nowUtc, bool crashed)
    {
        IReadOnlyList<string> failed = [.. modules];
        if (failed.Count == 0) return this;
        var again = BlockedBy == app && nowUtc - BlockedUtc < ForgetAfter;
        return this with { Blocked = [.. Blocked.Union(failed)], BlockedBy = app, BlockedUtc = nowUtc, BlockedByCrash = crashed, Failures = again ? Failures + 1 : 1 };
    }

    /// <summary>
    /// Quando o que falhou pode ser tentado de novo sem o usuário pedir: já, em outra versão do T9Boost; em minutos, se só faltou a
    /// confirmação; no dia seguinte, se o Explorador travou. Depois de três falhas, só com outra versão ou a pedido.
    /// </summary>
    public DateTime? RetryAt(string app) => Blocked.Count == 0 ? null : BlockedBy != app ? DateTime.MinValue
        : Failures >= MaximumFailures ? null : BlockedUtc + (BlockedByCrash ? AfterCrash : AfterDoubt);

    private const int MaximumFailures = 3;
    private static readonly TimeSpan AfterCrash = TimeSpan.FromDays(1), AfterDoubt = TimeSpan.FromMinutes(5), ForgetAfter = TimeSpan.FromDays(7);
}

[JsonSerializable(typeof(GlassState))]
[JsonSourceGenerationOptions(UseStringEnumConverter = true, WriteIndented = true)]
internal sealed partial class GlassJson : JsonSerializerContext;

/// <summary>Guarda o estado em arquivo próprio, trocado de uma só vez: uma queda de energia deixa o anterior ou o novo, nunca metade.</summary>
public sealed class GlassStateStore(string directory)
{
    private readonly Lock _gate = new();
    public string FilePath => Path.Combine(directory, "estado.json");

    public GlassState Load()
    {
        lock (_gate)
        {
            try
            {
                return File.Exists(FilePath) ? JsonSerializer.Deserialize(File.ReadAllText(FilePath), GlassJson.Default.GlassState) ?? new() : new();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
            {
                LocalLog.Error("Estado do Windows Glass ilegível.", e);
                return new();
            }
        }
    }

    public GlassState Update(Func<GlassState, GlassState> change)
    {
        lock (_gate)
        {
            var next = change(Load());
            Directory.CreateDirectory(directory);
            var temporary = FilePath + ".novo";
            File.WriteAllText(temporary, JsonSerializer.Serialize(next, GlassJson.Default.GlassState));
            File.Move(temporary, FilePath, overwrite: true);
            return next;
        }
    }
}

public enum GlassPartStatus
{
    Off,

    /// <summary>Confirmado pelo motor: o módulo está em funcionamento no processo do Windows.</summary>
    Applied,

    /// <summary>O Windows ainda não abriu esta parte; o efeito entra quando ela aparecer.</summary>
    WhenOpened,
    Failed,

    /// <summary>Falhou nesta versão do Windows e foi desligado.</summary>
    Incompatible,

    /// <summary>O usuário já usa este módulo por conta própria.</summary>
    UserOwned,
}

/// <summary>Situação de um módulo em um processo, lida dos arquivos que o próprio motor mantém.</summary>
/// <param name="Engine">Processo do Windhawk que escreveu a situação.</param>
public sealed record GlassModuleReport(int Engine, int Process, string ModuleId, string ProcessName, string Status)
{
    public bool IsLoaded => Status == "Loaded";

    /// <summary>O motor está obtendo da Microsoft a descrição desta versão do Windows, de que o módulo de altura precisa.</summary>
    public bool IsPreparing => Status is "Loading..." or "Pending...";

    /// <summary>Nome "motor_criação_processo_módulo" e conteúdo "processo|situação".</summary>
    public static GlassModuleReport? Parse(string fileName, string content)
    {
        var parts = fileName.Split('_', 4);
        if (parts.Length != 4 || !int.TryParse(parts[0], out var engine) || !int.TryParse(parts[2], out var process)) return null;
        var separator = content.LastIndexOf('|');
        return separator < 0 ? null : new(engine, process, parts[3], content[..separator], content[(separator + 1)..].Trim('\0', ' ', '\r', '\n'));
    }
}

public static class GlassStatus
{
    public static GlassPartStatus Of(GlassModule module, IReadOnlyList<GlassModuleReport> reports, IReadOnlySet<string> runningProcesses)
    {
        var own = reports.Where(r => r.ModuleId == module.Id).ToList();
        if (own.Any(r => r.IsLoaded)) return GlassPartStatus.Applied;
        // O Explorador está sempre aberto. Os demais ficam suspensos pelo Windows até a primeira vez que aparecem na tela.
        if (module.Processes.Contains("explorer.exe")) return GlassPartStatus.Failed;
        return own.Any(r => r.Status == "Unloaded") && module.Processes.Any(runningProcesses.Contains) ? GlassPartStatus.Failed : GlassPartStatus.WhenOpened;
    }
}

/// <summary>
/// Decide se o fechamento do Explorador indica um problema do efeito. Reiniciar o Explorador é normal; travar logo depois de aplicar, ou
/// travar duas vezes em pouco tempo, não é.
/// </summary>
public sealed class ExplorerCrashRule
{
    private static readonly TimeSpan AfterApply = TimeSpan.FromMinutes(1), Window = TimeSpan.FromMinutes(10);
    private readonly List<DateTime> _crashes = [];
    private DateTime _applied = DateTime.MinValue;

    public void Applied(DateTime now)
    {
        _applied = now;
        _crashes.Clear();
    }

    /// <returns>Verdadeiro quando os efeitos no Explorador devem ser desligados.</returns>
    public bool Exited(int exitCode, DateTime now)
    {
        // Falhas do Windows usam códigos NTSTATUS de erro (0xCxxxxxxx). Encerrar sessão ou reiniciar o Explorador, não.
        if ((uint)exitCode < 0xC0000000) return false;
        _crashes.RemoveAll(c => now - c > Window);
        _crashes.Add(now);
        return _crashes.Count >= 2 || now - _applied <= AfterApply;
    }
}

/// <summary>Evita ligar e desligar em sequência: um jogo precisa ficar aberto, ou fechado, por um tempo antes de algo mudar.</summary>
public sealed class GameSuspension(TimeSpan beforeSuspending, TimeSpan beforeRestoring)
{
    private DateTime _since = DateTime.MinValue;
    private bool _playing;

    public bool IsSuspended { get; private set; }

    /// <summary>Informa a situação atual e devolve quanto falta para a próxima mudança, ou nulo quando não há mudança pendente.</summary>
    public TimeSpan? Observe(bool playing, DateTime now)
    {
        if (playing != _playing) (_playing, _since) = (playing, now);
        if (_playing == IsSuspended) return null;
        var left = (_playing ? beforeSuspending : beforeRestoring) - (now - _since);
        if (left > TimeSpan.Zero) return left;
        IsSuspended = _playing;
        return TimeSpan.Zero;
    }

    public void Reset() => IsSuspended = false;
}
