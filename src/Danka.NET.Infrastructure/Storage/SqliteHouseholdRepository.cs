using Danka.NET.Application.Ledger;
using Danka.NET.Domain.Records;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Storage;

internal sealed class SqliteHouseholdRepository(DankaDbContext db) : IHouseholdRepository
{
    public async ValueTask<Household?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        await db.Set<Household>().SingleOrDefaultAsync(value => value.Id == id, cancellationToken).ConfigureAwait(false);

    public async ValueTask<IReadOnlyList<HouseholdDetails>> SearchAsync(string searchKey, Guid? districtId, Guid? categoryId, bool deleted, int skip, int take, CancellationToken cancellationToken) =>
        await db.Set<Household>().AsNoTracking().Where(value => value.IsDeleted == deleted &&
            (searchKey == "" || value.SearchKey.Contains(searchKey)) &&
            (districtId == null || value.DistrictId == districtId) && (categoryId == null || value.CategoryId == categoryId))
            .OrderBy(value => value.SearchKey).ThenBy(value => value.Id).Skip(skip).Take(take)
            .Select(value => HouseholdDetails.From(value, db.Set<Person>()
                .Where(person => !person.IsDeleted && person.Id == value.RepresentativePersonId)
                .Select(person => person.NameRaw).FirstOrDefault()))
            .ToArrayAsync(cancellationToken).ConfigureAwait(false);

    public async ValueTask<bool> IsActiveLookupAsync(Guid id, LookupKind kind, CancellationToken cancellationToken) =>
        await db.Set<BasicLookup>().AnyAsync(value => value.Id == id && value.Kind == kind && value.IsActive, cancellationToken).ConfigureAwait(false);

    public async ValueTask<bool> IsActivePersonAsync(Guid id, CancellationToken cancellationToken) =>
        await db.Set<Person>().AnyAsync(value => value.Id == id && !value.IsDeleted, cancellationToken).ConfigureAwait(false);

    public async ValueTask<bool> HasPersonLinkAsync(Guid householdId, Guid personId, CancellationToken cancellationToken) =>
        await db.Set<PersonHouseholdLink>().AnyAsync(value => value.HouseholdId == householdId && value.PersonId == personId && !value.IsDeleted, cancellationToken).ConfigureAwait(false);

    public async ValueTask<bool> HasDependenciesAsync(Guid householdId, CancellationToken cancellationToken) =>
        await db.Set<PersonHouseholdLink>().AnyAsync(value => value.HouseholdId == householdId && !value.IsDeleted, cancellationToken).ConfigureAwait(false) ||
        await db.Set<DeceasedHouseholdLink>().AnyAsync(value => value.HouseholdId == householdId && !value.IsDeleted, cancellationToken).ConfigureAwait(false) ||
        await db.Set<BurialRight>().AnyAsync(value => value.HouseholdId == householdId && value.Status == CurrentRecordStatus.Current, cancellationToken).ConfigureAwait(false);

    public void Add(Household household) => db.Add(household);
    public void Update(Household household) => db.Entry(household).Property(value => value.Revision).IsModified = true;
    public void AddPersonLink(PersonHouseholdLink link) => db.Add(link);
}
