using System.Data.Common;
using Danka.NET.Application.Common;
using Danka.NET.Domain.Records;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Storage;

/// <summary>Compare with a fresh, empty schema created only from this application's trusted model.</summary>
internal static class DatasetSchemaValidator
{
    private static readonly Lazy<string[]> Expected = new(() => CreateExpected(DatasetMetadata.CurrentSchemaVersion));
    private static readonly Lazy<string[]> Version1 = new(() => CreateExpected(1));

    internal static void Validate(DankaDbContext database, int version = DatasetMetadata.CurrentSchemaVersion)
    {
        var expected = version switch { 1 => Version1.Value, DatasetMetadata.CurrentSchemaVersion => Expected.Value, _ => throw new ArgumentOutOfRangeException(nameof(version)) };
        if (!ReadSchema(database.Database.GetDbConnection()).SequenceEqual(expected, StringComparer.Ordinal))
            throw new UseCaseException("SCHEMA_UNSUPPORTED", "保存データの構造が対応形式と一致しません。元のデータは変更していません。");
    }

    internal static IReadOnlyList<string> TableStatements(string tableName) => Expected.Value.Select(row => row.Split('\0'))
        .Where(row => row[2] == tableName).OrderByDescending(row => row[0] == "table").Select(row => row[3]).ToArray();

    private static string[] CreateExpected(int version)
    {
        // This memory-only reference contains no user data and executes only compiled application schema.
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        var options = new DbContextOptionsBuilder<DankaDbContext>().UseSqlite(connection).Options;
        using DankaDbContext db = version == 1 ? new Version1DatasetContext(options) : new DankaDbContext(options);
        db.Database.EnsureCreated();
        return ReadSchema(connection);
    }

    private static string[] ReadSchema(DbConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT type, name, tbl_name, sql FROM sqlite_schema WHERE name NOT GLOB 'sqlite_*' ORDER BY type, name";
        using var reader = command.ExecuteReader();
        var rows = new List<string>();
        while (reader.Read()) rows.Add(string.Join('\0', reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.IsDBNull(3) ? "" : reader.GetString(3)));
        return rows.ToArray();
    }
}
