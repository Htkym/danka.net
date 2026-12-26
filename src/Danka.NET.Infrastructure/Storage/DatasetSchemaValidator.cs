using System.Data.Common;
using System.Security.Cryptography;
using System.Text;
using Danka.NET.Application.Common;
using Danka.NET.Domain.Records;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Storage;

/// <summary>Compare with a fresh, empty schema created only from this application's trusted model.</summary>
internal static class DatasetSchemaValidator
{
    private static readonly Lazy<string[]>[] Schemas = Enumerable.Range(1, DatasetMetadata.CurrentSchemaVersion)
        .Select(version => new Lazy<string[]>(() => CreateExpected(version))).ToArray();

    internal const string CurrentFingerprint = "0EA8F696F340C6D238FCFF8CBABF6620C4E424A2FE189D23FB562C6B22F530CC";
    internal static string Fingerprint(DbConnection connection) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\0', ReadSchema(connection)))));

    private static string[] Expected(int version) => version is >= 1 and <= DatasetMetadata.CurrentSchemaVersion
        ? Schemas[version - 1].Value : throw new ArgumentOutOfRangeException(nameof(version));

    internal static void Validate(DankaDbContext database, int version = DatasetMetadata.CurrentSchemaVersion, DbTransaction? transaction = null)
    {
        var expected = Expected(version);
        if (!ReadSchema(database.Database.GetDbConnection(), transaction).SequenceEqual(expected, StringComparer.Ordinal))
            throw new UseCaseException("SCHEMA_UNSUPPORTED", "保存データの構造が対応形式と一致しません。元のデータは変更していません。");
    }

    internal static IReadOnlyList<string> TableStatements(string tableName, int version = DatasetMetadata.CurrentSchemaVersion) => Expected(version).Select(row => row.Split('\0'))
        .Where(row => row[2] == tableName && row[0] != "trigger" && row[1] != "IX_DeathCalendar").OrderByDescending(row => row[0] == "table").Select(row => row[3]).ToArray();

    private static string[] CreateExpected(int version)
    {
        // This memory-only reference contains no user data and executes only compiled application schema.
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        var options = new DbContextOptionsBuilder<DankaDbContext>().UseSqlite(connection).Options;
        using DankaDbContext db = DankaDbContext.ForVersion(options, version);
        db.CreateSchema();
        return ReadSchema(connection);
    }

    private static string[] ReadSchema(DbConnection connection, DbTransaction? transaction = null)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT type, name, tbl_name, sql FROM sqlite_schema WHERE name NOT GLOB 'sqlite_*' ORDER BY type, name";
        using var reader = command.ExecuteReader();
        var rows = new List<string>();
        while (reader.Read()) rows.Add(string.Join('\0', reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.IsDBNull(3) ? "" : reader.GetString(3)));
        return rows.ToArray();
    }
}
