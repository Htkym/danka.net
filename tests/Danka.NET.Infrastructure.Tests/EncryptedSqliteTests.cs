using System.Security.Cryptography;
using System.Text;
using Danka.NET.Infrastructure.Storage;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Tests;

public sealed class EncryptedSqliteTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "Danka.NET.Tests", Guid.NewGuid().ToString("N"));
    private readonly byte[] _key = RandomNumberGenerator.GetBytes(32);
    public EncryptedSqliteTests() => Directory.CreateDirectory(_directory);

    [Fact, Trait("Acceptance", "T-P0-04"), Trait("Acceptance", "T-SAFE-01")]
    public void RealEncryptedDatabaseAndWalRejectWrongKeysAndContainNoPlaintext()
    {
        var path = Path.Combine(_directory, "data.db");
        var marker = "FICTIONAL_PRIVATE_RECORD_0123456789_髙﨑";
        using (var connection = EncryptedSqlite.Open(path, _key, create: true))
        {
            Assert.Equal("3.53.4", connection.ServerVersion);
            Assert.Equal("chacha20", Scalar(connection, "PRAGMA cipher"));
            Assert.Equal(1L, Convert.ToInt64(Scalar(connection, "PRAGMA hmac_check"), System.Globalization.CultureInfo.InvariantCulture));
            Assert.Equal(1L, Scalar(connection, "PRAGMA foreign_keys"));
            Assert.Equal(2L, Scalar(connection, "PRAGMA temp_store"));
            Assert.Equal("wal", Scalar(connection, "PRAGMA journal_mode=WAL"));
            Execute(connection, "CREATE TABLE Probe (Id INTEGER PRIMARY KEY, Value TEXT NOT NULL); PRAGMA wal_autocheckpoint=0;");
            using var insert = connection.CreateCommand();
            insert.CommandText = "INSERT INTO Probe (Value) VALUES ($value)";
            insert.Parameters.AddWithValue("$value", marker);
            insert.ExecuteNonQuery();
            AssertNoPlaintext(path, marker);
            Assert.True(File.Exists(path + "-wal"));
            AssertNoPlaintext(path + "-wal", marker);
            AssertNoPlaintext(path + "-shm", marker);
            Assert.False(ReadPhysicalBytes(path).AsSpan().StartsWith("SQLite format 3"u8));
        }
        var before = SHA256.HashData(File.ReadAllBytes(path));
        using (var wrong = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false, Mode = SqliteOpenMode.ReadWrite }.ToString()))
        {
            wrong.Open();
            Assert.Throws<SqliteException>(() => Scalar(wrong, "SELECT count(*) FROM sqlite_schema"));
        }
        Assert.Throws<SqliteException>(() => EncryptedSqlite.Open(path, new byte[32]));
        Assert.Equal(before, SHA256.HashData(File.ReadAllBytes(path)));
        using var reopened = EncryptedSqlite.Open(path, _key);
        Assert.Equal(marker, Scalar(reopened, "SELECT Value FROM Probe"));
    }

    [Fact, Trait("Acceptance", "T-ARC-02"), Trait("Acceptance", "T-P0-04")]
    public void EfCoreUsesEncryptedNativeLibraryAndEnforcesForeignKeysAndRevision()
    {
        using var connection = EncryptedSqlite.Open(Path.Combine(_directory, "ef.db"), _key, create: true);
        var options = new DbContextOptionsBuilder<ProbeContext>().UseSqlite(connection).Options;
        using (var context = new ProbeContext(options))
        {
            context.Database.EnsureCreated();
            context.Parents.Add(new Parent { Id = 1, Value = "fictional" });
            context.SaveChanges();
        }
        Assert.Throws<SqliteException>(() => Execute(connection, "INSERT INTO Children (Id, ParentId) VALUES (1, 99)"));
        Assert.Throws<SqliteException>(() => Execute(connection, "INSERT INTO Parents (Id, Value, Revision) VALUES (2, 'invalid', -1)"));
        using var one = new ProbeContext(options);
        using var two = new ProbeContext(options);
        var first = one.Parents.Single(); var stale = two.Parents.Single();
        first.Value = "new"; first.Revision++; one.SaveChanges();
        stale.Value = "stale"; stale.Revision++;
        Assert.Throws<DbUpdateConcurrencyException>(() => two.SaveChanges());
        Assert.Equal("new", Scalar(connection, "SELECT Value FROM Parents WHERE Id=1"));
    }

    [Fact, Trait("Acceptance", "T-SAFE-04"), Trait("Acceptance", "T-P0-04")]
    public void BackupDatabasePreservesEncryptionAndCommittedSnapshot()
    {
        var sourcePath = Path.Combine(_directory, "source.db");
        var targetPath = Path.Combine(_directory, "snapshot.db");
        using var source = EncryptedSqlite.Open(sourcePath, _key, create: true);
        Execute(source, "PRAGMA journal_mode=WAL; CREATE TABLE Probe (Id INTEGER PRIMARY KEY, Value TEXT NOT NULL); INSERT INTO Probe VALUES (1,'fixture_snapshot_secret');");
        using (var target = EncryptedSqlite.Open(targetPath, _key, create: true)) source.BackupDatabase(target);
        Execute(source, "INSERT INTO Probe VALUES (2,'later')");
        using var restored = EncryptedSqlite.Open(targetPath, _key);
        Assert.Equal(1L, Scalar(restored, "SELECT count(*) FROM Probe"));
        Assert.Equal("ok", Scalar(restored, "PRAGMA integrity_check"));
        AssertNoPlaintext(targetPath, "fixture_snapshot_secret");
        Assert.Throws<SqliteException>(() => EncryptedSqlite.Open(targetPath, new byte[32]));
    }

    private static object? Scalar(SqliteConnection connection, string sql) { using var command = connection.CreateCommand(); command.CommandText = sql; return command.ExecuteScalar(); }
    private static void Execute(SqliteConnection connection, string sql) { using var command = connection.CreateCommand(); command.CommandText = sql; command.ExecuteNonQuery(); }
    private static void AssertNoPlaintext(string path, string text) => Assert.Equal(-1, ReadPhysicalBytes(path).AsSpan().IndexOf(Encoding.UTF8.GetBytes(text)));
    private static byte[] ReadPhysicalBytes(string path)
    {
        using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var copy = new MemoryStream();
        file.CopyTo(copy);
        return copy.ToArray();
    }
    public void Dispose()
    {
        CryptographicOperations.ZeroMemory(_key);
        // This instance created and owns this exact directory; no user-selected path is removed.
        Directory.Delete(_directory, recursive: true);
    }

    private sealed class ProbeContext(DbContextOptions<ProbeContext> options) : DbContext(options)
    {
        public DbSet<Parent> Parents => Set<Parent>();
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Parent>().ToTable("Parents", table => table.HasCheckConstraint("CK_Revision", "Revision >= 1"));
            modelBuilder.Entity<Parent>().Property(value => value.Revision).IsConcurrencyToken();
            modelBuilder.Entity<Child>().ToTable("Children").HasOne<Parent>().WithMany().HasForeignKey(value => value.ParentId).OnDelete(DeleteBehavior.Restrict);
        }
    }
    private sealed class Parent { public int Id { get; set; } public string Value { get; set; } = ""; public long Revision { get; set; } = 1; }
    private sealed class Child { public int Id { get; set; } public int ParentId { get; set; } }
}
