using Microsoft.Data.Sqlite;

namespace T9Boost.Core.Persistence;

/// <summary>Banco local (SQLite). O esquema evolui por migrações numeradas; atualizações nunca descartam dados.</summary>
public sealed class Database
{
    private static readonly string[] Migrations =
    [
        """
        CREATE TABLE sessions(
            id TEXT PRIMARY KEY, kind TEXT NOT NULL, title TEXT NOT NULL, started_utc INTEGER NOT NULL, finished_utc INTEGER,
            status TEXT NOT NULL, simulated INTEGER NOT NULL, completed INTEGER NOT NULL DEFAULT 0, failed INTEGER NOT NULL DEFAULT 0,
            bytes INTEGER NOT NULL DEFAULT 0, freed INTEGER NOT NULL DEFAULT 0, details TEXT NOT NULL DEFAULT '');
        CREATE INDEX ix_sessions_started ON sessions(started_utc DESC);
        CREATE TABLE items(
            id TEXT PRIMARY KEY, session_id TEXT NOT NULL REFERENCES sessions(id), kind TEXT NOT NULL, source TEXT NOT NULL, destination TEXT NOT NULL,
            size INTEGER NOT NULL, modified_utc INTEGER NOT NULL, sha256 TEXT, category TEXT NOT NULL, state TEXT NOT NULL, error TEXT,
            created_utc INTEGER NOT NULL, state_utc INTEGER NOT NULL, expires_utc INTEGER);
        CREATE INDEX ix_items_session ON items(session_id);
        CREATE INDEX ix_items_state ON items(kind, state);
        CREATE TABLE exclusions(path TEXT PRIMARY KEY COLLATE NOCASE, kind TEXT NOT NULL, created_utc INTEGER NOT NULL);
        CREATE TABLE settings(key TEXT PRIMARY KEY, value TEXT NOT NULL);
        CREATE TABLE storage_history(volume TEXT NOT NULL, day INTEGER NOT NULL, total INTEGER NOT NULL, free INTEGER NOT NULL, PRIMARY KEY(volume, day));
        CREATE TABLE health_history(taken_utc INTEGER PRIMARY KEY, score INTEGER NOT NULL, findings INTEGER NOT NULL);
        """,
        """
        CREATE TABLE changes(id TEXT PRIMARY KEY, kind TEXT NOT NULL, name TEXT NOT NULL, target TEXT NOT NULL, original TEXT NOT NULL, applied TEXT NOT NULL,
            created_utc INTEGER NOT NULL, reverted_utc INTEGER);
        """,
    ];

    private readonly string _connectionString;

    public Database(string file)
    {
        SQLitePCL.Batteries_V2.Init();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
        File = file;
        _connectionString = new SqliteConnectionStringBuilder { DataSource = file, ForeignKeys = true, DefaultTimeout = 10, Pooling = true }.ToString();
        Migrate();
    }

    public string File { get; }

    public SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var pragma = connection.CreateCommand();
        pragma.CommandText = "PRAGMA synchronous=FULL;";
        pragma.ExecuteNonQuery();
        return connection;
    }

    public int Execute(string sql, params (string Name, object? Value)[] parameters)
    {
        using var connection = Open();
        return Execute(connection, sql, parameters);
    }

    public static int Execute(SqliteConnection connection, string sql, params (string Name, object? Value)[] parameters)
    {
        using var command = Command(connection, sql, parameters);
        return command.ExecuteNonQuery();
    }

    public List<T> Query<T>(string sql, Func<SqliteDataReader, T> map, params (string Name, object? Value)[] parameters)
    {
        using var connection = Open();
        using var command = Command(connection, sql, parameters);
        using var reader = command.ExecuteReader();
        var rows = new List<T>();
        while (reader.Read()) rows.Add(map(reader));
        return rows;
    }

    public bool CheckIntegrity() => Query("PRAGMA quick_check(1);", r => r.GetString(0)) is ["ok"];

    private static SqliteCommand Command(SqliteConnection connection, string sql, (string Name, object? Value)[] parameters)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return command;
    }

    private void Migrate()
    {
        using var connection = Open();
        Execute(connection, "PRAGMA journal_mode=WAL;");
        using var versionCommand = Command(connection, "PRAGMA user_version;", []);
        var version = Convert.ToInt32(versionCommand.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
        if (version > Migrations.Length)
            throw new InvalidOperationException("O banco de dados foi criado por uma versão mais nova do T9Boost. Atualize o aplicativo.");
        for (; version < Migrations.Length; version++)
        {
            using var transaction = connection.BeginTransaction();
            using var command = Command(connection, Migrations[version] + $"PRAGMA user_version={version + 1};", []);
            command.Transaction = transaction;
            command.ExecuteNonQuery();
            transaction.Commit();
        }
    }

    internal static long Ticks(DateTime utc) => utc.ToUniversalTime().Ticks;
    internal static DateTime FromTicks(long ticks) => new(ticks, DateTimeKind.Utc);
}
