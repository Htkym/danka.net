using Danka.NET.Application.Ledger;
using Danka.NET.Domain.Records;
using Microsoft.EntityFrameworkCore;
using ZenPredicator;

namespace Danka.NET.Infrastructure.Storage;

internal sealed class SqliteHouseholdRepository(DankaDbContext db) : IHouseholdRepository
{
    public async ValueTask<Household?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        await db.Set<Household>().SingleOrDefaultAsync(value => value.Id == id, cancellationToken).ConfigureAwait(false);

    public async ValueTask<HouseholdDetails?> GetDetailsAsync(Guid id, bool deleted, CancellationToken cancellationToken) =>
        await Details(db.Set<Household>().AsNoTracking().Where(h => h.Id == id && h.IsDeleted == deleted))
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);

    public async ValueTask<IReadOnlyList<HouseholdDetails>> SearchAsync(string searchKey, Guid? districtId, Guid? categoryId,
        bool deleted, int skip, int take, CancellationToken cancellationToken) =>
        await Details(Filter(searchKey, districtId, categoryId, deleted).Skip(skip).Take(take))
            .ToArrayAsync(cancellationToken).ConfigureAwait(false);

    private IQueryable<Guid> LinkedHouseholds =>
        from link in db.Set<DeceasedHouseholdLink>()
        join person in db.Set<DeceasedRecord>() on link.DeceasedRecordId equals person.Id
        where !link.IsDeleted && !person.IsDeleted
        select link.HouseholdId;

    private IQueryable<HouseholdDetails> Details(IQueryable<Household> households) =>
        from h in households
        join p in db.Set<Person>().Where(p => !p.IsDeleted) on h.RepresentativePersonId equals p.Id into people
        from p in people.DefaultIfEmpty()
        select HouseholdDetails.From(h, p.NameRaw, p.ReadingRaw, LinkedHouseholds.Count(id => id == h.Id),
            db.Set<BurialRight>().Count(right => right.HouseholdId == h.Id && right.Status == CurrentRecordStatus.Current));

    private IQueryable<Household> Filter(string key, Guid? districtId, Guid? categoryId, bool deleted)
    {
        var scope = ZenPredicator.Filter.For<Household>().Equal(row => row.IsDeleted, deleted);
        var criteria = ZenPredicator.Filter.For<Household>()
            .EqualIfSpecified(row => row.DistrictId, districtId)
            .EqualIfSpecified(row => row.CategoryId, categoryId);
        var homes = db.Set<Household>().AsNoTracking().Apply(ScopedFilter<Household>.Create(scope, criteria));
        if (key.Length != 0)
        {
            var ids = SearchIndex.Matches(db, key, nameof(Household));
            homes = homes.Where(home => ids.Contains(home.Id));
        }
        return homes.OrderBy(value => value.SearchKey).ThenBy(value => value.Id);
    }

    public async ValueTask<IReadOnlyList<HouseholdListRow>> ListHouseholdAsync(string key, Guid? districtId, Guid? categoryId,
        bool deleted, int? take, CancellationToken token)
    {
        var homes = Filter(key, districtId, categoryId, deleted);
        if (take.HasValue) homes = homes.Take(take.Value);
        return await (from h in homes
                      join p in db.Set<Person>().Where(p => !p.IsDeleted) on h.RepresentativePersonId equals p.Id into people
                      from p in people.DefaultIfEmpty()
                      select new HouseholdListRow(h.Id, h.IsDeleted, h.DisplayNameRaw, p.ReadingRaw, h.PhoneRaw,
                          h.AddressRaw, h.DistrictId, h.CategoryId, p.NameRaw, h.HouseholdCode, h.MaintenanceFeeYen,
                          h.GraveStatus, h.BuddhaCountOverride, LinkedHouseholds.Count(id => id == h.Id), h.PostalCodeRaw,
                          h.NoteRaw)).ToArrayAsync(token).ConfigureAwait(false);
    }

    public async ValueTask<bool> CodeInUseAsync(string key, Guid except, CancellationToken cancellationToken) =>
        await db.Set<Household>().AnyAsync(h => h.Id != except && h.HouseholdCodeKey == key, cancellationToken).ConfigureAwait(false);

    public async ValueTask<bool> IsActiveLookupAsync(Guid id, LookupKind kind, CancellationToken cancellationToken) =>
        await db.Set<BasicLookup>().AnyAsync(value => value.Id == id && value.Kind == kind && value.IsActive, cancellationToken).ConfigureAwait(false);

    public async ValueTask<bool> IsActivePersonAsync(Guid id, CancellationToken cancellationToken) =>
        await db.Set<Person>().AnyAsync(value => value.Id == id && !value.IsDeleted, cancellationToken).ConfigureAwait(false);

    public async ValueTask<bool> HasPersonLinkAsync(Guid householdId, Guid personId, CancellationToken cancellationToken) =>
        await db.Set<PersonHouseholdLink>().AnyAsync(value => value.HouseholdId == householdId && value.PersonId == personId && !value.IsDeleted, cancellationToken).ConfigureAwait(false);

    public async ValueTask<bool> HasDependenciesAsync(Guid householdId, CancellationToken cancellationToken) =>
        await db.Set<PersonHouseholdLink>().AnyAsync(value => value.HouseholdId == householdId && !value.IsDeleted, cancellationToken).ConfigureAwait(false) ||
        await db.Set<DeceasedHouseholdLink>().AnyAsync(value => value.HouseholdId == householdId && !value.IsDeleted, cancellationToken).ConfigureAwait(false) ||
        await db.Set<MemorialTabletRecord>().AnyAsync(value => value.HouseholdId == householdId && !value.IsDeleted, cancellationToken).ConfigureAwait(false) ||
        await db.Set<BurialRight>().AnyAsync(value => value.HouseholdId == householdId && value.Status == CurrentRecordStatus.Current, cancellationToken).ConfigureAwait(false);

    public void Add(Household household) => db.Add(household);
    public void Update(Household household) => db.Entry(household).Property(value => value.Revision).IsModified = true;
    public void AddPersonLink(PersonHouseholdLink link) => db.Add(link);
}
