using System.Data.Common;
using Danka.NET.Application.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Storage;

/// <summary>Compare with a fresh, empty schema created only from this application's trusted model.</summary>
internal static class DatasetSchemaValidator
{
    private static readonly Lazy<string[]> Expected = new(CreateExpected);

    internal static void Validate(DankaDbContext database)
    {
        if (!ReadSchema(database.Database.GetDbConnection()).SequenceEqual(Expected.Value, StringComparer.Ordinal))
            throw new UseCaseException("SCHEMA_UNSUPPORTED", "保存データの構造が対応形式と一致しません。元のデータは変更していません。");
    }

    private static string[] CreateExpected()
    {
        // This memory-only reference contains no user data and executes only compiled application schema.
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var db = new DankaDbContext(new DbContextOptionsBuilder<DankaDbContext>().UseSqlite(connection).Options);
        db.Database.EnsureCreated();
        return ReadSchema(connection);
    }

    private static string[] ReadSchema(DbConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT type, name, tbl_name, sql FROM sqlite_schema WHERE name NOT LIKE 'sqlite_%' ORDER BY type, name";
        using var reader = command.ExecuteReader();
        var rows = new List<string>();
        while (reader.Read()) rows.Add(string.Join('\0', reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.IsDBNull(3) ? "" : reader.GetString(3)));
        return rows.ToArray();
    }
}
