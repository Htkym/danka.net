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
        var auditId = Guid.NewGuid();
        const string businessNote = "CredentialHash and FailedAttemptCount are literal business text.";
        var audit = new AuditEvent
        {
            Id = auditId,
            ActorKind = ActorKind.System,
            OccurredAtUtc = new DateTimeOffset(2026, 9, 21, 12, 34, 56, TimeSpan.Zero),
            OperationId = Guid.NewGuid(),
            EntityType = nameof(AppUser),
            EntityId = userId,
            Action = "AuthenticationFailed",
            BeforeAfterJson = $$"""{"formatVersion":1,"FailedAttemptCount":4,"before":{"LOCKOUTUNTILUTC":"2026-09-21T12:39:56.0000000+00:00","CredentialHash":"removed","businessNoteRaw":"{{businessNote}}"},"rows":[{"SecurityVersion":7,"CredentialProfileVersion":9,"CredentialUpdatedAtUtc":"2026-09-21T12:34:56.0000000+00:00"},{"LockoutUntilUtc":null,"other":"{{businessNote}}"}]}"""
        };
        using (var db = Context(source))
        {
            db.AddRange(
                new Person { Id = personId, NameRaw = "髙﨑辻\U000E0100", SearchKey = "髙﨑", BirthDate = new HistoricalDate { RawText = "昭和某年" } },
                new AppUser { Id = userId, LoginName = "editor", NormalizedLoginName = "EDITOR", DisplayNameRaw = "記録者", Role = UserRole.Editor, CredentialHash = "source-secret", CredentialProfileVersion = 9, FailedAttemptCount = 4, LockoutUntilUtc = DateTimeOffset.UtcNow, CredentialUpdatedAtUtc = DateTimeOffset.UtcNow, SecurityVersion = 7 },
                audit);
            await db.SaveChangesAsync();
        }

        var inventory = await PortableTableCodec.InspectAsync(source);
        Assert.Equal(36, inventory.Length);
        Assert.Equal(PortableTableCodec.Tables, inventory.Select(value => value.Table));
        Assert.All(inventory, value => Assert.Equal("data/" + value.Table.ToLowerInvariant() + ".jsonl", value.LogicalPath));
        Assert.DoesNotContain(inventory.Single(value => value.Table == "AppUser").Columns, value => value.Name == "CredentialHash");

        var sources = PortableTableCodec.CreateSources(source);
        Assert.Equal(40, sources.Count);
        Assert.Contains(sources, value => value.Name == "schema/portable-v1.json");
        var householdColumns = await WriteAsync(sources, "csv/households.csv");
        Assert.DoesNotContain("\"ReadingRaw\"", householdColumns);
        Assert.Contains("\"MaintenanceFeeYen\"", householdColumns);
        Assert.Contains("\"GraveStatus\"", householdColumns);
        Assert.Contains("\"BuddhaCountOverride\"", householdColumns);
        var personJson = await WriteAsync(sources, "data/person.jsonl");
        var userJson = await WriteAsync(sources, "data/appuser.jsonl");
        var auditJson = await WriteAsync(sources, "data/auditevent.jsonl");
        var schemaJson = await WriteAsync(sources, "schema/portable-v1.json");
        using (var row = System.Text.Json.JsonDocument.Parse(personJson))
            Assert.Equal("髙﨑辻\U000E0100", row.RootElement.GetProperty("NameRaw").GetString());
        Assert.Contains(personId.ToString(), personJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("source-secret", userJson, StringComparison.Ordinal);
        Assert.DoesNotContain("CredentialHash", userJson, StringComparison.Ordinal);
        using (var row = System.Text.Json.JsonDocument.Parse(auditJson))
        {
            Assert.False(row.RootElement.TryGetProperty("Reason", out _));
            Assert.Equal(audit.Sequence, row.RootElement.GetProperty("Sequence").GetInt64());
            Assert.Equal(auditId, row.RootElement.GetProperty("Id").GetGuid());
            Assert.Equal("System", row.RootElement.GetProperty("ActorKind").GetString());
            Assert.Equal("AuthenticationFailed", row.RootElement.GetProperty("Action").GetString());
            Assert.Equal(audit.OccurredAtUtc, DateTimeOffset.ParseExact(row.RootElement.GetProperty("OccurredAtUtc").GetString()!, "O", null));
            using var payload = System.Text.Json.JsonDocument.Parse(row.RootElement.GetProperty("BeforeAfterJson").GetString()!);
            AssertNoSecretProperties(payload.RootElement);
            Assert.Equal(businessNote, payload.RootElement.GetProperty("before").GetProperty("businessNoteRaw").GetString());
            Assert.Equal(businessNote, payload.RootElement.GetProperty("rows")[1].GetProperty("other").GetString());
        }
        using (var schema = System.Text.Json.JsonDocument.Parse(schemaJson))
            Assert.Contains("LockoutUntilUtc", schema.RootElement.GetProperty("omittedSecrets").GetProperty("AuditEvent.BeforeAfterJson").EnumerateArray().Select(value => value.GetString()!));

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

    [Theory]
    [InlineData(1, 30)]
    [InlineData(2, 30)]
    [InlineData(3, 33)]
    [InlineData(4, 34)]
    public async Task LegacyPortableRowsUseTheOriginalColumnsAndLogicalTypes(int version, int tables)
    {
        await using var connection = await OpenAsync(version);
        var inventory = await PortableTableCodec.InspectAsync(connection, version: version);
        Assert.Equal(tables, inventory.Length);
        Assert.Contains(inventory.Single(table => table.Table == "Household").Columns, column => column.Name == "ReadingRaw");
        const string row = """
            {"Sequence":1,"Id":"AAAA0000-0000-0000-0000-000000000001","ActorUserId":null,"ActorKind":"System","OccurredAtUtc":"2026-09-21T12:34:56.0000000+00:00","OperationId":"AAAA0000-0000-0000-0000-000000000002","EntityType":"Household","EntityId":"AAAA0000-0000-0000-0000-000000000003","Action":"Update","Reason":"旧版","BeforeAfterJson":"{}"}
            """;
        await Assert.ThrowsAsync<InvalidDataException>(() => PortableTableCodec.ImportTableAsync(connection, "data/auditevent.jsonl",
            AsStream(ReplaceStringProperty(row, "EntityId", "unknown")), version: version));
        Assert.Equal(1, await PortableTableCodec.ImportTableAsync(connection, "data/auditevent.jsonl", AsStream(row), version: version));
        await PortableTableCodec.ValidateLogicalRowsAsync(connection, default, version);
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

    [Fact]
    public async Task ValidatesLogicalColumnsBeforeImportAndPreservesCanonicalUtcText()
    {
        await using var source = await OpenAsync();
        var userId = Guid.NewGuid();
        var personId = Guid.NewGuid();
        var verifiedAtUtc = new DateTimeOffset(2026, 9, 21, 1, 2, 3, TimeSpan.Zero);
        using (var db = Context(source))
        {
            db.AddRange(
                new AppUser { Id = userId, LoginName = "verifier", NormalizedLoginName = "VERIFIER", DisplayNameRaw = "確認者", Role = UserRole.Editor, CredentialHash = "source-secret", CredentialProfileVersion = 1, CredentialUpdatedAtUtc = verifiedAtUtc, SecurityVersion = 1 },
                new Person
                {
                    Id = personId,
                    NameRaw = "日付確認",
                    SearchKey = "日付確認",
                    BirthDate = new HistoricalDate
                    {
                        RawText = "令和元年五月一日",
                        SourceCalendar = CalendarKind.Gregorian,
                        GregorianYear = 2019,
                        Month = 5,
                        Day = 1,
                        Precision = DatePrecision.FullDate,
                        GregorianBasis = GregorianBasis.ExplicitGregorian,
                        VerificationStatus = VerificationStatus.Confirmed,
                        VerifiedByUserId = userId,
                        VerifiedAtUtc = verifiedAtUtc
                    }
                });
            await db.SaveChangesAsync();
        }

        var sources = PortableTableCodec.CreateSources(source);
        var userJson = await WriteAsync(sources, "data/appuser.jsonl");
        var personJson = await WriteAsync(sources, "data/person.jsonl");
        using var row = System.Text.Json.JsonDocument.Parse(personJson);
        var canonicalId = row.RootElement.GetProperty("Id").GetString()!;
        var createdAtUtc = row.RootElement.GetProperty("CreatedAtUtc").GetString()!;
        var canonicalVerifiedAtUtc = row.RootElement.GetProperty("BirthDate_VerifiedAtUtc").GetString()!;

        await AssertRejectedAsync(ReplaceStringProperty(personJson, "Id", "not-a-guid"));
        await AssertRejectedAsync(ReplaceStringProperty(personJson, "Id", canonicalId.ToLowerInvariant()));
        await AssertRejectedAsync(ReplaceStringProperty(personJson, "CreatedAtUtc", "yesterday"));
        await AssertRejectedAsync(ReplaceStringProperty(personJson, "BirthDate_VerifiedAtUtc", "not-a-timestamp"));

        await using var destination = await OpenAsync();
        await using (var transaction = await destination.BeginTransactionAsync())
        {
            await ExecuteAsync(destination, (SqliteTransaction)transaction, "PRAGMA defer_foreign_keys = ON");
            Assert.Equal(1, await PortableTableCodec.ImportTableAsync(destination, "data/appuser.jsonl", AsStream(userJson)));
            Assert.Equal(1, await PortableTableCodec.ImportTableAsync(destination, "data/person.jsonl", AsStream(personJson)));
            await transaction.CommitAsync();
        }
        using var command = destination.CreateCommand();
        command.CommandText = "SELECT \"Id\", \"CreatedAtUtc\", \"BirthDate_VerifiedAtUtc\" FROM \"Person\"";
        using var imported = await command.ExecuteReaderAsync();
        Assert.True(await imported.ReadAsync());
        Assert.Equal(canonicalId, imported.GetString(0));
        Assert.Equal(createdAtUtc, imported.GetString(1));
        Assert.Equal(canonicalVerifiedAtUtc, imported.GetString(2));

        async Task AssertRejectedAsync(string invalidJson)
        {
            await using var destination = await OpenAsync();
            await Assert.ThrowsAsync<InvalidDataException>(() => PortableTableCodec.ImportTableAsync(destination, "data/person.jsonl", AsStream(invalidJson)));
            using var command = destination.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM \"Person\"";
            Assert.Equal(0L, Convert.ToInt64(await command.ExecuteScalarAsync()));
        }
    }

    private static async Task<SqliteConnection> OpenAsync(int version = DatasetMetadata.CurrentSchemaVersion)
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        using var db = DankaDbContext.ForVersion(new DbContextOptionsBuilder<DankaDbContext>().UseSqlite(connection).Options, version);
        db.CreateSchema();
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

    private static string ReplaceStringProperty(string json, string property, string replacement)
    {
        var row = System.Text.Json.Nodes.JsonNode.Parse(json)!.AsObject();
        Assert.True(row.ContainsKey(property));
        row[property] = replacement;
        return row.ToJsonString();
    }

    private static void AssertNoSecretProperties(System.Text.Json.JsonElement value)
    {
        if (value.ValueKind == System.Text.Json.JsonValueKind.Object)
        {
            foreach (var property in value.EnumerateObject())
            {
                Assert.False(new[] { "CredentialHash", "CredentialProfileVersion", "CredentialUpdatedAtUtc", "FailedAttemptCount", "LockoutUntilUtc", "SecurityVersion" }.Contains(property.Name, StringComparer.OrdinalIgnoreCase));
                AssertNoSecretProperties(property.Value);
            }
        }
        else if (value.ValueKind == System.Text.Json.JsonValueKind.Array)
            foreach (var item in value.EnumerateArray()) AssertNoSecretProperties(item);
    }

    private static async Task ExecuteAsync(SqliteConnection connection, SqliteTransaction transaction, string sql)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }
}
