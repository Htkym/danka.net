using Danka.NET.Application.Ledger;
using Danka.NET.Domain.Records;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Storage;

internal sealed class SqlitePeopleRepository(DankaDbContext db) : IPeopleRepository
{
    public ValueTask<Person?> FindPersonAsync(Guid id, CancellationToken token) => db.Set<Person>().FindAsync([id], token);

    public async ValueTask<IReadOnlyList<DeathMembership>> DeathMembershipsAsync(Guid personId, CancellationToken token) =>
        await (from home in db.Set<Household>().AsNoTracking()
               join link in db.Set<PersonHouseholdLink>().Where(row => row.PersonId == personId && !row.IsDeleted)
                   on home.Id equals link.HouseholdId into matches
               from link in matches.DefaultIfEmpty()
               where !home.IsDeleted && (home.RepresentativePersonId == personId || link != null)
               orderby home.SearchKey, home.Id
               select new DeathMembership(home.Id, home.Revision, home.DisplayNameRaw, link.RelationshipRaw, home.RepresentativePersonId == personId))
            .ToArrayAsync(token).ConfigureAwait(false);
    public async ValueTask<DeceasedRecord?> FindDeceasedAsync(Guid id, CancellationToken token) => await db.Set<DeceasedRecord>().SingleOrDefaultAsync(value => value.Id == id, token).ConfigureAwait(false);
    public async ValueTask<LinkedDeath?> DeathForPersonAsync(Guid personId, CancellationToken token) =>
        await db.Set<DeceasedRecord>().AsNoTracking().Where(d => d.PersonId == personId && !d.IsDeleted)
            .Select(d => new LinkedDeath(d.Id, d.DeathDate)).SingleOrDefaultAsync(token).ConfigureAwait(false);
    public async ValueTask<bool> HasDeceasedAsync(Guid personId, Guid exceptId, CancellationToken token) => await db.Set<DeceasedRecord>().AnyAsync(value => value.PersonId == personId && value.Id != exceptId, token).ConfigureAwait(false);

    private IQueryable<Person> People(string key, Guid? householdId, bool deleted)
    {
        var rows = db.Set<Person>().AsNoTracking().Where(p => p.IsDeleted == deleted);
        if (householdId.HasValue) rows = rows.Where(p => db.Set<PersonHouseholdLink>().Any(l => l.PersonId == p.Id && l.HouseholdId == householdId && !l.IsDeleted));
        if (key.Length != 0)
        {
            var ids = SearchIndex.Matches(db, key, nameof(Person));
            rows = rows.Where(p => ids.Contains(p.Id));
        }
        return rows.OrderBy(p => p.SearchKey).ThenBy(p => p.Id);
    }

    private IQueryable<DeceasedRecord> Deceased(string key, Guid? householdId, bool deleted)
    {
        var rows = db.Set<DeceasedRecord>().AsNoTracking().Where(d => d.IsDeleted == deleted);
        if (householdId.HasValue) rows = rows.Where(d => db.Set<DeceasedHouseholdLink>().Any(l => l.DeceasedRecordId == d.Id && l.HouseholdId == householdId && !l.IsDeleted));
        if (key.Length != 0)
        {
            var ids = SearchIndex.Matches(db, key, nameof(DeceasedRecord));
            rows = rows.Where(d => ids.Contains(d.Id));
        }
        return rows.OrderBy(d => d.SecularSearchKey).ThenBy(d => d.Id);
    }

    public async ValueTask<IReadOnlyList<Person>> SearchPeopleAsync(string key, Guid? householdId, bool deleted, int skip, int take, CancellationToken token) =>
        await People(key, householdId, deleted).Skip(skip).Take(take).ToArrayAsync(token).ConfigureAwait(false);

    public async ValueTask<IReadOnlyList<DeceasedRecord>> SearchDeceasedAsync(string key, Guid? householdId, bool deleted, int skip, int take, CancellationToken token) =>
        await Deceased(key, householdId, deleted).Skip(skip).Take(take).ToArrayAsync(token).ConfigureAwait(false);

    public async ValueTask<IReadOnlyList<PersonListRow>> ListPersonAsync(string key, Guid? householdId, bool deleted, int? take, CancellationToken token)
    {
        var people = People(key, householdId, deleted);
        if (take.HasValue) people = people.Take(take.Value);
        return await people.Select(p => new PersonListRow(p.Id, p.IsDeleted, p.NameRaw, p.ReadingRaw, p.PhoneRaw, p.AddressRaw,
            p.BirthDate == null ? null : p.BirthDate.RawText,
            db.Set<PersonSearchAlias>().Where(a => !a.IsDeleted && a.PersonId == p.Id).GroupBy(a => a.PersonId)
                .Select(g => string.Join("・", g.Select(a => a.TextRaw))).FirstOrDefault() ?? "",
            (from link in db.Set<PersonHouseholdLink>() join home in db.Set<Household>() on link.HouseholdId equals home.Id
             where link.PersonId == p.Id && !link.IsDeleted && !home.IsDeleted group home by link.PersonId into homes
             select string.Join("・", homes.Select(h => h.DisplayNameRaw))).FirstOrDefault() ?? "",
            db.Set<PersonHouseholdLink>().Where(l => !l.IsDeleted && l.PersonId == p.Id && l.HouseholdId == householdId)
                .Select(l => l.RelationshipRaw).FirstOrDefault())).ToArrayAsync(token).ConfigureAwait(false);
    }

    public async ValueTask<IReadOnlyList<DeceasedListRow>> ListDeceasedAsync(string key, Guid? householdId, bool deleted, int? take, CancellationToken token)
    {
        var deaths = Deceased(key, householdId, deleted);
        if (take.HasValue) deaths = deaths.Take(take.Value);
        var links = db.Set<DeceasedHouseholdLink>().FromSqlRaw("SELECT * FROM DeceasedHouseholdLink WHERE IsDeleted = 0");
        var names = db.Set<DharmaNameRecord>().Where(n => n.Status == CurrentRecordStatus.Current);
        return await (from d in deaths
                      join name in names on d.PersonId equals name.PersonId into active
                      from name in active.DefaultIfEmpty()
                      select new DeceasedListRow(d.Id, d.Revision, d.IsDeleted, d.SecularNameRaw, d.SecularReadingRaw, name.NameRaw,
                          d.DeathDate.RawText, d.DeathDate.GregorianYear, d.DeathDate.VerificationStatus,
                          d.RecordedAgeLabel, d.RecordedAgeText, links.Count(l => l.DeceasedRecordId == d.Id)))
            .ToArrayAsync(token).ConfigureAwait(false);
    }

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
