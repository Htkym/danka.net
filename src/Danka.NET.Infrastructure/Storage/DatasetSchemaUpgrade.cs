using Danka.NET.Domain.Records;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Storage;

internal static class DatasetSchemaUpgrade
{
    internal static void Apply(SqliteConnection connection, int version, CancellationToken token)
    {
        var options = new DbContextOptionsBuilder<DankaDbContext>().UseSqlite(connection).Options;
        using var db = DankaDbContext.ForVersion(options, version);
        DatasetSchemaValidator.Validate(db, version);
        while (version < DatasetMetadata.CurrentSchemaVersion)
        {
            token.ThrowIfCancellationRequested();
            Execute(connection, null, "PRAGMA foreign_keys=OFF");
            try
            {
                using var transaction = connection.BeginTransaction(deferred: false);
                Rebuild(connection, transaction, nameof(DatasetMetadata), version + 1, token);
                switch (version)
                {
                    case 1:
                        Rebuild(connection, transaction, nameof(MapVerificationRecord), 2, token);
                        break;
                    default:
                        throw new InvalidDataException("Missing schema upgrade.");
                }
                DatasetSchemaValidator.Validate(db, ++version, transaction);
                token.ThrowIfCancellationRequested();
                transaction.Commit();
            }
            finally { Execute(connection, null, "PRAGMA foreign_keys=ON"); }
        }
    }

    private static void Rebuild(SqliteConnection connection, SqliteTransaction transaction, string table, int version, CancellationToken token)
    {
        var definitions = DatasetSchemaValidator.TableStatements(table, version);
        var prefix = $"CREATE TABLE \"{table}\"";
        var temporary = "__upgrade_" + table;
        if (definitions.Count == 0 || !definitions[0].StartsWith(prefix, StringComparison.Ordinal)) throw new InvalidOperationException("Trusted table definition was not found.");
        Execute(connection, transaction, $"CREATE TABLE \"{temporary}\"" + definitions[0][prefix.Length..]);
        var columns = new List<string>();
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = $"PRAGMA table_info(\"{table}\")";
            using var reader = command.ExecuteReader();
            while (reader.Read()) columns.Add(reader.GetString(1));
        }
        var names = string.Join(", ", columns.Select(value => $"\"{value}\""));
        var values = string.Join(", ", columns.Select(value => table == nameof(DatasetMetadata) && value == nameof(DatasetMetadata.SchemaVersion)
            ? version.ToString(System.Globalization.CultureInfo.InvariantCulture) : $"\"{value}\""));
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
