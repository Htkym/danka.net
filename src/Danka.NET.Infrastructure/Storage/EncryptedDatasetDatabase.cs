using Danka.NET.Application.Common;
using Danka.NET.Domain.Records;
using Danka.NET.Infrastructure.Protection;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Storage;

/// <summary>Opens an existing dataset. The workspace, not this factory, owns the shared key lifetime.</summary>
public sealed class EncryptedDatasetDatabase
{
    private readonly string path;
    private readonly DatasetKeys keys;
    private readonly TimeProvider clock;
    internal int SchemaVersion { get; }
    public EncryptedDatasetDatabase(string databasePath, DatasetKeys keys, TimeProvider? timeProvider = null)
        : this(databasePath, keys, timeProvider, DatasetMetadata.CurrentSchemaVersion) { }
    internal EncryptedDatasetDatabase(string databasePath, DatasetKeys keys, TimeProvider? timeProvider, int schemaVersion)
    {
        path = Path.GetFullPath(databasePath); this.keys = keys; clock = timeProvider ?? TimeProvider.System; SchemaVersion = schemaVersion;
        if (schemaVersion is < 1 or > DatasetMetadata.CurrentSchemaVersion) throw new ArgumentOutOfRangeException(nameof(schemaVersion));
    }
    public Guid DatasetId => keys.DatasetId;

    private readonly Stack<SqliteConnection> idle = new();
    private CancellationToken? session;

    internal void SetSession(CancellationToken? value)
    {
        lock (idle)
        {
            session = value;
            while (idle.TryPop(out var connection)) connection.Dispose();
        }
    }

    internal (SqliteConnection Connection, CancellationToken? Session) Rent()
    {
        CancellationToken? owner;
        lock (idle)
        {
            owner = session;
            if (idle.TryPop(out var existing)) return (existing, owner);
        }
        var connection = EncryptedSqlite.Open(path, keys.DatabaseKey);
        try
        {
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA journal_mode=WAL";
            if (!Equals(command.ExecuteScalar(), "wal")) throw new InvalidDataException("Encrypted WAL is unavailable.");
            command.CommandText = "PRAGMA synchronous=NORMAL; PRAGMA cache_size=-32768";
            command.ExecuteNonQuery();
            return (connection, owner);
        }
        catch { connection.Dispose(); throw; }
    }

    internal void Return(SqliteConnection connection, CancellationToken? owner)
    {
        lock (idle)
        {
            if (owner is { IsCancellationRequested: false } && owner == session && idle.Count < 2 && connection.State == System.Data.ConnectionState.Open)
            {
                idle.Push(connection);
                return;
            }
        }
        connection.Dispose();
    }

    internal DankaDbContext CreateContext(SqliteConnection connection) =>
        DankaDbContext.ForVersion(new DbContextOptionsBuilder<DankaDbContext>().UseSqlite(connection).Options, SchemaVersion, clock);

    internal SqliteConnection OpenVerifiedConnection()
    {
        var connection = EncryptedSqlite.Open(path, keys.DatabaseKey);
        try
        {
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT DatasetId, SchemaVersion, SearchNormalizationVersion FROM DatasetMetadata WHERE Singleton = 1";
            using (var reader = command.ExecuteReader())
                if (!reader.Read() || !Guid.TryParse(reader.GetString(0), out var id) || id != keys.DatasetId || reader.GetInt32(1) != SchemaVersion || reader.GetInt32(2) != (SchemaVersion < 3 ? 1 : 2) || reader.Read())
                    throw new UseCaseException("DATASET_INVALID", "保存データの識別または形式を確認できません。元のデータは変更していません。");
            return connection;
        }
        catch { connection.Dispose(); throw; }
    }

    public DankaDbContext OpenContext()
    {
        var connection = OpenVerifiedConnection();
        try
        {
            return DankaDbContext.ForVersion(new DbContextOptionsBuilder<DankaDbContext>().UseSqlite(connection, contextOwnsConnection: true).Options, SchemaVersion, clock);
        }
        catch { connection.Dispose(); throw; }
    }
}
