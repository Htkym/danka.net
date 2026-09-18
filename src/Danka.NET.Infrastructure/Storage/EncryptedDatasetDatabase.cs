using Danka.NET.Application.Common;
using Danka.NET.Infrastructure.Protection;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Storage;

/// <summary>Opens an existing dataset. The workspace, not this factory, owns the shared key lifetime.</summary>
public sealed class EncryptedDatasetDatabase(string databasePath, DatasetKeys keys, TimeProvider? timeProvider = null)
{
    private readonly string path = Path.GetFullPath(databasePath);
    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;
    public Guid DatasetId => keys.DatasetId;

    public DankaDbContext OpenContext()
    {
        var connection = EncryptedSqlite.Open(path, keys.DatabaseKey);
        try
        {
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT DatasetId, SchemaVersion, SearchNormalizationVersion FROM DatasetMetadata WHERE Singleton = 1";
            using (var reader = command.ExecuteReader())
                if (!reader.Read() || !Guid.TryParse(reader.GetString(0), out var id) || id != keys.DatasetId || reader.GetInt32(1) != 1 || reader.GetInt32(2) != 1 || reader.Read())
                    throw new UseCaseException("DATASET_INVALID", "保存データの識別または形式を確認できません。元のデータは変更していません。");
            return new DankaDbContext(new DbContextOptionsBuilder<DankaDbContext>().UseSqlite(connection, contextOwnsConnection: true).Options, clock);
        }
        catch { connection.Dispose(); throw; }
    }
}
