using Danka.NET.Application.Tables;
using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Records;
using Danka.NET.Domain.Tables;
using Microsoft.EntityFrameworkCore;
using ZenPredicator;

namespace Danka.NET.Infrastructure.Storage;

internal sealed class SqliteTableRepository(DankaDbContext db) : ITableRepository
{
    public async ValueTask<IReadOnlyList<TableExportTemplate>> ListAsync(CancellationToken token) =>
        await db.Set<TableExportTemplate>().AsNoTracking().Where(t => !t.IsDeleted)
            .OrderBy(t => t.SortOrder).ThenBy(t => t.NameRaw).ThenBy(t => t.Id).ToArrayAsync(token).ConfigureAwait(false);

    public async ValueTask<TableExportTemplate?> FindAsync(Guid id, CancellationToken token) =>
        await db.Set<TableExportTemplate>().SingleOrDefaultAsync(t => t.Id == id, token).ConfigureAwait(false);

    public void Add(TableExportTemplate template) => db.Add(template);
    public void Update(TableExportTemplate template) => db.Entry(template).Property(t => t.Revision).IsModified = true;

    public async ValueTask<IReadOnlyList<TableSubject>> SubjectsAsync(TableTemplateDefinition definition, Guid[]? ids,
        CancellationToken token)
    {
        if (ids is { Length: 0 }) return [];
        var (source, selection, layout, _) = definition;
        var scope = Filter.For<Household>().Equal(h => h.IsDeleted, false);
        var criteria = Filter.For<Household>().EqualIfSpecified(h => h.GraveStatus, selection.GraveStatusFilter);
        var homes = db.Set<Household>().AsNoTracking().Apply(ScopedFilter<Household>.Create(scope, criteria));
        if (selection.DistrictIds is { Length: > 0 } districts)
            homes = homes.Where(h => h.DistrictId.HasValue && districts.Contains(h.DistrictId.Value));
        if (selection.CategoryIds is { Length: > 0 } categories)
            homes = homes.Where(h => h.CategoryId.HasValue && categories.Contains(h.CategoryId.Value));
        if (source == TableDataSource.Household && ids is not null) homes = homes.Where(h => ids.Contains(h.Id));
        var people = db.Set<Person>().AsNoTracking().Where(p => !p.IsDeleted);
        var deceased = db.Set<DeceasedRecord>().AsNoTracking().Where(d => !d.IsDeleted);
        var representatives = people.Where(p => !deceased.Any(d => d.PersonId == p.Id));
        var count = layout.Slots.Any(s => s.FieldKind == TableFieldKind.BuddhaCount);
        var links = db.Set<DeceasedHouseholdLink>().Where(l => !l.IsDeleted);
        var households = await (from h in homes
                                join p in representatives on h.RepresentativePersonId equals p.Id into reps
                                from rep in reps.DefaultIfEmpty()
                                join d in db.Set<BasicLookup>() on h.DistrictId equals d.Id into district
                                from area in district.DefaultIfEmpty()
                                join c in db.Set<BasicLookup>() on h.CategoryId equals c.Id into category
                                from kind in category.DefaultIfEmpty()
                                select new TableHousehold(h.Id, h.DisplayNameRaw, rep.NameRaw, rep.ReadingRaw,
                                    area.LabelRaw, kind.LabelRaw, h.AddressRaw, h.PhoneRaw, h.MaintenanceFeeYen, h.GraveStatus,
                                    h.BuddhaCountOverride ?? (count ? links.Count(l => l.HouseholdId == h.Id &&
                                        deceased.Any(d => d.Id == l.DeceasedRecordId)) : 0)))
            .ToDictionaryAsync(h => h.Id, token).ConfigureAwait(false);
        if (source == TableDataSource.Household)
            return households.Values.Select(h => new TableSubject(h.Id, h.Name, h.RepresentativeReading, null, null, null,
                h.Address, h.Phone, [h], null)).ToArray();

        var byHome = selection.GraveStatusFilter.HasValue || selection.DistrictIds is { Length: > 0 } ||
            selection.CategoryIds is { Length: > 0 };
        var membership = source == TableDataSource.Person
            ? db.Set<PersonHouseholdLink>().Where(l => !l.IsDeleted).Select(l => new { Id = l.PersonId, l.HouseholdId })
                .Concat(homes.Where(h => h.RepresentativePersonId != null)
                    .Select(h => new { Id = h.RepresentativePersonId!.Value, HouseholdId = h.Id }))
            : links.Select(l => new { Id = l.DeceasedRecordId, l.HouseholdId });
        if (ids is not null) membership = membership.Where(l => ids.Contains(l.Id));
        var memberships = (await membership.ToArrayAsync(token).ConfigureAwait(false))
            .Where(l => households.ContainsKey(l.HouseholdId)).ToLookup(l => l.Id, l => households[l.HouseholdId]);
        TableHousehold[] Homes(Guid id) => memberships[id].DistinctBy(h => h.Id).OrderBy(h => h.Id).ToArray();
        var names = db.Set<DharmaNameRecord>().Where(n => n.Status == CurrentRecordStatus.Current);
        if (source == TableDataSource.Person)
        {
            if (ids is not null) people = people.Where(p => ids.Contains(p.Id));
            var rows = await (from p in people
                              join n in names.Where(n => n.Kind != DharmaNameKind.Posthumous) on p.Id equals n.PersonId into active
                              from name in active.DefaultIfEmpty()
                              select new { p.Id, p.NameRaw, p.ReadingRaw, Dharma = name.NameRaw, p.AddressRaw, p.PhoneRaw })
                .ToArrayAsync(token).ConfigureAwait(false);
            return rows.Where(p => !byHome || memberships.Contains(p.Id))
                .Select(p => new TableSubject(p.Id, p.NameRaw, p.ReadingRaw, p.Dharma, null, null, p.AddressRaw, p.PhoneRaw,
                    Homes(p.Id), null)).ToArray();
        }

        if (ids is not null) deceased = deceased.Where(d => ids.Contains(d.Id));
        if (selection.DeathMonthFilter is { } month) deceased = deceased.Where(d => d.DeathDate.Month == month);
        var records = await (from d in deceased
                             join n in names on d.PersonId equals n.PersonId into active
                             from name in active.DefaultIfEmpty()
                             select new { d.Id, d.SecularNameRaw, d.SecularReadingRaw, d.DeathDate, d.RecordedAgeLabel,
                                 d.RecordedAgeText, Dharma = name.NameRaw }).ToArrayAsync(token).ConfigureAwait(false);
        var spaces = layout.Slots.Any(s => s.FieldKind == TableFieldKind.BurialSpaceLabel)
            ? await SpaceLabelsAsync(deceased, token).ConfigureAwait(false) : null;
        return records.Where(d => !byHome || memberships.Contains(d.Id))
            .Select(d => new TableSubject(d.Id, d.SecularNameRaw, d.SecularReadingRaw, d.Dharma, d.DeathDate,
                d.RecordedAgeText is null ? null : d.RecordedAgeLabel + d.RecordedAgeText, null, null, Homes(d.Id),
                spaces?.GetValueOrDefault(d.Id))).ToArray();
    }

    private async Task<Dictionary<Guid, string>> SpaceLabelsAsync(IQueryable<DeceasedRecord> deceased, CancellationToken token)
    {
        var locations = db.Set<IntermentRecord>().Where(i => i.Status == CurrentRecordStatus.Current)
            .Select(i => new { Id = i.DeceasedRecordId, i.BurialSpaceId })
            .Concat(db.Set<MemorialTabletRecord>().Where(t => !t.IsDeleted && t.DeceasedRecordId != null)
                .Select(t => new { Id = t.DeceasedRecordId!.Value, t.BurialSpaceId }));
        var labels = await (from l in locations
                            join s in db.Set<BurialSpace>() on l.BurialSpaceId equals s.Id
                            where !s.IsDeleted && s.RestrictionStatus == RestrictionStatus.None &&
                                s.CheckStatus == VerificationStatus.Confirmed && deceased.Any(d => d.Id == l.Id)
                            select new { l.Id, s.CodeRaw }).ToArrayAsync(token).ConfigureAwait(false);
        return labels.GroupBy(l => l.Id).ToDictionary(g => g.Key,
            g => string.Join("・", g.Select(l => l.CodeRaw).Distinct().Order(StringComparer.Ordinal)));
    }
}
