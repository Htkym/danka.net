using System.Runtime.CompilerServices;
using Danka.NET.Application.Burial;
using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Records;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using ZenPredicator;

namespace Danka.NET.Infrastructure.Storage;

internal sealed partial class SqliteBurialRepository
{
    private static readonly EntityMap<BurialSpace> SpaceColumns = new EntityMapBuilder<BurialSpace>()
        .Column(row => row.IsDeleted, nameof(BurialSpace.IsDeleted))
        .Column(row => row.BurialSiteId, nameof(BurialSpace.BurialSiteId))
        .Column(row => row.NumberingScopeNodeId, nameof(BurialSpace.NumberingScopeNodeId))
        .Build();

    public async ValueTask<IReadOnlyList<BurialSpace>> SpacesAsync(Guid? siteId, Guid? locationId, string key, bool deleted,
        int skip, int take, CancellationToken token, Guid? householdId = null) =>
        await db.Set<BurialSpace>().FromSql(Filter(siteId, locationId, key, deleted, householdId, false)).AsNoTracking()
            .OrderBy(b => b.CodeKey).ThenBy(b => b.BurialSiteId).ThenBy(b => b.NumberingScopeNodeId).ThenBy(b => b.Id)
            .Skip(skip).Take(take).ToArrayAsync(token).ConfigureAwait(false);

    private static FormattableString Filter(Guid? siteId, Guid? locationId, string key, bool deleted, Guid? householdId, bool catalog, int? take = null, bool intermentOnly = false)
    {
        var scope = ZenPredicator.Filter.For<BurialSpace>().Equal(row => row.IsDeleted, deleted);
        var criteria = ZenPredicator.Filter.For<BurialSpace>()
            .EqualIfSpecified(row => row.BurialSiteId, catalog ? null : siteId)
            .EqualIfSpecified(row => row.NumberingScopeNodeId, locationId);
        var predicate = ScopedFilter<BurialSpace>.Create(scope, criteria).ToSql(SqlDialect.Sqlite, SpaceColumns);
        List<object?> parameters = [.. predicate.Parameters.Select(item => new SqliteParameter(item.Name, item.Value))];
        var sql = "SELECT * FROM BurialSpace " + predicate.WhereClause;
        if (catalog)
        {
            parameters.Add(new SqliteParameter("@site", (object?)siteId ?? DBNull.Value));
            sql += " AND BurialSiteId IN chosen";
        }
        if (intermentOnly) sql += " AND Kind <> 'MemorialTabletSlot'";
        if (householdId.HasValue)
        {
            parameters.Add(new SqliteParameter("@home", householdId.Value));
            sql += """
                 AND EXISTS (SELECT 1 FROM Household WHERE Id = @home AND NOT IsDeleted)
                 AND Id IN (
                    SELECT BurialSpaceId FROM BurialRight WHERE HouseholdId = @home AND Status = 'Current'
                    UNION ALL
                    SELECT BurialSpaceId FROM MemorialTabletRecord WHERE HouseholdId = @home AND NOT IsDeleted
                    UNION ALL
                    SELECT t.BurialSpaceId FROM DeceasedHouseholdLink l
                    JOIN DeceasedRecord d ON d.Id = l.DeceasedRecordId AND NOT d.IsDeleted
                    JOIN MemorialTabletRecord t ON t.DeceasedRecordId = d.Id AND NOT t.IsDeleted
                    WHERE l.HouseholdId = @home AND NOT l.IsDeleted
                    UNION ALL
                    SELECT i.BurialSpaceId FROM DeceasedHouseholdLink l
                    JOIN DeceasedRecord d ON d.Id = l.DeceasedRecordId AND NOT d.IsDeleted
                    JOIN IntermentRecord i ON i.DeceasedRecordId = d.Id AND i.Status = 'Current'
                    WHERE l.HouseholdId = @home AND NOT l.IsDeleted)
                """;
        }
        if (key.Length != 0) sql += " AND Id IN (" + SearchIndex.MatchSql(key, nameof(BurialSpace), parameters) + ")";
        if (take.HasValue)
        {
            sql += " ORDER BY CodeKey, BurialSiteId, NumberingScopeNodeId, Id LIMIT @take";
            parameters.Add(new SqliteParameter("@take", take.Value));
        }
        return FormattableStringFactory.Create(sql, [.. parameters]);
    }

    public ValueTask<BurialCatalog> CatalogAsync(Guid? siteId, string key, bool deleted, CancellationToken token) =>
        ReadAsync(Filter(siteId, null, key, deleted, null, true), deleted, true, token);

    public async ValueTask<IReadOnlyList<BurialSpaceListRow>> ListBurialSpaceAsync(Guid? siteId, Guid? locationId, string key,
        bool deleted, Guid? householdId, int? take, bool intermentOnly, CancellationToken token) =>
        (await ReadAsync(Filter(siteId, locationId, key, deleted, householdId, false, take, intermentOnly), deleted, false, token)
            .ConfigureAwait(false)).Spaces;

    private async ValueTask<BurialCatalog> ReadAsync(FormattableString filter, bool deleted, bool catalog, CancellationToken token)
    {
        var header = catalog ? """
            WITH chosen(Id) AS (SELECT COALESCE(@site, (SELECT Id FROM BurialSite ORDER BY NameRaw, Id LIMIT 1)))
            SELECT 0 AS Section, s.Id AS RecordId, s.Revision, s.NameRaw, s.Kind, s.NoteRaw, s.Id AS Site, root.Id AS Scope,
                   NULL, NULL, NULL, NULL, NULL, NULL, 0 AS Position, s.NameRaw AS SortKey
              FROM BurialSite s LEFT JOIN LocationNode root ON root.BurialSiteId = s.Id AND root.Kind = 'Root'
            UNION ALL
            SELECT 1, n.Id, n.Revision, n.NameRaw, n.Kind, n.CodeRaw, n.BurialSiteId, n.ParentId,
                   NULL, NULL, NULL, NULL, NULL, NULL, n.SortOrder, n.Id
              FROM LocationNode n WHERE n.BurialSiteId IN chosen
            UNION ALL
            """ : "";
        var sql = header + $"""

            SELECT 2 AS Section, b.Id AS RecordId, b.Revision, b.CodeRaw, b.Kind, b.NoteRaw, b.BurialSiteId AS Site, b.NumberingScopeNodeId AS Scope,
                   b.UsageStatus, b.CheckStatus, b.CheckReasonRaw, b.RestrictionStatus, b.RestrictionNoteRaw,
                   CASE WHEN b.Kind = 'MemorialTabletSlot' THEN (
                       SELECT COALESCE(NULLIF(trim(t.InscriptionRaw), ''), dh.NameRaw, d.SecularNameRaw, home.DisplayNameRaw)
                         FROM MemorialTabletRecord t
                         LEFT JOIN Household home ON home.Id = t.HouseholdId AND NOT home.IsDeleted
                         LEFT JOIN DeceasedRecord d ON d.Id = t.DeceasedRecordId AND NOT d.IsDeleted
                         LEFT JOIN DharmaNameRecord dh ON dh.PersonId = d.PersonId AND dh.Status = 'Current'
                        WHERE t.BurialSpaceId = b.Id AND NOT t.IsDeleted)
                   ELSE group_concat(concat_ws(' ・ ',
                       CASE WHEN r.HouseholdId IS NOT NULL THEN COALESCE(h.DisplayNameRaw, '削除済み世帯') END,
                       CASE WHEN r.HolderPersonId IS NOT NULL THEN COALESCE(p.NameRaw, '削除済み人物') END), '、' ORDER BY r.CreatedAtUtc DESC, r.Id) END,
                   0 AS Position, b.CodeKey AS SortKey
              FROM ({filter.Format}) b
              LEFT JOIN BurialRight r ON r.BurialSpaceId = b.Id AND r.Status = 'Current'
              LEFT JOIN Household h ON h.Id = r.HouseholdId AND NOT h.IsDeleted
              LEFT JOIN Person p ON p.Id = r.HolderPersonId AND NOT p.IsDeleted
             GROUP BY b.Id
             ORDER BY Section, Position, SortKey, Site, Scope, RecordId
            """;
        var query = db.GetService<IRawSqlCommandBuilder>().Build(sql, filter.GetArguments(), db.Model);
        await using var result = await query.RelationalCommand.ExecuteReaderAsync(new(db.GetService<IRelationalConnection>(),
            query.ParameterValues, null, db, db.GetService<IRelationalCommandDiagnosticsLogger>()), token).ConfigureAwait(false);
        var reader = result.DbDataReader;
        List<BurialSiteDetails> sites = [];
        List<LocationDetails> locations = [];
        List<BurialSpaceListRow> spaces = [];
        while (reader.Read())
        {
            token.ThrowIfCancellationRequested();
            var id = reader.GetGuid(1);
            switch (reader.GetInt32(0))
            {
                case 0:
                    var input = new BurialSiteInput(reader.GetString(3), Enum.Parse<BurialSiteKind>(reader.GetString(4)), Text(5));
                    sites.Add(new(id, reader.GetInt64(2), input, reader.GetGuid(7)));
                    break;
                case 1:
                    locations.Add(new(id, reader.GetInt64(2), reader.GetGuid(6), reader.IsDBNull(7) ? null : reader.GetGuid(7),
                        Enum.Parse<LocationKind>(reader.GetString(4)), reader.GetString(3), Text(5), reader.GetInt32(14)));
                    break;
                default:
                    spaces.Add(new(id, deleted, new(reader.GetGuid(6), reader.GetGuid(7), reader.GetString(3),
                        Enum.Parse<BurialSpaceKind>(reader.GetString(4)), Enum.Parse<UsageStatus>(reader.GetString(8)),
                        Enum.Parse<VerificationStatus>(reader.GetString(9)), Text(10), Enum.Parse<RestrictionStatus>(reader.GetString(11)), Text(12), Text(5)), Text(13) ?? ""));
                    break;
            }
        }
        return new(sites, locations, spaces);

        string? Text(int index) => reader.IsDBNull(index) ? null : reader.GetString(index);
    }
}
