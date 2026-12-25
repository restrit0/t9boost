using Microsoft.Data.Sqlite;
using T9Boost.Core.Persistence;

namespace T9Boost.Core.Recovery;

public enum OperationKind
{
    Quarantine,
    Transfer,
    Clean,
    Restore,
    Purge,
    Uninstall,
    Adjust,
}

public enum SessionStatus
{
    Running,
    Completed,
    CompletedWithFailures,
    Failed,
    Cancelled,
    Interrupted,
}

public enum ItemState
{
    /// <summary>Registrado antes de tocar no arquivo. Encontrar um item assim na abertura indica encerramento inesperado.</summary>
    Pending,
    Completed,
    Reverted,
    Failed,
    Purged,
}

public sealed record Session(string Id, OperationKind Kind, string Title, DateTime StartedUtc, DateTime? FinishedUtc, SessionStatus Status,
    bool Simulated, int Completed, int Failed, long Bytes, long FreedBytes, string Details);

public sealed record JournalItem(string Id, string SessionId, OperationKind Kind, string Source, string Destination, long Size, DateTime ModifiedUtc,
    string? Sha256, string Category, ItemState State, string? Error, DateTime CreatedUtc, DateTime? ExpiresUtc)
{
    /// <summary>Pastas vazias removidas não têm conteúdo; restaurar significa recriá-las.</summary>
    public bool IsEmptyFolder => Destination.Length == 0 && Kind != OperationKind.Purge;
}

/// <summary>Diário de operações: cada mudança é gravada antes de acontecer e confirmada depois.</summary>
public sealed class Journal(Database database)
{
    private const string ItemColumns = "id, session_id, kind, source, destination, size, modified_utc, sha256, category, state, error, created_utc, expires_utc";
    private const string SessionColumns = "id, kind, title, started_utc, finished_utc, status, simulated, completed, failed, bytes, freed, details";

    public event Action? Changed;

    public string BeginSession(OperationKind kind, string title, bool simulated)
    {
        var id = Guid.NewGuid().ToString("N");
        database.Execute("INSERT INTO sessions(id, kind, title, started_utc, status, simulated) VALUES($i, $k, $t, $s, 'Running', $x)",
            ("$i", id), ("$k", kind.ToString()), ("$t", title), ("$s", DateTime.UtcNow.Ticks), ("$x", simulated ? 1 : 0));
        return id;
    }

    public void EndSession(string id, SessionStatus status, int completed, int failed, long bytes, long freed, string details)
    {
        database.Execute("UPDATE sessions SET finished_utc=$f, status=$s, completed=$c, failed=$e, bytes=$b, freed=$r, details=$d WHERE id=$i",
            ("$f", DateTime.UtcNow.Ticks), ("$s", status.ToString()), ("$c", completed), ("$e", failed), ("$b", bytes), ("$r", freed), ("$d", details), ("$i", id));
        Changed?.Invoke();
    }

    /// <summary>Um ajuste de configuração já concluído, para o histórico.</summary>
    public void RecordAdjustment(string title, string details) => EndSession(BeginSession(OperationKind.Adjust, title, simulated: false), SessionStatus.Completed, 1, 0, 0, 0, details);

    public void AddPending(JournalItem item) =>
        database.Execute($"INSERT INTO items({ItemColumns}, state_utc) VALUES($i, $s, $k, $src, $dst, $z, $m, $h, $c, $st, $e, $cr, $x, $cr)",
            ("$i", item.Id), ("$s", item.SessionId), ("$k", item.Kind.ToString()), ("$src", item.Source), ("$dst", item.Destination), ("$z", item.Size),
            ("$m", item.ModifiedUtc.Ticks), ("$h", item.Sha256), ("$c", item.Category), ("$st", item.State.ToString()), ("$e", item.Error),
            ("$cr", item.CreatedUtc.Ticks), ("$x", item.ExpiresUtc?.Ticks));

    public void SetState(string itemId, ItemState state, string? error = null, string? sha256 = null) =>
        database.Execute("UPDATE items SET state=$s, error=$e, sha256=COALESCE($h, sha256), state_utc=$t WHERE id=$i",
            ("$s", state.ToString()), ("$e", error), ("$h", sha256), ("$t", DateTime.UtcNow.Ticks), ("$i", itemId));

    public void Forget(string itemId) => database.Execute("DELETE FROM items WHERE id=$i", ("$i", itemId));

    public IReadOnlyList<Session> Sessions(int limit = 500) =>
        database.Query($"SELECT {SessionColumns} FROM sessions ORDER BY started_utc DESC LIMIT $n", ReadSession, ("$n", limit));

    public Session? FindSession(string id) => database.Query($"SELECT {SessionColumns} FROM sessions WHERE id=$i", ReadSession, ("$i", id)).FirstOrDefault();

    public IReadOnlyList<JournalItem> SessionItems(string sessionId) =>
        database.Query($"SELECT {ItemColumns} FROM items WHERE session_id=$s ORDER BY size DESC", ReadItem, ("$s", sessionId));

    public JournalItem? FindItem(string id) => database.Query($"SELECT {ItemColumns} FROM items WHERE id=$i", ReadItem, ("$i", id)).FirstOrDefault();

    public IReadOnlyList<JournalItem> Items(OperationKind kind, ItemState state) =>
        database.Query($"SELECT {ItemColumns} FROM items WHERE kind=$k AND state=$s ORDER BY created_utc DESC", ReadItem, ("$k", kind.ToString()), ("$s", state.ToString()));

    public IReadOnlyList<JournalItem> PendingItems() => database.Query($"SELECT {ItemColumns} FROM items WHERE state='Pending'", ReadItem);

    public (int Count, long Bytes) QuarantineTotals() =>
        database.Query("SELECT COUNT(*), COALESCE(SUM(size), 0) FROM items WHERE kind='Quarantine' AND state='Completed'", r => (r.GetInt32(0), r.GetInt64(1)))[0];

    public int InterruptRunningSessions() => database.Execute("UPDATE sessions SET status='Interrupted', finished_utc=$t WHERE status='Running'", ("$t", DateTime.UtcNow.Ticks));

    internal void NotifyChanged() => Changed?.Invoke();

    private static Session ReadSession(SqliteDataReader r) => new(r.GetString(0), Enum.Parse<OperationKind>(r.GetString(1)), r.GetString(2),
        Database.FromTicks(r.GetInt64(3)), r.IsDBNull(4) ? null : Database.FromTicks(r.GetInt64(4)), Enum.Parse<SessionStatus>(r.GetString(5)),
        r.GetInt32(6) != 0, r.GetInt32(7), r.GetInt32(8), r.GetInt64(9), r.GetInt64(10), r.GetString(11));

    private static JournalItem ReadItem(SqliteDataReader r) => new(r.GetString(0), r.GetString(1), Enum.Parse<OperationKind>(r.GetString(2)), r.GetString(3),
        r.GetString(4), r.GetInt64(5), Database.FromTicks(r.GetInt64(6)), r.IsDBNull(7) ? null : r.GetString(7), r.GetString(8),
        Enum.Parse<ItemState>(r.GetString(9)), r.IsDBNull(10) ? null : r.GetString(10), Database.FromTicks(r.GetInt64(11)),
        r.IsDBNull(12) ? null : Database.FromTicks(r.GetInt64(12)));
}
