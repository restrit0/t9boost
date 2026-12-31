using System.Text.Json;
using System.Text.Json.Serialization;
using T9Boost.Core.Recovery;

namespace T9Boost.Core.GpuBoost;

/// <summary>Falha ao falar com o driver de vídeo, com o motivo pronto para o usuário.</summary>
public sealed class LimiterException(string message, Exception? inner = null) : InvalidOperationException(message, inner);

/// <summary>O limite de FPS de um programa, como o driver o informa.</summary>
/// <param name="Profile">Perfil do driver que inclui o programa; nulo quando nenhum inclui.</param>
/// <param name="Own">Valor definido no próprio perfil. Nulo quando ele só herda o padrão ou o ajuste global.</param>
/// <param name="Effective">Valor que vale para o programa, venha de onde vier. Zero é sem limite.</param>
public sealed record LimitState(string? Profile, int? Own, int Effective);

/// <summary>O limitador de quadros do driver, sempre no perfil de um único programa e nunca no ajuste global.</summary>
public interface IFrameLimiter
{
    /// <summary>Por que este computador não pode usar o limitador; nulo quando pode.</summary>
    string? Unavailable { get; }

    LimitState Read(string executable);

    /// <summary>Define o limite no perfil do programa, que é criado se nenhum o incluir.</summary>
    void Write(string executable, int fps);

    /// <summary>O perfil volta a herdar o valor.</summary>
    /// <param name="removeProfile">Também apaga o perfil, que o T9Boost criou só para este programa.</param>
    void Clear(string executable, bool removeProfile);
}

public enum LimitOutcome
{
    Done,

    /// <summary>Alguém mudou o limite por fora. O valor da pessoa ficou.</summary>
    ChangedOutside,
}

/// <summary>O que havia antes e os valores que o T9Boost pode ter gravado.</summary>
public sealed record LimitRecord(string? Profile, bool Created, int? Own, int Effective)
{
    public string Describe() => Own is { } own ? own == 0 ? "Sem limite, definido no perfil do jogo" : $"{own} FPS, definido no perfil do jogo" : Effective > 0 ? $"{Effective} FPS, do ajuste global" : "Sem limite";
}

[JsonSerializable(typeof(LimitRecord))]
[JsonSerializable(typeof(int[]))]
internal sealed partial class LimitJson : JsonSerializerContext;

/// <summary>
/// Aplica e devolve o limite de FPS. O original é registrado antes da primeira gravação, cada gravação é relida e o que não confirma é
/// desfeito na hora. Uma mudança feita pela pessoa no painel da NVIDIA nunca é sobrescrita.
/// </summary>
public sealed class GpuLimitManager(IFrameLimiter limiter, ChangeStore changes)
{
    public const string Name = "Limite de FPS do CS2";

    /// <summary>Faixa aceita pelo driver.</summary>
    public const int Minimum = 20, Maximum = 1023;

    private readonly Lock _gate = new();

    public SettingChange? Active() => changes.Active().FirstOrDefault(c => c.Kind == ChangeKind.Gpu);

    public static LimitRecord OriginalOf(SettingChange change) => JsonSerializer.Deserialize(change.Original, LimitJson.Default.LimitRecord) ?? throw new LimiterException("O registro do limite original está ilegível.");

    /// <summary>O teto que a própria pessoa já havia escolhido; zero quando não havia.</summary>
    public int Ceiling(string executable)
    {
        lock (_gate)
        {
            if (Active() is { } change && Same(change.Target, executable))
            {
                var original = OriginalOf(change);
                return original.Own ?? original.Effective;
            }

            return limiter.Read(executable).Effective;
        }
    }

    /// <summary>Limite do T9Boost em vigor agora, lido do driver; nulo quando não há.</summary>
    public int? Current()
    {
        lock (_gate) return Active() is { } change && limiter.Read(change.Target).Own is { } own && Mine(change).Contains(own) ? own : null;
    }

    public LimitOutcome Set(string executable, int fps)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(fps, Minimum);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(fps, Maximum);
        lock (_gate)
        {
            // O jogo mudou de pasta: o ajuste antigo é devolvido antes de outro começar.
            if (Active() is { } old && !Same(old.Target, executable)) Restore();
            var now = limiter.Read(executable);
            var change = Active();
            if (change is not null && !IsOurs(change, now))
            {
                changes.MarkReverted(change.Id);
                return LimitOutcome.ChangedOutside;
            }

            if (change is not null && now.Own == fps) return LimitOutcome.Done;
            // Os dois valores ficam registrados antes da gravação: uma queda no meio dela ainda encontra o caminho de volta.
            var mine = change is not null && now.Own is { } previous ? Serialize([fps, previous]) : Serialize([fps]);
            if (change is null) change = changes.Add(ChangeKind.Gpu, Name, executable, JsonSerializer.Serialize(new LimitRecord(now.Profile, now.Profile is null, now.Own, now.Effective), LimitJson.Default.LimitRecord), mine);
            else changes.SetApplied(change.Id, mine);
            try
            {
                limiter.Write(executable, fps);
                if (limiter.Read(executable).Own != fps) throw new LimiterException("O driver não confirmou o limite de FPS.");
            }
            catch (LimiterException e)
            {
                RollBack(change with { Applied = mine }, now, e);
                throw;
            }

            return LimitOutcome.Done;
        }
    }

    /// <summary>Devolve o que havia antes do T9Boost. Se a devolução falhar, o registro continua e ela é tentada de novo depois.</summary>
    public LimitOutcome Restore()
    {
        lock (_gate)
        {
            if (Active() is not { } change) return LimitOutcome.Done;
            var original = OriginalOf(change);
            var now = limiter.Read(change.Target);
            if (!IsOurs(change, now))
            {
                changes.MarkReverted(change.Id);
                return LimitOutcome.ChangedOutside;
            }

            // Também sem limite nosso o perfil criado aqui precisa sair.
            if (now.Own != original.Own || original.Created && now.Profile is not null)
            {
                if (original.Own is { } own) limiter.Write(change.Target, own);
                else limiter.Clear(change.Target, original.Created);
                if (limiter.Read(change.Target).Own != original.Own) throw new LimiterException("O driver não confirmou a volta do limite original.");
            }

            changes.MarkReverted(change.Id);
            return LimitOutcome.Done;
        }
    }

    private void RollBack(SettingChange change, LimitState before, LimiterException cause)
    {
        try
        {
            var original = OriginalOf(change);
            var now = limiter.Read(change.Target);
            if (now.Own != before.Own)
            {
                if (before.Own is { } own) limiter.Write(change.Target, own);
                else limiter.Clear(change.Target, original.Created);
                now = limiter.Read(change.Target);
            }

            if (now.Own == original.Own && (!original.Created || now.Profile is null)) changes.Forget(change.Id);
        }
        catch (LimiterException e)
        {
            // O registro fica: a devolução é tentada de novo ao fechar o jogo, na próxima abertura e pelo T9Recovery.
            Common.LocalLog.Error($"Limite de FPS: a volta também falhou, depois de \"{cause.Message}\".", e);
        }
    }

    private static bool IsOurs(SettingChange change, LimitState now) => now.Own == OriginalOf(change).Own || now.Own is { } own && Mine(change).Contains(own);

    private static int[] Mine(SettingChange change) => JsonSerializer.Deserialize(change.Applied, LimitJson.Default.Int32Array) ?? [];

    private static string Serialize(int[] values) => JsonSerializer.Serialize(values, LimitJson.Default.Int32Array);

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
