using System.Text;
using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Records;
using Danka.NET.Infrastructure.Protection;
using Danka.NET.Infrastructure.Storage;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Tests.Storage;

public sealed class PortableTableCodecTests : IDisposable
{
    private readonly WorkspaceFixture initializedProvider = new();
    public void Dispose() => initializedProvider.Dispose();
    [Fact]
    public async Task InspectsTheFixedInventoryAndRoundTripsRawRowsWithoutCredentialState()
    {
        await using var source = await OpenAsync();
        var personId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        using (var db = Context(source))
        {
            db.AddRange(
                new Person { Id = personId, NameRaw = "髙﨑辻\U000E0100", SearchKey = "髙﨑", BirthDate = new HistoricalDate { RawText = "昭和某年" } },
                new AppUser { Id = userId, LoginName = "editor", NormalizedLoginName = "EDITOR", DisplayNameRaw = "記録者", Role = UserRole.Editor, CredentialHash = "source-secret", CredentialProfileVersion = 9, FailedAttemptCount = 4, LockoutUntilUtc = DateTimeOffset.UtcNow, CredentialUpdatedAtUtc = DateTimeOffset.UtcNow, SecurityVersion = 7 });
            await db.SaveChangesAsync();
        }

        var inventory = await PortableTableCodec.InspectAsync(source);
        Assert.Equal(30, inventory.Length);
        Assert.Equal(PortableTableCodec.Tables, inventory.Select(value => value.Table));
        Assert.All(inventory, value => Assert.Equal("data/" + value.Table.ToLowerInvariant() + ".jsonl", value.LogicalPath));
        Assert.DoesNotContain(inventory.Single(value => value.Table == "AppUser").Columns, value => value.Name == "CredentialHash");

        var sources = PortableTableCodec.CreateSources(source);
        Assert.Equal(34, sources.Count);
        Assert.Contains(sources, value => value.Name == "schema/portable-v1.json");
        var personJson = await WriteAsync(sources, "data/person.jsonl");
        var userJson = await WriteAsync(sources, "data/appuser.jsonl");
        using (var row = System.Text.Json.JsonDocument.Parse(personJson))
            Assert.Equal("髙﨑辻\U000E0100", row.RootElement.GetProperty("NameRaw").GetString());
        Assert.Contains(personId.ToString(), personJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("source-secret", userJson, StringComparison.Ordinal);
        Assert.DoesNotContain("CredentialHash", userJson, StringComparison.Ordinal);

        await using var destination = await OpenAsync();
        await using (var transaction = await destination.BeginTransactionAsync())
        {
            await ExecuteAsync(destination, (SqliteTransaction)transaction, "PRAGMA defer_foreign_keys = ON");
            Assert.Equal(1, await PortableTableCodec.ImportTableAsync(destination, "data/appuser.jsonl", AsStream(userJson)));
            Assert.Equal(1, await PortableTableCodec.ImportTableAsync(destination, "data/person.jsonl", AsStream(personJson)));
            await transaction.CommitAsync();
        }
        using var check = Context(destination);
        var person = await check.Set<Person>().SingleAsync();
        Assert.Equal(personId, person.Id);
        Assert.Equal("髙﨑辻\U000E0100", person.NameRaw);
        Assert.Equal("昭和某年", person.BirthDate!.RawText);
        var user = await check.Set<AppUser>().SingleAsync();
        Assert.Equal(userId, user.Id);
        Assert.Equal(UserRole.Editor, user.Role);
        Assert.Equal(UserStatus.Active, user.Status);
        Assert.Equal("disabled-until-reset", user.CredentialHash);
        Assert.Equal(1, user.CredentialProfileVersion);
        Assert.Equal(0, user.FailedAttemptCount);
        Assert.Null(user.LockoutUntilUtc);
        Assert.Equal(DateTimeOffset.UnixEpoch, user.CredentialUpdatedAtUtc);
        Assert.Equal(1, user.SecurityVersion);
    }

    [Fact]
    public async Task RejectsUnknownPathsAndInvalidJsonRowsBeforeTheCallerRollsBack()
    {
        await using var source = await OpenAsync();
        using (var db = Context(source))
        {
            db.Add(new Person { Id = Guid.NewGuid(), NameRaw = "架空", SearchKey = "架空" });
            await db.SaveChangesAsync();
        }
        var json = await WriteAsync(PortableTableCodec.CreateSources(source), "data/person.jsonl");
        var row = json.TrimEnd('\n');
        var duplicate = row[..^1] + ",\"Id\":\"00000000-0000-0000-0000-000000000001\"}";
        var unknown = row.Replace("\"NameRaw\"", "\"UnknownColumn\"", StringComparison.Ordinal);

        await using var destination = await OpenAsync();
        await Assert.ThrowsAsync<InvalidDataException>(() => PortableTableCodec.ImportTableAsync(destination, "data/unknown.jsonl", AsStream(row)));
        await using (var transaction = await destination.BeginTransactionAsync())
        {
            await ExecuteAsync(destination, (SqliteTransaction)transaction, "PRAGMA defer_foreign_keys = ON");
            await Assert.ThrowsAsync<InvalidDataException>(() => PortableTableCodec.ImportTableAsync(destination, "data/person.jsonl", AsStream(duplicate)));
            await Assert.ThrowsAsync<InvalidDataException>(() => PortableTableCodec.ImportTableAsync(destination, "data/person.jsonl", AsStream(unknown)));
            await transaction.RollbackAsync();
        }
        using var command = destination.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM \"Person\"";
        Assert.Equal(0L, Convert.ToInt64(await command.ExecuteScalarAsync()));
    }

    private static async Task<SqliteConnection> OpenAsync()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        using var db = Context(connection);
        await db.Database.EnsureCreatedAsync();
        return connection;
    }

    private static DankaDbContext Context(SqliteConnection connection) => new(new DbContextOptionsBuilder<DankaDbContext>().UseSqlite(connection).Options);

    private static async Task<string> WriteAsync(IReadOnlyList<ArchiveSourceEntry> entries, string name)
    {
        var entry = Assert.Single(entries, value => value.Name == name);
        await using var stream = new MemoryStream();
        await entry.WriteAsync(stream, default);
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static MemoryStream AsStream(string value) => new(Encoding.UTF8.GetBytes(value), writable: false);

    private static async Task ExecuteAsync(SqliteConnection connection, SqliteTransaction transaction, string sql)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }
}
