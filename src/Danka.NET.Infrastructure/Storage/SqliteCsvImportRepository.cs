using Danka.NET.Application.Common;
using Danka.NET.Application.Import;
using Danka.NET.Domain.Records;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Storage;

internal sealed class SqliteCsvImportRepository(DankaDbContext db) : ICsvImportRepository
{
    public async ValueTask<CsvReferences> ReadAsync(CsvImportKind kind, CancellationToken token)
    {
        var homes = await db.Set<Household>().Select(h => new ImportHousehold(h.Id, h.HouseholdCodeKey, h.DisplayNameRaw,
            h.AddressRaw, h.PhoneRaw, h.IsDeleted, h.RepresentativePersonId)).ToArrayAsync(token).ConfigureAwait(false);
        ImportPerson[] people = [];
        ImportDeath[] deaths = [];
        ImportLookup[] lookups = [];
        ImportLocation[] locations = [];
        ImportSpace[] spaces = [];
        if (kind == CsvImportKind.Household)
            lookups = await db.Set<BasicLookup>().Where(l => l.IsActive).Select(l => new ImportLookup(l.Id, l.Kind, l.Code, l.LabelRaw))
                .ToArrayAsync(token).ConfigureAwait(false);
        if (kind is CsvImportKind.Person or CsvImportKind.Deceased)
        {
            people = await (from person in db.Set<Person>()
                            join member in db.Set<PersonHouseholdLink>().Where(link => !link.IsDeleted) on person.Id equals member.PersonId into members
                            from member in members.DefaultIfEmpty()
                            join name in db.Set<DharmaNameRecord>().Where(n => n.Status == CurrentRecordStatus.Current) on person.Id equals name.PersonId into names
                            from name in names.DefaultIfEmpty()
                            join death in db.Set<DeceasedRecord>() on person.Id equals death.PersonId into matches
                            from death in matches.DefaultIfEmpty()
                            select new ImportPerson(person.Id, member == null ? null : member.HouseholdId,
                                person.NameRaw, person.IsDeleted, death != null, name == null ? null : name.NameRaw, name == null ? null : name.ReadingRaw))
                .ToArrayAsync(token).ConfigureAwait(false);
            deaths = await (from dead in db.Set<DeceasedRecord>()
                            join link in db.Set<DeceasedHouseholdLink>() on dead.Id equals link.DeceasedRecordId
                            select new ImportDeath(link.HouseholdId, dead.SecularNameRaw)).ToArrayAsync(token).ConfigureAwait(false);
        }
        if (kind == CsvImportKind.BurialSpace)
        {
            locations = await (from node in db.Set<LocationNode>()
                               join site in db.Set<BurialSite>() on node.BurialSiteId equals site.Id
                               select new ImportLocation(site.Id, site.NameRaw, node.Id, node.ParentId, node.NameRaw))
                .ToArrayAsync(token).ConfigureAwait(false);
            spaces = await db.Set<BurialSpace>().Select(s => new ImportSpace(s.NumberingScopeNodeId, s.CodeKey))
                .ToArrayAsync(token).ConfigureAwait(false);
        }
        return new(homes, people, deaths, lookups, locations, spaces);
    }

    public async ValueTask<IReadOnlyList<CsvImportHistoryItem>> HistoryAsync(CancellationToken token) =>
        await db.Set<CsvImportBatch>().OrderByDescending(b => b.CreatedAtUtc).ThenByDescending(b => b.Id)
            .Select(b => new CsvImportHistoryItem(b.Id, b.Kind, b.CreatedAtUtc, b.EncodingName, b.RowCount, b.CancelledAtUtc, b.CancelReason))
            .ToArrayAsync(token).ConfigureAwait(false);

    public void Add(CsvImportBatch batch) => db.Add(batch);

    public async ValueTask<CsvImportBatch> StageUndoAsync(Guid batchId, CancellationToken token)
    {
        var batch = await db.Set<CsvImportBatch>().SingleOrDefaultAsync(b => b.Id == batchId, token).ConfigureAwait(false);
        if (batch is null || batch.CancelledAtUtc.HasValue)
            throw new UseCaseException("CSV_BATCH_NOT_ACTIVE", "有効な取込履歴を選び直してください。");
        var rows = new List<Entity>();
        await Load<BurialRight>();
        await Load<BurialSpace>();
        await Load<DeceasedHouseholdLink>();
        await Load<DeceasedRecord>();
        await Load<DharmaNameRecord>();
        await Load<PersonHouseholdLink>();
        await Load<Household>();
        await Load<Person>();
        if (rows.Count != batch.RecordCount || rows.Any(row => row.Revision != 1))
            throw new UseCaseException("CSV_BATCH_CHANGED", "取り込み後に変更した記録があるため、この取り込みは取り消せません。");
        db.RemoveRange(rows);
        return batch;

        async Task Load<T>() where T : Entity, ICsvImportedRecord =>
            rows.AddRange(await db.Set<T>().Where(r => r.ImportBatchId == batchId).ToArrayAsync(token).ConfigureAwait(false));
    }
}
