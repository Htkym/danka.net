using Danka.NET.Application.Memorial;
using Danka.NET.Domain.Memorial;
using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Records;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Storage;

internal sealed class SqliteMemorialRepository(DankaDbContext db) : IMemorialRepository
{
    public async ValueTask<DayScheduleRule?> LatestDayRuleAsync(CancellationToken token) =>
        await db.Set<DayScheduleRule>().AsNoTracking().OrderByDescending(r => r.Version).FirstOrDefaultAsync(token).ConfigureAwait(false);
    public void Add(DayScheduleRule rule) => db.Add(rule);

    public async ValueTask<MemorialRuleSet?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        await db.Set<MemorialRuleSet>().SingleOrDefaultAsync(value => value.Id == id, cancellationToken).ConfigureAwait(false);
    public async ValueTask<IReadOnlyList<MemorialRuleSet>> ListAsync(CancellationToken cancellationToken) =>
        await db.Set<MemorialRuleSet>().AsNoTracking().Where(value => value.Status == RuleSetStatus.Confirmed)
            .OrderByDescending(value => value.ConfirmedAtUtc).ThenByDescending(value => value.Version).ThenBy(value => value.Id).ToArrayAsync(cancellationToken).ConfigureAwait(false);
    public async ValueTask<IReadOnlyList<MemorialRuleItem>> ItemsAsync(Guid ruleSetId, CancellationToken cancellationToken) =>
        await db.Set<MemorialRuleItem>().Where(value => value.RuleSetId == ruleSetId).OrderBy(value => value.SortOrder).ThenBy(value => value.ItemCode).ToArrayAsync(cancellationToken).ConfigureAwait(false);
    public async ValueTask<IReadOnlyList<MemorialInput>> ReadInputsAsync(int targetYear, IReadOnlyList<MemorialRuleItem> items, CancellationToken cancellationToken)
    {
        var offsets = items.Where(item => item.IsEnabled).Select(item => item.YearOffset).ToArray();
        var years = offsets.Select(offset => targetYear - offset).ToArray();
        var lastSafeYear = 9999 - offsets.DefaultIfEmpty().Max();
        var relevant = db.Set<DeceasedRecord>().AsNoTracking().Where(d => !d.IsDeleted &&
            (d.DeathDate.GregorianYear == null || years.Contains(d.DeathDate.GregorianYear.Value) ||
             d.DeathDate.GregorianYear > lastSafeYear || d.DeathDate.GregorianBasis != GregorianBasis.ExplicitGregorian ||
             d.DeathDate.SourceCalendar != CalendarKind.Gregorian ||
             (d.DeathDate.VerificationStatus == VerificationStatus.Confirmed) != (d.DeathDate.VerifiedByUserId != null) ||
             (d.DeathDate.VerificationStatus == VerificationStatus.Confirmed) != (d.DeathDate.VerifiedAtUtc != null)));
        var records = await relevant.Select(d => new
        {
            d.Id, d.SecularNameRaw, d.DeathDate,
            DharmaName = db.Set<DharmaNameRecord>().Where(n => n.PersonId == d.PersonId && n.Status == CurrentRecordStatus.Current)
                .Select(n => n.NameRaw).FirstOrDefault()
        }).ToArrayAsync(cancellationToken).ConfigureAwait(false);
        var links = await (from link in db.Set<DeceasedHouseholdLink>()
                           join household in db.Set<Household>() on link.HouseholdId equals household.Id
                           where !link.IsDeleted && !household.IsDeleted && relevant.Select(d => d.Id).Contains(link.DeceasedRecordId)
                           select new { link.DeceasedRecordId, household.Id, household.DisplayNameRaw }).ToArrayAsync(cancellationToken).ConfigureAwait(false);
        var homes = links.ToLookup(value => value.DeceasedRecordId, value => new RelatedHousehold(value.Id, value.DisplayNameRaw));
        return records.Select(row => new MemorialInput(row.Id, row.SecularNameRaw, row.DharmaName, row.DeathDate, homes[row.Id].ToArray())).ToArray();
    }

    public async ValueTask<IReadOnlyDictionary<Guid, MemorialAddress>> ReadAddressesAsync(IReadOnlyCollection<Guid> householdIds, CancellationToken cancellationToken)
    {
        var representatives = db.Set<Person>().Where(person => !person.IsDeleted &&
            !db.Set<DeceasedRecord>().Any(record => !record.IsDeleted && record.PersonId == person.Id));
        var addresses = from home in db.Set<Household>()
                        where !home.IsDeleted && householdIds.Contains(home.Id)
                        join person in representatives on home.RepresentativePersonId equals person.Id into people
                        from person in people.DefaultIfEmpty()
                        join district in db.Set<BasicLookup>() on home.DistrictId equals district.Id into districts
                        from district in districts.DefaultIfEmpty()
                        join category in db.Set<BasicLookup>() on home.CategoryId equals category.Id into categories
                        from category in categories.DefaultIfEmpty()
                        select new MemorialAddress(home.Id, home.DisplayNameRaw, person == null ? null : person.NameRaw,
                            home.PostalCodeRaw, home.AddressRaw, home.PhoneRaw, home.DistrictId,
                            district == null ? null : district.LabelRaw, category == null ? null : category.LabelRaw);
        return await addresses.ToDictionaryAsync(value => value.HouseholdId, cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask<IReadOnlyDictionary<Guid, RegisterEntry>> ReadRegisterAsync(IReadOnlyCollection<Guid> ids, CancellationToken token)
    {
        var names = db.Set<DharmaNameRecord>().Where(name => name.Status == CurrentRecordStatus.Current);
        var records = from record in db.Set<DeceasedRecord>().AsNoTracking()
                      where !record.IsDeleted && ids.Contains(record.Id)
                      join name in names on record.PersonId equals name.PersonId into active
                      from name in active.DefaultIfEmpty()
                      select new RegisterEntry(record.Id, record.Revision, record.SecularNameRaw, name == null ? null : name.NameRaw,
                          record.DeathDate, record.RecordedAgeLabel, record.RecordedAgeText);
        return await records.ToDictionaryAsync(value => value.Id, token).ConfigureAwait(false);
    }

    public void Add(MemorialRuleSet value) => db.Add(value);
    public void Add(MemorialRuleItem value) => db.Add(value);
    public void Update(MemorialRuleSet value) => db.Entry(value).Property(row => row.Revision).IsModified = true;
}
