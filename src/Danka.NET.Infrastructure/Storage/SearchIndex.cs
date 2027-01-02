using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Storage;

internal static class SearchIndex
{
    internal static readonly string[] Tables =
        ["SearchIndex", "SearchIndex_data", "SearchIndex_idx", "SearchIndex_content", "SearchIndex_docsize", "SearchIndex_config"];

    internal static IQueryable<Guid> Matches(DankaDbContext db, string key, string target)
    {
        List<object?> parameters = [];
        var sql = MatchSql(key, target, parameters);
        return db.Database.SqlQuery<Guid>(System.Runtime.CompilerServices.FormattableStringFactory.Create(sql, [.. parameters]));
    }

    internal static string MatchSql(string key, string target, List<object?> parameters)
    {
        var trigram = key.EnumerateRunes().Take(3).Count() == 3 && !key.Contains('\0');
        var pattern = trigram ? "\"" + key.Replace("\"", "\"\"") + "\"" : key;
        var slot = "{" + parameters.Count + "}";
        parameters.Add(pattern);
        var predicate = trigram ? $"SearchIndex MATCH {slot}" : $"instr(Key, {slot}) > 0";
        var query = $"""
            SELECT Id AS Value FROM (
              WITH hits AS MATERIALIZED (SELECT Kind, EntityId FROM SearchIndex WHERE {predicate}),
              people(Id) AS MATERIALIZED (
                SELECT EntityId FROM hits WHERE Kind='Person'
                UNION ALL SELECT PersonId FROM PersonSearchAlias WHERE NOT IsDeleted AND Id IN (SELECT EntityId FROM hits WHERE Kind='PersonSearchAlias')
                UNION ALL SELECT PersonId FROM DharmaNameRecord WHERE Status='Current' AND Id IN (SELECT EntityId FROM hits WHERE Kind='DharmaNameRecord')
                EXCEPT SELECT Id FROM Person WHERE IsDeleted = 1),
              homes(Id) AS MATERIALIZED (
                SELECT EntityId FROM hits WHERE Kind='Household'
                UNION ALL SELECT HouseholdId FROM PersonHouseholdLink WHERE IsDeleted = 0 AND PersonId IN people
                EXCEPT SELECT Id FROM Household WHERE IsDeleted = 1),
              deaths(Id) AS MATERIALIZED (
                SELECT EntityId FROM hits WHERE Kind='DeceasedRecord'
                UNION ALL SELECT Id FROM DeceasedRecord WHERE IsDeleted = 0 AND PersonId IN people
                UNION ALL SELECT DeceasedRecordId FROM DeceasedHouseholdLink WHERE IsDeleted = 0 AND HouseholdId IN homes
                UNION ALL SELECT DeceasedRecordId FROM DeceasedPersonLink WHERE IsDeleted = 0 AND RelatedPersonId IN people
                EXCEPT SELECT Id FROM DeceasedRecord WHERE IsDeleted = 1)
            """;
        query += target switch
        {
            "Household" => "SELECT EntityId AS Id FROM hits WHERE Kind='Household' UNION ALL SELECT Id FROM homes",
            "Person" => """
                SELECT EntityId AS Id FROM hits WHERE Kind='Person'
                UNION ALL SELECT PersonId FROM PersonSearchAlias WHERE NOT IsDeleted AND Id IN (SELECT EntityId FROM hits WHERE Kind='PersonSearchAlias')
                UNION ALL SELECT PersonId FROM DharmaNameRecord WHERE Status='Current' AND Id IN (SELECT EntityId FROM hits WHERE Kind='DharmaNameRecord')
                """,
            "DeceasedRecord" => """
                SELECT EntityId AS Id FROM hits WHERE Kind='DeceasedRecord'
                UNION ALL SELECT Id FROM DeceasedRecord WHERE PersonId IN people
                """,
            "BurialSpace" => """
                SELECT EntityId AS Id FROM hits WHERE Kind='BurialSpace'
                UNION ALL SELECT BurialSpaceId FROM BurialRight WHERE Status='Current' AND
                  (HolderPersonId IN people OR ContactPersonId IN people OR HouseholdId IN homes)
                UNION ALL SELECT BurialSpaceId FROM IntermentRecord WHERE Status='Current' AND DeceasedRecordId IN deaths
                UNION ALL SELECT BurialSpaceId FROM MemorialTabletRecord WHERE IsDeleted = 0 AND (HouseholdId IN homes OR DeceasedRecordId IN deaths)
                """,
            _ => throw new ArgumentOutOfRangeException(nameof(target))
        };
        return query + ")";
    }

    private static readonly string[] Sources = ["Household", "Person", "PersonSearchAlias", "DharmaNameRecord", "DeceasedRecord", "BurialSpace"];

    internal static void Drop(SqliteConnection connection, SqliteTransaction transaction)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        foreach (var table in Sources)
        {
            command.CommandText = $"""
                DROP TRIGGER {table}_search_insert;
                DROP TRIGGER {table}_search_update;
                DROP TRIGGER {table}_search_delete;
                """;
            command.ExecuteNonQuery();
        }
        command.CommandText = "DROP INDEX IX_DeathCalendar; DROP TABLE SearchIndex";
        command.ExecuteNonQuery();
    }

    internal static void Create(SqliteConnection connection, SqliteTransaction? transaction)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            CREATE INDEX IX_DeathCalendar ON DeceasedRecord(IsDeleted,DeathDate_Precision,DeathDate_GregorianYear);
            CREATE VIRTUAL TABLE SearchIndex USING fts5(Kind UNINDEXED, EntityId UNINDEXED, Key, tokenize='trigram case_sensitive 1');
            """;
        command.ExecuteNonQuery();
        foreach (var table in Sources)
        {
            var key = table switch { "DeceasedRecord" => "SecularSearchKey", "BurialSpace" => "CodeSearchKey", _ => "SearchKey" };
            var phone = table is "Person" or "Household";
            var extra = phone ? "||char(10)||PhoneKey" : "";
            var updated = phone ? "||char(10)||new.PhoneKey" : "";
            command.CommandText = $"""
                INSERT INTO SearchIndex SELECT '{table}',Id,{key}{extra} FROM {table};
                CREATE TRIGGER {table}_search_insert AFTER INSERT ON {table} BEGIN
                    INSERT INTO SearchIndex VALUES('{table}',new.Id,new.{key}{updated});
                END;
                CREATE TRIGGER {table}_search_update AFTER UPDATE OF {key}{(phone ? ",PhoneKey" : "")} ON {table} BEGIN
                    DELETE FROM SearchIndex WHERE Kind='{table}' AND EntityId=old.Id;
                    INSERT INTO SearchIndex VALUES('{table}',new.Id,new.{key}{updated});
                END;
                CREATE TRIGGER {table}_search_delete AFTER DELETE ON {table} BEGIN
                    DELETE FROM SearchIndex WHERE Kind='{table}' AND EntityId=old.Id;
                END;
                """.ReplaceLineEndings("\n");
            command.ExecuteNonQuery();
        }
    }
}
