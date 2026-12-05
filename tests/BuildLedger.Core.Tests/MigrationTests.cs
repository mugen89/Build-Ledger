using BuildLedger.Core.Data;
using Dapper;

namespace BuildLedger.Core.Tests;

/// <summary>The schema upgrade path that keeps people's data working when a new version changes the database.</summary>
public sealed class MigrationTests : IDisposable
{
    readonly string _dir = Directory.CreateTempSubdirectory("bl-migrate-").FullName;
    string DbPath => Path.Combine(_dir, "Data", "ledger.db");
    string BackupDir => Path.Combine(_dir, "Backups");

    public void Dispose()
    {
        Database.ReleaseAll();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    static IReadOnlyList<Migration> Steps(params Migration[] extra) => [.. Database.Migrations, .. extra];

    static long UserVersion(Database db)
    {
        using var c = db.Open();
        return c.ExecuteScalar<long>("PRAGMA user_version;");
    }

    [Fact]
    public void A_new_database_is_created_at_the_current_version_without_a_backup()
    {
        var db = new Database(DbPath);
        var result = db.Initialize(BackupDir);

        Assert.True(result.Created);
        Assert.False(result.Upgraded);
        Assert.Equal(Database.SchemaVersion, UserVersion(db));
        Assert.False(Directory.Exists(BackupDir) && Directory.EnumerateFiles(BackupDir).Any());

        var again = db.Initialize(BackupDir);
        Assert.False(again.Created || again.Upgraded);
    }

    [Fact]
    public void An_existing_database_is_backed_up_then_upgraded_keeping_its_data()
    {
        var db = new Database(DbPath);
        db.Initialize(BackupDir);
        using (var c = db.Open())
            c.Execute("INSERT INTO meta(key, value) VALUES ('kept', 'yes');");

        int next = Database.SchemaVersion + 1;
        var result = db.Migrate(Steps(
            new Migration(next, "Add a mood column", "CREATE TABLE moods (id INTEGER PRIMARY KEY, name TEXT NOT NULL);"),
            new Migration(next + 1, "Seed moods", Code: (c, tx) => c.Execute("INSERT INTO moods(name) VALUES ('calm'), ('storm');", transaction: tx))),
            BackupDir);

        Assert.True(result.Upgraded);
        Assert.Equal(Database.SchemaVersion, result.From);
        Assert.Equal(next + 1, result.To);
        Assert.Equal(next + 1, UserVersion(db));
        Assert.True(File.Exists(result.BackupPath));
        Assert.StartsWith("premigration_v", Path.GetFileName(result.BackupPath));

        using var check = db.Open();
        Assert.Equal("yes", check.ExecuteScalar<string>("SELECT value FROM meta WHERE key = 'kept'"));
        Assert.Equal(2, check.ExecuteScalar<long>("SELECT count(*) FROM moods"));
        Assert.Equal(1, check.ExecuteScalar<long>("PRAGMA foreign_keys;"));
    }

    [Fact]
    public void A_failing_step_leaves_the_database_at_the_last_good_version()
    {
        var db = new Database(DbPath);
        db.Initialize(BackupDir);
        int next = Database.SchemaVersion + 1;

        Assert.ThrowsAny<Exception>(() => db.Migrate(Steps(
            new Migration(next, "Good", "CREATE TABLE good (id INTEGER PRIMARY KEY);"),
            new Migration(next + 1, "Bad", "CREATE TABLE half (id INTEGER); THIS IS NOT SQL;")), BackupDir));

        Assert.Equal(next, UserVersion(db));
        using var c = db.Open();
        Assert.Equal(0, c.ExecuteScalar<long>("SELECT count(*) FROM sqlite_master WHERE name = 'half'"));
        Assert.Equal(1, c.ExecuteScalar<long>("SELECT count(*) FROM sqlite_master WHERE name = 'good'"));
    }

    [Fact]
    public void A_step_that_breaks_references_is_rolled_back()
    {
        var db = new Database(DbPath);
        db.Initialize(BackupDir);
        int next = Database.SchemaVersion + 1;
        db.Migrate(Steps(new Migration(next, "Parents and children",
            "CREATE TABLE parents (id INTEGER PRIMARY KEY); CREATE TABLE children (id INTEGER PRIMARY KEY, parent_id INTEGER REFERENCES parents(id));" +
            "INSERT INTO parents(id) VALUES (1); INSERT INTO children(parent_id) VALUES (1);")));

        var ex = Assert.Throws<InvalidOperationException>(() => db.Migrate(Steps(
            new Migration(next, "Parents and children", ""),
            new Migration(next + 1, "Oops", "DELETE FROM parents;"))));

        Assert.Contains("references", ex.Message);
        Assert.Equal(next, UserVersion(db));
        using var c = db.Open();
        Assert.Equal(1, c.ExecuteScalar<long>("SELECT count(*) FROM parents"));
    }

    [Fact]
    public void A_database_from_a_newer_app_is_refused_untouched()
    {
        var db = new Database(DbPath);
        db.Initialize(BackupDir);
        int future = Database.SchemaVersion + 5;
        using (var c = db.Open()) c.Execute($"PRAGMA user_version = {future};");

        var ex = Assert.Throws<DatabaseTooNewException>(() => db.Initialize(BackupDir));

        Assert.Equal(future, ex.Found);
        Assert.Equal(Database.SchemaVersion, ex.Supported);
        Assert.Contains("newer version", ex.Message);
        Assert.Equal(future, UserVersion(db));
    }

    [Fact]
    public void Migration_numbers_must_run_without_gaps()
    {
        var db = new Database(DbPath);
        Assert.Throws<InvalidOperationException>(() => db.Migrate(Steps(new Migration(Database.SchemaVersion + 2, "Skipped one", "SELECT 1;"))));
    }

    [Fact]
    public void The_ledger_reports_what_happened_to_the_schema()
    {
        var ledger = new Ledger(new AppPaths(_dir));
        ledger.Initialize();
        Assert.True(ledger.LastMigration!.Created);
    }
}
