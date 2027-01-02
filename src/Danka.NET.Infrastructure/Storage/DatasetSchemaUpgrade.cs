using Danka.NET.Application.Common;
using Danka.NET.Domain.Records;
using Danka.NET.Domain.Text;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Storage;

internal static class DatasetSchemaUpgrade
{
    internal static void Apply(SqliteConnection connection, int version, string administratorLogin, TimeProvider clock, CancellationToken token)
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
                    case 2:
                        UpgradeToVersion3(connection, transaction, token);
                        break;
                    case 3:
                        UpgradeToVersion4(connection, transaction, token);
                        break;
                    case 4:
                        UpgradeToVersion5(connection, transaction, administratorLogin, clock, token);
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

    private static void UpgradeToVersion3(SqliteConnection connection, SqliteTransaction transaction, CancellationToken token)
    {
        connection.CreateFunction<string?, string>("danka_key", SearchText.Normalize);
        try
        {
            UpgradeTables(connection, transaction, 3, token);
            Execute(connection, transaction, """
                UPDATE Household SET SearchKey=danka_key(DisplayNameRaw)||char(10)||danka_key(ReadingRaw), PhoneKey=danka_key(PhoneRaw);
                UPDATE Person SET SearchKey=danka_key(NameRaw)||char(10)||danka_key(ReadingRaw), PhoneKey=danka_key(PhoneRaw);
                UPDATE PersonSearchAlias SET SearchKey=danka_key(TextRaw)||char(10)||danka_key(ReadingRaw);
                UPDATE DeceasedRecord SET SecularSearchKey=danka_key(SecularNameRaw)||char(10)||danka_key(SecularReadingRaw);
                UPDATE DharmaNameRecord SET SearchKey=danka_key(NameRaw)||char(10)||danka_key(ReadingRaw);
                UPDATE BurialSpace SET CodeSearchKey=danka_key(CodeRaw);
                """);
            AddTemplates(connection, transaction, 3);
            SearchIndex.Create(connection, transaction);
        }
        finally { connection.CreateFunction<string?, string>("danka_key", null); }
    }

    private static void UpgradeToVersion4(SqliteConnection connection, SqliteTransaction transaction, CancellationToken token)
    {
        foreach (var statement in DatasetSchemaValidator.TableStatements(nameof(KinshipLink), 4))
            Execute(connection, transaction, statement);
        Rebuild(connection, transaction, nameof(GuideTemplateSettings), 4, token);
        AddTemplates(connection, transaction, 4);
    }

    private static void UpgradeToVersion5(SqliteConnection connection, SqliteTransaction transaction, string administratorLogin, TimeProvider clock, CancellationToken token)
    {
        SearchIndex.Drop(connection, transaction);
        UpgradeTables(connection, transaction, 5, token);
        connection.CreateFunction<string?, string>("danka_key", SearchText.Normalize);
        try
        {
            Execute(connection, transaction, """
                UPDATE Household SET SearchKey=danka_key(DisplayNameRaw) ||
                    CASE WHEN HouseholdCode IS NULL THEN '' ELSE char(10)||danka_key(HouseholdCode) END;
                UPDATE Household SET GraveStatus='HasGrave'
                    WHERE Id IN (SELECT HouseholdId FROM BurialRight WHERE Status='Current');
                UPDATE MapShape SET Role='Structure' WHERE BurialSpaceId IS NULL;
                """);
        }
        finally { connection.CreateFunction<string?, string>("danka_key", null); }
        SearchIndex.Create(connection, transaction);
        AddTemplates(connection, transaction, 5);
        var options = new DbContextOptionsBuilder<DankaDbContext>().UseSqlite(connection).Options;
        using var db = DankaDbContext.ForVersion(options, 5, clock);
        db.Database.UseTransaction(transaction);
        var administratorId = db.Set<AppUser>()
            .Where(user => user.NormalizedLoginName == administratorLogin && user.Role == UserRole.Administrator)
            .Select(user => (Guid?)user.Id).SingleOrDefault()
            ?? throw new UseCaseException("RESTORE_ADMIN_REQUIRED", "復旧データに登録されている管理者の利用者名を指定してください。");
        DatasetDefaults.Seed(db, administratorId, clock.GetUtcNow());
        db.SaveChanges();
    }

    private static void UpgradeTables(SqliteConnection connection, SqliteTransaction transaction, int version, CancellationToken token)
    {
        foreach (var table in PortableTableCodec.TablesFor(version).Where(name => name != nameof(DatasetMetadata)))
        {
            var before = DatasetSchemaValidator.TableStatements(table, version - 1);
            var after = DatasetSchemaValidator.TableStatements(table, version);
            if (before.Count == 0)
            {
                foreach (var statement in after) Execute(connection, transaction, statement);
            }
            else if (!before.SequenceEqual(after)) Rebuild(connection, transaction, table, version, token);
        }
    }

    private static void AddTemplates(SqliteConnection connection, SqliteTransaction transaction, int version)
    {
        var options = new DbContextOptionsBuilder<DankaDbContext>().UseSqlite(connection).Options;
        using var db = DankaDbContext.ForVersion(options, version);
        db.Database.UseTransaction(transaction);
        var added = SystemSchema.TemplateProfiles(version).Except(SystemSchema.TemplateProfiles(version - 1)).Select(p => p.Key).ToHashSet();
        db.AddRange(GuideTemplateSettings.CreateDefaults().Where(template => added.Contains(template.TemplateId)));
        db.SaveChanges();
    }

    private static void Rebuild(SqliteConnection connection, SqliteTransaction transaction, string table, int version, CancellationToken token)
    {
        var definitions = DatasetSchemaValidator.TableStatements(table, version);
        var prefix = $"CREATE TABLE \"{table}\"";
        var temporary = "__upgrade_" + table;
        if (definitions.Count == 0 || !definitions[0].StartsWith(prefix, StringComparison.Ordinal)) throw new InvalidOperationException("Trusted table definition was not found.");
        Execute(connection, transaction, $"CREATE TABLE \"{temporary}\"" + definitions[0][prefix.Length..]);
        IEnumerable<string> Columns(string name)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = $"PRAGMA table_info(\"{name}\")";
            using var reader = command.ExecuteReader();
            while (reader.Read()) yield return reader.GetString(1);
        }
        var fields = Columns(table).Intersect(Columns(temporary)).ToDictionary(column => column, column => $"\"{column}\"");
        if (table == nameof(DatasetMetadata))
        {
            fields["SchemaVersion"] = version.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (version == 3) fields["SearchNormalizationVersion"] = "2";
        }
        if (version == 3)
        {
            if (table is nameof(Household) or nameof(Person)) fields["PhoneKey"] = "''";
            if (table == nameof(PersonSearchAlias)) fields["IdentityKey"] = "SearchKey";
            if (table == nameof(BurialSpace)) fields["CodeSearchKey"] = "CodeKey";
            if (table == nameof(IntermentRecord)) fields["IntermentKind"] = "'Main'";
            if (table == nameof(MapShape)) fields["VerticesJson"] = "NULL";
            if (table == nameof(DharmaNameRecord)) fields["Kind"] = "'Unspecified'";
        }
        var names = string.Join(", ", fields.Keys.Select(value => $"\"{value}\""));
        var values = string.Join(", ", fields.Values);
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
