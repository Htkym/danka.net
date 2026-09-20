using Danka.NET.Domain.Records;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Storage;

/// <summary>Rebuilds only the two changed tables, inside an unpublished generation copied from a verified version1.</summary>
internal static class DatasetSchemaUpgrade
{
    internal static void UpgradeVersion1(SqliteConnection connection, CancellationToken token)
    {
        using (var original = new DankaDbContext(new DbContextOptionsBuilder<DankaDbContext>().UseSqlite(connection).Options))
            DatasetSchemaValidator.Validate(original, 1);
        token.ThrowIfCancellationRequested();
        Execute(connection, null, "PRAGMA foreign_keys=OFF");
        try
        {
            using var transaction = connection.BeginTransaction(deferred: false);
            Rebuild(connection, transaction, nameof(DatasetMetadata),
                ["Singleton", "DatasetId", "SchemaVersion", "TempleNameRaw", "IsDemo", "ContentChangeSequence", "SearchNormalizationVersion"], token);
            Rebuild(connection, transaction, nameof(MapVerificationRecord),
                ["Id", "CreatedAtUtc", "UpdatedAtUtc", "Revision", "MapDocumentId", "SourceRevisionId", "ShapeId", "BurialSpaceId", "ContentDigest", "Result", "CheckedByUserId", "CheckedAtUtc", "ReasonRaw"], token);
            token.ThrowIfCancellationRequested();
            transaction.Commit();
        }
        finally { Execute(connection, null, "PRAGMA foreign_keys=ON"); }
    }

    private static void Rebuild(SqliteConnection connection, SqliteTransaction transaction, string table, string[] columns, CancellationToken token)
    {
        var definitions = DatasetSchemaValidator.TableStatements(table);
        var prefix = $"CREATE TABLE \"{table}\"";
        var temporary = "__upgrade_" + table;
        if (definitions.Count == 0 || !definitions[0].StartsWith(prefix, StringComparison.Ordinal)) throw new InvalidOperationException("Trusted table definition was not found.");
        Execute(connection, transaction, $"CREATE TABLE \"{temporary}\"" + definitions[0][prefix.Length..]);
        var names = string.Join(", ", columns.Select(value => $"\"{value}\""));
        var values = string.Join(", ", columns.Select(value => table == nameof(DatasetMetadata) && value == nameof(DatasetMetadata.SchemaVersion)
            ? DatasetMetadata.CurrentSchemaVersion.ToString(System.Globalization.CultureInfo.InvariantCulture) : $"\"{value}\""));
        Execute(connection, transaction, $"INSERT INTO \"{temporary}\" ({names}) SELECT {values} FROM \"{table}\"");
        token.ThrowIfCancellationRequested();
        Execute(connection, transaction, $"DROP TABLE \"{table}\"");
        Execute(connection, transaction, $"ALTER TABLE \"{temporary}\" RENAME TO \"{table}\"");
        foreach (var statement in definitions.Skip(1)) Execute(connection, transaction, statement);
    }

    private static void Execute(SqliteConnection connection, SqliteTransaction? transaction, string sql)
    {
        using var command = connection.CreateCommand(); command.Transaction = transaction; command.CommandText = sql; command.ExecuteNonQuery();
    }
}
