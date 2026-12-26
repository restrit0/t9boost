using T9Boost.Core.Common;
using T9Boost.Core.Recovery;

namespace T9Boost.Core.CpuBoost;

/// <summary>Planos de energia do Windows. As falhas são <see cref="InvalidOperationException"/> com o texto pronto para o usuário.</summary>
public interface IPowerSchemes
{
    Guid Active();
    bool Exists(Guid scheme);
    string? Name(Guid scheme);

    /// <summary>Valor na tomada e na bateria. Nulo quando este Windows não tem a configuração.</summary>
    PowerValue Read(Guid scheme, PowerSetting setting);
    void Copy(Guid source, Guid destination, string name);
    void Rename(Guid scheme, string name);
    void Write(Guid scheme, PowerSetting setting, PowerValue value);

    /// <summary>Também aplica as mudanças feitas no plano que já está em uso.</summary>
    void Activate(Guid scheme);
    void Delete(Guid scheme);
}

/// <summary>
/// Aplica e desfaz os perfis. O plano original nunca é modificado: o T9Boost liga uma cópia própria e, ao restaurar, religa o
/// original e apaga a cópia. O estado anterior é gravado antes de qualquer mudança.
/// </summary>
/// <param name="measure">Frequência com um núcleo em uso total, para mostrar o efeito real.</param>
public sealed class PowerProfileManager(IPowerSchemes schemes, ChangeStore changes, CpuBoostStore store, Func<CancellationToken, Task<double?>> measure)
{
    private readonly SemaphoreSlim _one = new(1, 1);

    public event Action? Changed;

    /// <summary>O ajuste em vigor, se o plano que ele ligou ainda é o plano em uso.</summary>
    public (CpuProfile Profile, SettingChange? Change) Current()
    {
        var active = schemes.Active();
        var change = Recorded();
        if (change is not null && Guid.TryParse(change.Target, out var target) && target == active && Enum.TryParse<CpuProfile>(change.Applied, out var profile)) return (profile, change);
        return (CpuProfile.Original, change);
    }

    public string PlanName() => schemes.Name(schemes.Active()) ?? "Plano sem nome";

    public IReadOnlySet<PowerSetting> Supported()
    {
        var active = schemes.Active();
        return Enum.GetValues<PowerSetting>().Where(s => schemes.Read(active, s).Plugged is not null).ToHashSet();
    }

    /// <summary>Teto de velocidade do processador que o plano em uso define, em porcentagem. Abaixo de 100, alguém o limitou de propósito.</summary>
    public uint? MaximumState() => schemes.Read(schemes.Active(), PowerSetting.MaximumState).Plugged;

    /// <param name="measured">Falso dispensa a medição do efeito, que ocupa um núcleo: um jogo pode estar abrindo.</param>
    public async Task<OptimizationRecord> ApplyAsync(CpuProfile profile, CancellationToken cancellation, string? testResult = null, bool measured = true)
    {
        if (profile == CpuProfile.Original) throw new ArgumentOutOfRangeException(nameof(profile), "Use a restauração para voltar ao original.");
        await _one.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            var before = measured ? await measure(cancellation).ConfigureAwait(false) : null;
            cancellation.ThrowIfCancellationRequested(); // Daqui em diante a mudança vai até o fim ou é desfeita.
            var active = schemes.Active();
            var previous = Recorded();
            // Trocar de um perfil para outro mantém como original o plano de antes do primeiro.
            var original = previous is not null && previous.Target == active.ToString() && Guid.TryParse(previous.Original, out var known) && schemes.Exists(known) ? known
                : active == PowerProfiles.SchemeId ? PowerProfiles.WindowsBalanced : active;
            var target = profile == CpuProfile.WindowsDefault ? PowerProfiles.WindowsBalanced : PowerProfiles.SchemeId;
            if (!schemes.Exists(original)) throw new InvalidOperationException("O plano de energia original não foi encontrado no Windows.");
            if (!schemes.Exists(target) && profile == CpuProfile.WindowsDefault) throw new InvalidOperationException("O plano Equilibrado do Windows não existe neste computador.");

            var reference = PowerProfiles.Find(profile)?.Values ?? new Dictionary<PowerSetting, PowerValue>();
            var wanted = reference.ToDictionary(v => v.Key, v => schemes.Read(original, v.Key) is var o
                ? new PowerValue(o.Plugged is null ? null : v.Value.Plugged ?? o.Plugged, o.Battery is null ? null : v.Value.Battery ?? o.Battery) : default);
            var record = new OptimizationRecord
            {
                Id = Guid.NewGuid().ToString("N"), AppliedUtc = DateTime.UtcNow, Profile = profile, OriginalScheme = original, OriginalName = schemes.Name(original) ?? "",
                Changes = [.. wanted.Select(w => new PowerDifference(w.Key, schemes.Read(active, w.Key).Plugged, w.Value.Plugged, null))], LoadedMhzBefore = before, TestResult = testResult,
            };
            store.Save(record);
            if (previous is not null) changes.MarkReverted(previous.Id);
            var change = changes.Add(ChangeKind.Power, $"Perfil {PowerProfiles.NameOf(profile)}", target.ToString(), original.ToString(), profile.ToString());
            try
            {
                if (target == PowerProfiles.SchemeId)
                {
                    var name = $"T9Boost {PowerProfiles.NameOf(profile)}";
                    if (active != target && schemes.Exists(target)) schemes.Delete(target); // Sobra de uma versão ou queda anterior.
                    if (schemes.Exists(target)) schemes.Rename(target, name);
                    else schemes.Copy(original, target, name);
                    foreach (var (setting, value) in wanted) schemes.Write(target, setting, value);
                }

                schemes.Activate(target);
                record = record with { Changes = [.. record.Changes.Select(c => c with { After = schemes.Read(target, c.Setting).Plugged })] };
                if (schemes.Active() != target || record.Changes.Any(c => c.Confirmed == false)) throw new InvalidOperationException("O Windows não confirmou o ajuste.");
                if (active == PowerProfiles.SchemeId && target != active) schemes.Delete(active);
            }
            catch (InvalidOperationException e)
            {
                RollBack(original);
                changes.MarkReverted(change.Id);
                store.Save(record with { Failure = e.Message, RevertedUtc = DateTime.UtcNow });
                Changed?.Invoke();
                throw new InvalidOperationException($"{e.Message} O plano original foi mantido.", e);
            }

            record = record with { Verified = true };
            store.Save(record);
            Changed?.Invoke();
            try
            {
                if (measured) record = record with { LoadedMhzAfter = await measure(cancellation).ConfigureAwait(false) };
                store.Save(record);
            }
            catch (OperationCanceledException)
            {
                // O perfil já está aplicado e conferido; só a medição do efeito ficou de fora.
            }

            return record;
        }
        finally
        {
            _one.Release();
        }
    }

    /// <summary>Volta um passo: ao perfil anterior, se houve outro antes, ou ao plano original.</summary>
    public async Task<string?> UndoLastAsync(CancellationToken cancellation = default)
    {
        var chain = store.Optimizations().Where(o => o is { Verified: true, RevertedUtc: null }).ToList();
        if (Current().Change is null || chain.Count < 2 || chain[1].Profile == chain[0].Profile) return await RestoreAsync(cancellation).ConfigureAwait(false);
        await ApplyAsync(chain[1].Profile, cancellation).ConfigureAwait(false);
        // O perfil reaplicado ocupa o lugar dos dois: desfazer de novo volta ao original.
        foreach (var record in chain.Take(2)) store.Save(record with { RevertedUtc = DateTime.UtcNow });
        Changed?.Invoke();
        return $"perfil {PowerProfiles.NameOf(chain[1].Profile)}";
    }

    /// <summary>Marca de um ajuste que ainda está sendo provado pela otimização inteligente.</summary>
    public const string Proving = "Em teste";

    /// <summary>O T9Boost fechou antes de provar um ajuste: ele não fica.</summary>
    public async Task<bool> UndoUnprovenAsync()
    {
        if (!store.Optimizations().Any(o => o is { RevertedUtc: null, TestResult: Proving })) return false;
        await UndoLastAsync().ConfigureAwait(false);
        return true;
    }

    /// <summary>Volta ao plano de antes do T9Boost. Retorna o nome dele, ou nulo se não havia nada para desfazer.</summary>
    public async Task<string?> RestoreAsync(CancellationToken cancellation = default)
    {
        await _one.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            var active = schemes.Active();
            var change = Recorded();
            if (change is null && active != PowerProfiles.SchemeId) return null;
            // Se o usuário escolheu outro plano depois, a escolha dele prevalece: só a cópia do T9Boost é removida.
            if (active == PowerProfiles.SchemeId || change?.Target == active.ToString())
            {
                var original = Guid.TryParse(change?.Original, out var known) && schemes.Exists(known) ? known : PowerProfiles.WindowsBalanced;
                schemes.Activate(original);
                if (schemes.Active() != original) throw new InvalidOperationException("O Windows não confirmou a volta ao plano anterior.");
            }

            Finish(change);
            return schemes.Name(schemes.Active()) ?? "plano anterior";
        }
        finally
        {
            _one.Release();
        }
    }

    /// <summary>
    /// Na abertura: conclui o que ficou pela metade. Um ajuste registrado cujo plano não está em uso foi interrompido antes de valer, ou o
    /// usuário escolheu outro plano no Windows; nos dois casos nada é trocado, e só a sobra é removida.
    /// </summary>
    public bool CleanUp()
    {
        if (!_one.Wait(0)) return false;
        try
        {
            var active = schemes.Active();
            var change = Recorded();
            if (change?.Target == active.ToString() || change is null && (active == PowerProfiles.SchemeId || !schemes.Exists(PowerProfiles.SchemeId))) return false;
            Finish(change);
            return true;
        }
        finally
        {
            _one.Release();
        }
    }

    /// <summary>Anota no histórico o que a medição concluiu sobre o ajuste.</summary>
    public void Annotate(string id, string result)
    {
        if (store.Optimizations().FirstOrDefault(o => o.Id == id) is { } record) store.Save(record with { TestResult = result });
    }

    private SettingChange? Recorded() => changes.Active().FirstOrDefault(c => c.Kind == ChangeKind.Power);

    private void Finish(SettingChange? change)
    {
        if (schemes.Active() != PowerProfiles.SchemeId && schemes.Exists(PowerProfiles.SchemeId)) schemes.Delete(PowerProfiles.SchemeId);
        if (change is not null) changes.MarkReverted(change.Id);
        foreach (var record in store.Optimizations().Where(o => o.RevertedUtc is null)) store.Save(record with { RevertedUtc = DateTime.UtcNow });
        Changed?.Invoke();
    }

    private void RollBack(Guid original)
    {
        try
        {
            schemes.Activate(original);
            if (schemes.Exists(PowerProfiles.SchemeId)) schemes.Delete(PowerProfiles.SchemeId);
        }
        catch (InvalidOperationException e)
        {
            LocalLog.Error("Volta ao plano de energia anterior.", e);
        }
    }
}
