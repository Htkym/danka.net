using Danka.NET.Application.Memorial;
using Danka.NET.Domain.Memorial;
using Danka.NET.Domain.Records;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Storage;

internal sealed class SqliteMemorialRepository(DankaDbContext db) : IMemorialRepository
{
    public async ValueTask<MemorialRuleSet?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        await db.Set<MemorialRuleSet>().SingleOrDefaultAsync(value => value.Id == id, cancellationToken).ConfigureAwait(false);
    public async ValueTask<IReadOnlyList<MemorialRuleSet>> ListAsync(CancellationToken cancellationToken) =>
        await db.Set<MemorialRuleSet>().AsNoTracking().OrderBy(value => value.RuleSetCode).ThenBy(value => value.Version).ToArrayAsync(cancellationToken).ConfigureAwait(false);
    public async ValueTask<IReadOnlyList<MemorialRuleItem>> ItemsAsync(Guid ruleSetId, CancellationToken cancellationToken) =>
        await db.Set<MemorialRuleItem>().Where(value => value.RuleSetId == ruleSetId).OrderBy(value => value.SortOrder).ThenBy(value => value.ItemCode).ToArrayAsync(cancellationToken).ConfigureAwait(false);
    public async ValueTask<IReadOnlyList<MemorialInput>> ReadInputsAsync(CancellationToken cancellationToken)
    {
        // One transaction supplies the entire calculation snapshot, including all associated households.
        var records = await db.Set<DeceasedRecord>().AsNoTracking().Where(value => !value.IsDeleted).ToArrayAsync(cancellationToken).ConfigureAwait(false);
        var names = await db.Set<DharmaNameRecord>().AsNoTracking().Where(value => value.Status == CurrentRecordStatus.Current).ToDictionaryAsync(value => value.PersonId, value => value.NameRaw, cancellationToken).ConfigureAwait(false);
        var links = await (from link in db.Set<DeceasedHouseholdLink>()
                           join household in db.Set<Household>() on link.HouseholdId equals household.Id
                           where !link.IsDeleted && !household.IsDeleted
                           select new { link.DeceasedRecordId, household.Id, household.DisplayNameRaw }).ToArrayAsync(cancellationToken).ConfigureAwait(false);
        var homes = links.ToLookup(value => value.DeceasedRecordId, value => new RelatedHousehold(value.Id, value.DisplayNameRaw));
        return records.Select(row => new MemorialInput(row.Id, row.SecularNameRaw, names.GetValueOrDefault(row.PersonId), row.DeathDate, homes[row.Id].ToArray())).ToArray();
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

    public void Add(MemorialRuleSet value) => db.Add(value);
    public void Add(MemorialRuleItem value) => db.Add(value);
    public void Remove(MemorialRuleItem value) => db.Remove(value);
    public void Update(MemorialRuleSet value) => db.Entry(value).Property(row => row.Revision).IsModified = true;
}
