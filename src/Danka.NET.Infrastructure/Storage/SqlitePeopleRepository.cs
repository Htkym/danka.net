using Danka.NET.Application.Ledger;
using Danka.NET.Domain.Records;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Storage;

internal sealed class SqlitePeopleRepository(DankaDbContext db) : IPeopleRepository
{
    public async ValueTask<Person?> FindPersonAsync(Guid id, CancellationToken token) => await db.Set<Person>().SingleOrDefaultAsync(value => value.Id == id, token).ConfigureAwait(false);
    public async ValueTask<DeceasedRecord?> FindDeceasedAsync(Guid id, CancellationToken token) => await db.Set<DeceasedRecord>().SingleOrDefaultAsync(value => value.Id == id, token).ConfigureAwait(false);
    public async ValueTask<bool> HasDeceasedAsync(Guid personId, Guid exceptId, CancellationToken token) => await db.Set<DeceasedRecord>().AnyAsync(value => value.PersonId == personId && value.Id != exceptId, token).ConfigureAwait(false);

    public async ValueTask<IReadOnlyList<Person>> SearchPeopleAsync(string key, Guid? householdId, bool deleted, int skip, int take, CancellationToken token) =>
        await db.Set<Person>().AsNoTracking().Where(person => person.IsDeleted == deleted &&
            (householdId == null || db.Set<PersonHouseholdLink>().Any(link => link.PersonId == person.Id && link.HouseholdId == householdId && !link.IsDeleted)) &&
            (key == "" || person.SearchKey.Contains(key) || db.Set<PersonSearchAlias>().Any(alias => alias.PersonId == person.Id && !alias.IsDeleted && alias.SearchKey.Contains(key))))
            .OrderBy(person => person.SearchKey).ThenBy(person => person.Id).Skip(skip).Take(take).ToArrayAsync(token).ConfigureAwait(false);

    public async ValueTask<IReadOnlyList<DeceasedRecord>> SearchDeceasedAsync(string key, Guid? householdId, bool deleted, int skip, int take, CancellationToken token) =>
        await db.Set<DeceasedRecord>().AsNoTracking().Where(deceased => deceased.IsDeleted == deleted &&
            (householdId == null || db.Set<DeceasedHouseholdLink>().Any(link => link.DeceasedRecordId == deceased.Id && link.HouseholdId == householdId && !link.IsDeleted)) &&
            (key == "" || deceased.SecularSearchKey.Contains(key) ||
             db.Set<DharmaNameRecord>().Any(name => name.PersonId == deceased.PersonId && name.Status == CurrentRecordStatus.Current && name.SearchKey.Contains(key)) ||
             db.Set<PersonSearchAlias>().Any(alias => alias.PersonId == deceased.PersonId && !alias.IsDeleted && alias.SearchKey.Contains(key))))
            .OrderBy(deceased => deceased.SecularSearchKey).ThenBy(deceased => deceased.Id).Skip(skip).Take(take).ToArrayAsync(token).ConfigureAwait(false);

    public async ValueTask<IReadOnlyList<PersonSearchAlias>> AliasesAsync(Guid personId, CancellationToken token) => await db.Set<PersonSearchAlias>().Where(value => value.PersonId == personId && !value.IsDeleted).OrderBy(value => value.Id).ToArrayAsync(token).ConfigureAwait(false);
    public async ValueTask<IReadOnlyList<PersonHouseholdLink>> PersonHouseholdsAsync(Guid personId, CancellationToken token) => await db.Set<PersonHouseholdLink>().Where(value => value.PersonId == personId && !value.IsDeleted).OrderBy(value => value.Id).ToArrayAsync(token).ConfigureAwait(false);
    public async ValueTask<IReadOnlyList<DeceasedHouseholdLink>> DeceasedHouseholdsAsync(Guid deceasedId, CancellationToken token) => await db.Set<DeceasedHouseholdLink>().Where(value => value.DeceasedRecordId == deceasedId && !value.IsDeleted).OrderBy(value => value.Id).ToArrayAsync(token).ConfigureAwait(false);
    public async ValueTask<IReadOnlyList<DeceasedPersonLink>> DeceasedPeopleAsync(Guid deceasedId, CancellationToken token) => await db.Set<DeceasedPersonLink>().Where(value => value.DeceasedRecordId == deceasedId && !value.IsDeleted).OrderBy(value => value.Id).ToArrayAsync(token).ConfigureAwait(false);
    public async ValueTask<DharmaNameRecord?> CurrentDharmaNameAsync(Guid personId, CancellationToken token) => await db.Set<DharmaNameRecord>().SingleOrDefaultAsync(value => value.PersonId == personId && value.Status == CurrentRecordStatus.Current, token).ConfigureAwait(false);
    public async ValueTask<bool> IsRepresentativeAsync(Guid personId, Guid householdId, CancellationToken token) => await db.Set<Household>().AnyAsync(value => value.Id == householdId && !value.IsDeleted && value.RepresentativePersonId == personId, token).ConfigureAwait(false);

    public async ValueTask<bool> HasPersonDependenciesAsync(Guid personId, CancellationToken token) =>
        await db.Set<Household>().AnyAsync(value => value.RepresentativePersonId == personId && !value.IsDeleted, token).ConfigureAwait(false) ||
        await db.Set<PersonHouseholdLink>().AnyAsync(value => value.PersonId == personId && !value.IsDeleted, token).ConfigureAwait(false) ||
        await db.Set<DeceasedRecord>().AnyAsync(value => value.PersonId == personId && !value.IsDeleted, token).ConfigureAwait(false) ||
        await db.Set<DeceasedPersonLink>().AnyAsync(value => value.RelatedPersonId == personId && !value.IsDeleted, token).ConfigureAwait(false) ||
        await db.Set<BurialRight>().AnyAsync(value => (value.HolderPersonId == personId || value.ContactPersonId == personId) && value.Status == CurrentRecordStatus.Current, token).ConfigureAwait(false);

    public async ValueTask<bool> HasDeceasedDependenciesAsync(Guid deceasedId, CancellationToken token) =>
        await db.Set<DeceasedHouseholdLink>().AnyAsync(value => value.DeceasedRecordId == deceasedId && !value.IsDeleted, token).ConfigureAwait(false) ||
        await db.Set<DeceasedPersonLink>().AnyAsync(value => value.DeceasedRecordId == deceasedId && !value.IsDeleted, token).ConfigureAwait(false) ||
        await db.Set<IntermentRecord>().AnyAsync(value => value.DeceasedRecordId == deceasedId && value.Status == CurrentRecordStatus.Current, token).ConfigureAwait(false);

    public void Add(Person value) => db.Add(value);
    public void Add(PersonSearchAlias value) => db.Add(value);
    public void Add(PersonHouseholdLink value) => db.Add(value);
    public void Add(DeceasedRecord value) => db.Add(value);
    public void Add(DeceasedHouseholdLink value) => db.Add(value);
    public void Add(DeceasedPersonLink value) => db.Add(value);
    public void Add(DharmaNameRecord value) => db.Add(value);
    public void Update(Person value) => db.Entry(value).Property(row => row.Revision).IsModified = true;
    public void Update(DeceasedRecord value) => db.Entry(value).Property(row => row.Revision).IsModified = true;
}
