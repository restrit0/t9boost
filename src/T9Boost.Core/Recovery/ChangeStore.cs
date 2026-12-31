using T9Boost.Core.Persistence;

namespace T9Boost.Core.Recovery;

public enum ChangeKind
{
    /// <summary>Programa que deixou de abrir com o Windows.</summary>
    Startup,

    /// <summary>Aparência do Windows alterada pelo Windows Glass.</summary>
    Glass,

    /// <summary>Driver de leitura da temperatura do processador, instalado a pedido do usuário.</summary>
    Driver,

    /// <summary>Tarefa que abre o leitor de temperatura sem o aviso do Windows.</summary>
    SensorTask,

    /// <summary>Plano de energia do Windows trocado pelo CPU Boost.</summary>
    Power,

    /// <summary>Ventoinhas da placa-mãe sob controle do Fan Boost.</summary>
    Fans,

    /// <summary>Ponteiro do mouse trocado pela página Cursor.</summary>
    Cursor,

    /// <summary>Tema claro ou escuro do Windows, trocado pela beta 15. Continua aqui para ainda poder ser desfeito.</summary>
    Theme,

    /// <summary>Configurações do Counter-Strike 2 e do Windows alteradas pelo CS2 Boost.</summary>
    Cs2,

    /// <summary>Ícones do Windows trocados pela página Ícones.</summary>
    Icons,

    /// <summary>Limite de FPS do CS2 no perfil do driver da NVIDIA, controlado pelo GPU Boost.</summary>
    Gpu,
}

/// <summary>Ajuste de configuração, com o valor anterior para que possa ser desfeito.</summary>
/// <param name="Original">Valor anterior; vazio quando ele não existia.</param>
public sealed record SettingChange(string Id, ChangeKind Kind, string Name, string Target, string Original, string Applied, DateTime CreatedUtc, DateTime? RevertedUtc);

/// <summary>Registra cada ajuste antes de ele acontecer.</summary>
public sealed class ChangeStore(Database database)
{
    /// <summary>Um ajuste criado por uma versão mais nova é ignorado, e não apagado, depois de voltar para esta.</summary>
    private static readonly string Known = string.Join(',', Enum.GetNames<ChangeKind>().Select(k => $"'{k}'"));

    private const string Columns = "id, kind, name, target, original, applied, created_utc, reverted_utc";

    public SettingChange Add(ChangeKind kind, string name, string target, string original, string applied)
    {
        var change = new SettingChange(Guid.NewGuid().ToString("N"), kind, name, target, original, applied, DateTime.UtcNow, null);
        database.Execute($"INSERT INTO changes({Columns}) VALUES($i, $k, $n, $t, $o, $a, $c, NULL)",
            ("$i", change.Id), ("$k", kind.ToString()), ("$n", name), ("$t", target), ("$o", original), ("$a", applied), ("$c", change.CreatedUtc.Ticks));
        return change;
    }

    /// <summary>O ajuste não chegou a ser aplicado.</summary>
    public void Forget(string id) => database.Execute("DELETE FROM changes WHERE id=$i", ("$i", id));

    /// <summary>Um ajuste mais antigo sobre a mesma configuração foi desfeito: este passa a voltar direto ao valor de antes dos dois.</summary>
    public void SetOriginal(string id, string original) => database.Execute("UPDATE changes SET original=$o WHERE id=$i", ("$o", original), ("$i", id));

    /// <summary>O mesmo ajuste passou a ter outro valor; o original continua o de antes do primeiro.</summary>
    public void SetApplied(string id, string applied) => database.Execute("UPDATE changes SET applied=$a WHERE id=$i", ("$a", applied), ("$i", id));

    public void Rename(string id, string name) => database.Execute("UPDATE changes SET name=$n WHERE id=$i", ("$n", name), ("$i", id));

    public void MarkReverted(string id) => database.Execute("UPDATE changes SET reverted_utc=$t WHERE id=$i", ("$t", DateTime.UtcNow.Ticks), ("$i", id));

    public IReadOnlyList<SettingChange> Active() => database.Query($"SELECT {Columns} FROM changes WHERE reverted_utc IS NULL AND kind IN ({Known}) ORDER BY created_utc DESC",
        r => new SettingChange(r.GetString(0), Enum.Parse<ChangeKind>(r.GetString(1)), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5), Database.FromTicks(r.GetInt64(6)), null));
}
