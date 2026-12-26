using Microsoft.Data.Sqlite;

namespace Danka.NET.Infrastructure.Storage;

internal static class SearchIndex
{
    internal static readonly string[] Tables =
        ["SearchIndex", "SearchIndex_data", "SearchIndex_idx", "SearchIndex_content", "SearchIndex_docsize", "SearchIndex_config"];

    internal static void Create(SqliteConnection connection, SqliteTransaction? transaction)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            CREATE INDEX IX_DeathCalendar ON DeceasedRecord(IsDeleted,DeathDate_Precision,DeathDate_GregorianYear);
            CREATE VIRTUAL TABLE SearchIndex USING fts5(Kind UNINDEXED, EntityId UNINDEXED, Key, tokenize='trigram case_sensitive 1');
            """;
        command.ExecuteNonQuery();
        foreach (var table in new[] { "Household", "Person", "PersonSearchAlias", "DharmaNameRecord", "DeceasedRecord", "BurialSpace" })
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
                """;
            command.ExecuteNonQuery();
        }
    }
}
