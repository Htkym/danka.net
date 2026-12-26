using Danka.NET.Application.Common;
using Danka.NET.Domain.Records;
using Danka.NET.Infrastructure.Protection;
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

    public DankaDbContext OpenContext()
    {
        var connection = EncryptedSqlite.Open(path, keys.DatabaseKey);
        try
        {
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT DatasetId, SchemaVersion, SearchNormalizationVersion FROM DatasetMetadata WHERE Singleton = 1";
            using (var reader = command.ExecuteReader())
                if (!reader.Read() || !Guid.TryParse(reader.GetString(0), out var id) || id != keys.DatasetId || reader.GetInt32(1) != SchemaVersion || reader.GetInt32(2) != 1 || reader.Read())
                    throw new UseCaseException("DATASET_INVALID", "保存データの識別または形式を確認できません。元のデータは変更していません。");
            return DankaDbContext.ForVersion(new DbContextOptionsBuilder<DankaDbContext>().UseSqlite(connection, contextOwnsConnection: true).Options, SchemaVersion, clock);
        }
        catch { connection.Dispose(); throw; }
    }
}
