using Dapper;
using Microsoft.Data.Sqlite;

namespace BuildLedger.Core.Data;

/// <summary>The standard database: a single SQLite file (Data\ledger.db).</summary>
public sealed class Database
{
    static Database()
    {
        DefaultTypeMap.MatchNamesWithUnderscores = true;
    }

    public Database(string path)
    {
        FilePath = path;
        ConnectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Private,
            Pooling = true,
            DefaultTimeout = 30,
        }.ToString();
    }

    public string FilePath { get; }
    public string ConnectionString { get; }

    /// <summary>
    /// Every schema change ever shipped, in order. To change the schema, APPEND a step with the next version
    /// number; never edit, renumber or remove a step that has been released. On the next start an existing
    /// database is backed up (Backups\premigration_*.db) and then upgraded one step at a time.
    /// </summary>
    /// <example>
    /// <code>
    /// new(2, "Entries get a mood", "ALTER TABLE entries ADD COLUMN mood TEXT NOT NULL DEFAULT '';"),
    /// new(3, "Split tags", Code: (c, tx) => { /* C# for changes SQL alone can't express */ }),
    /// </code>
    /// </example>
    public static IReadOnlyList<Migration> Migrations { get; } =
    [
        new(1, "Initial schema", Schema.V1),
        new(2, "Scrambles, several boards per project, storyboards and story outlines", Schema.V2, Schema.MoveBoardsToV2),
        new(3, "Sections a project adds (Scenes, Quests…)", Schema.V3),
        new(4, "Prompt snippets in the Scrambles", Schema.V4),
    ];

    /// <summary>The schema version this build writes (the last migration's number).</summary>
    public static int SchemaVersion => Migrations[^1].Version;

    public SqliteConnection Open()
    {
        var c = new SqliteConnection(ConnectionString);
        c.Open();
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "PRAGMA foreign_keys = ON;";
            cmd.ExecuteNonQuery();
        }
        // Unicode aware lower() for case-insensitive search (SQLite's lower() is ASCII only).
        c.CreateFunction<string?, string?>("ulower", s => s?.ToLowerInvariant(), isDeterministic: true);
        return c;
    }

    /// <summary>Creates the database or upgrades it to <see cref="SchemaVersion"/>.</summary>
    /// <param name="backupDir">Where to put a copy of the database before upgrading an existing one.</param>
    public MigrationResult Initialize(string? backupDir = null) => Migrate(Migrations, backupDir);

    /// <summary>
    /// Brings the database up to the last step's version. Each step runs in one transaction together with its
    /// version bump, so a failed step leaves the database at the previous version. Foreign keys are switched off
    /// while migrating (so a step may rebuild a table) and checked before each step commits. A database written
    /// by a newer app (higher version than <paramref name="migrations"/> knows) is refused untouched.
    /// </summary>
    public MigrationResult Migrate(IReadOnlyList<Migration> migrations, string? backupDir = null)
    {
        if (migrations.Count == 0) throw new ArgumentException("At least one migration is required.", nameof(migrations));
        for (int i = 0; i < migrations.Count; i++)
        {
            if (migrations[i].Version != i + 1)
                throw new InvalidOperationException($"Migration #{i + 1} is numbered {migrations[i].Version}; versions must run 1, 2, 3… without gaps.");
        }

        var dir = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        using var c = Open();
        int from = (int)c.ExecuteScalar<long>("PRAGMA user_version;");
        int target = migrations[^1].Version;
        if (from > target) throw new DatabaseTooNewException(from, target);
        if (from == target) return new MigrationResult(from, target, null);

        string? backup = null;
        if (from > 0 && backupDir != null)
        {
            Directory.CreateDirectory(backupDir);
            backup = Path.Combine(backupDir, $"premigration_v{from}_{DateTime.Now:yyyyMMdd-HHmmss}.db");
            if (File.Exists(backup)) backup = Path.Combine(backupDir, $"premigration_v{from}_{DateTime.Now:yyyyMMdd-HHmmss-fff}.db");
            BackupTo(backup);
            Log.Info($"Database backed up before upgrading from v{from}: {backup}");
        }

        c.Execute("PRAGMA foreign_keys = OFF;"); // only takes effect outside a transaction
        foreach (var m in migrations.Where(m => m.Version > from))
        {
            using var tx = c.BeginTransaction();
            int brokenBefore = BrokenReferences(c, tx);
            if (!string.IsNullOrWhiteSpace(m.Sql)) c.Execute(m.Sql, transaction: tx);
            m.Code?.Invoke(c, tx);
            int brokenAfter = BrokenReferences(c, tx);
            if (brokenAfter > brokenBefore)
                throw new InvalidOperationException($"Upgrading the database to v{m.Version} ({m.Description}) would break {brokenAfter - brokenBefore} references, so it was not applied.");
            c.Execute($"PRAGMA user_version = {m.Version};", transaction: tx);
            tx.Commit();
            Log.Info(m.Version == 1 ? "Database created (schema v1)." : $"Database upgraded to v{m.Version}: {m.Description}.");
        }
        c.Execute("PRAGMA foreign_keys = ON;");
        return new MigrationResult(from, target, backup);
    }

    static int BrokenReferences(SqliteConnection c, SqliteTransaction tx) => c.Query("PRAGMA foreign_key_check;", transaction: tx).Count();

    /// <summary>Consistent online copy of the database using SQLite's backup API.</summary>
    public void BackupTo(string destinationPath)
    {
        var dir = Path.GetDirectoryName(destinationPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        using var src = Open();
        var destCs = new SqliteConnectionStringBuilder { DataSource = destinationPath, Pooling = false }.ToString();
        using var dst = new SqliteConnection(destCs);
        dst.Open();
        src.BackupDatabase(dst);
    }

    public static void ReleaseAll() => SqliteConnection.ClearAllPools();
}

/// <summary>One upgrade step: turns a database at <c>Version - 1</c> into <c>Version</c> with SQL, C# or both.</summary>
public sealed record Migration(int Version, string Description, string Sql = "", Action<SqliteConnection, SqliteTransaction>? Code = null);

/// <summary>What <see cref="Database.Migrate"/> did.</summary>
public sealed record MigrationResult(int From, int To, string? BackupPath)
{
    public bool Created => From == 0;
    public bool Upgraded => From > 0 && To > From;
}

/// <summary>The database was written by a newer Build Ledger than the one trying to open it.</summary>
public sealed class DatabaseTooNewException(int found, int supported) : Exception(
    $"This data was saved by a newer version of Build Ledger (database v{found}; this version understands up to v{supported}). " +
    "Update Build Ledger to open it. Nothing has been changed.")
{
    public int Found { get; } = found;
    public int Supported { get; } = supported;
}
