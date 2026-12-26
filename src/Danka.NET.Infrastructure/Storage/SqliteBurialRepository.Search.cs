using Danka.NET.Domain.Records;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Storage;

internal sealed partial class SqliteBurialRepository
{
    public async ValueTask<IReadOnlyList<BurialSpace>> SpacesAsync(Guid? siteId, Guid? locationId, string key, bool deleted, int skip, int take, CancellationToken token, Guid? householdId = null)
    {
        var spaces = db.Set<BurialSpace>().AsNoTracking().Where(value => value.IsDeleted == deleted &&
            (siteId == null || value.BurialSiteId == siteId) && (locationId == null || value.NumberingScopeNodeId == locationId));
        if (householdId is { } requestedHousehold)
        {
            spaces = spaces.Where(space =>
                db.Set<Household>().Any(household => household.Id == requestedHousehold && !household.IsDeleted) &&
                (db.Set<BurialRight>().Any(right => right.BurialSpaceId == space.Id && right.HouseholdId == requestedHousehold && right.Status == CurrentRecordStatus.Current) ||
                 db.Set<IntermentRecord>().Any(interment => interment.BurialSpaceId == space.Id && interment.Status == CurrentRecordStatus.Current &&
                    db.Set<DeceasedRecord>().Any(deceased => deceased.Id == interment.DeceasedRecordId && !deceased.IsDeleted &&
                        db.Set<DeceasedHouseholdLink>().Any(link => link.DeceasedRecordId == deceased.Id && link.HouseholdId == requestedHousehold && !link.IsDeleted)))));
        }
        if (key.Length != 0)
        {
            var people = db.Set<Person>().Where(person => !person.IsDeleted && (person.SearchKey.Contains(key) ||
                db.Set<PersonSearchAlias>().Any(alias => !alias.IsDeleted && alias.PersonId == person.Id && alias.SearchKey.Contains(key)) ||
                db.Set<DharmaNameRecord>().Any(name => name.Status == CurrentRecordStatus.Current && name.PersonId == person.Id && name.SearchKey.Contains(key))))
                .Select(person => person.Id);
            var households = db.Set<Household>().Where(household => !household.IsDeleted && (household.SearchKey.Contains(key) ||
                db.Set<PersonHouseholdLink>().Any(link => !link.IsDeleted && link.HouseholdId == household.Id && people.Contains(link.PersonId))))
                .Select(household => household.Id);
            var deceased = db.Set<DeceasedRecord>().Where(record => !record.IsDeleted && (record.SecularSearchKey.Contains(key) || people.Contains(record.PersonId) ||
                db.Set<DeceasedHouseholdLink>().Any(link => !link.IsDeleted && link.DeceasedRecordId == record.Id && households.Contains(link.HouseholdId)) ||
                db.Set<DeceasedPersonLink>().Any(link => !link.IsDeleted && link.DeceasedRecordId == record.Id && people.Contains(link.RelatedPersonId))))
                .Select(record => record.Id);
            spaces = spaces.Where(space => space.CodeSearchKey.Contains(key) ||
                db.Set<BurialRight>().Any(right => right.BurialSpaceId == space.Id && right.Status == CurrentRecordStatus.Current &&
                    ((right.HolderPersonId != null && people.Contains(right.HolderPersonId.Value)) ||
                     (right.ContactPersonId != null && people.Contains(right.ContactPersonId.Value)) ||
                     (right.HouseholdId != null && households.Contains(right.HouseholdId.Value)))) ||
                db.Set<IntermentRecord>().Any(record => record.BurialSpaceId == space.Id && record.Status == CurrentRecordStatus.Current && deceased.Contains(record.DeceasedRecordId)));
        }
        return await spaces.OrderBy(value => value.CodeKey).ThenBy(value => value.BurialSiteId).ThenBy(value => value.NumberingScopeNodeId)
            .ThenBy(value => value.Id).Skip(skip).Take(take).ToArrayAsync(token).ConfigureAwait(false);
    }
}
