using System.Text;
using Danka.NET.Application.Ledger;
using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Records;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using SQLitePCL;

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
    public async ValueTask<IReadOnlyList<DeceasedPersonInfo>> DeceasedPeopleInfoAsync(IReadOnlyCollection<Guid> people, CancellationToken token) =>
        await (from person in db.Set<Person>().AsNoTracking()
               join name in db.Set<DharmaNameRecord>().Where(n => n.Status == CurrentRecordStatus.Current)
                   on person.Id equals name.PersonId into names
               from name in names.DefaultIfEmpty()
               where people.Contains(person.Id)
               select new DeceasedPersonInfo(person.Id, person.BirthDate, name.NameRaw, name.ReadingRaw))
            .ToArrayAsync(token).ConfigureAwait(false);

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
        var aliases = db.Set<PersonSearchAlias>().FromSqlRaw("SELECT * FROM PersonSearchAlias WHERE IsDeleted = 0");
        var links = db.Set<PersonHouseholdLink>().FromSqlRaw("SELECT * FROM PersonHouseholdLink WHERE IsDeleted = 0");
        var names = db.Set<DharmaNameRecord>().Where(n => n.Status == CurrentRecordStatus.Current);
        return await (from p in people
                      join name in names on p.Id equals name.PersonId into active
                      from name in active.DefaultIfEmpty()
                      join death in db.Set<DeceasedRecord>() on p.Id equals death.PersonId into records
                      from death in records.DefaultIfEmpty()
                      select new PersonListRow(p.Id, p.IsDeleted, p.NameRaw, p.ReadingRaw, p.PhoneRaw, p.AddressRaw,
                          p.BirthDate == null ? null : p.BirthDate.RawText,
                          aliases.Where(a => a.PersonId == p.Id).GroupBy(a => a.PersonId)
                              .Select(g => string.Join("・", g.Select(a => a.TextRaw))).FirstOrDefault() ?? "",
                          (from link in links join home in db.Set<Household>() on link.HouseholdId equals home.Id
                           where link.PersonId == p.Id && !home.IsDeleted group home by link.PersonId into homes
                           select string.Join("・", homes.Select(h => h.DisplayNameRaw))).FirstOrDefault() ?? "",
                          links.Where(l => l.PersonId == p.Id && l.HouseholdId == householdId)
                              .Select(l => l.RelationshipRaw).FirstOrDefault())
                      {
                          DharmaNameRaw = name.NameRaw,
                          DharmaReadingRaw = name.ReadingRaw,
                          AliasReadings = aliases.Where(a => a.PersonId == p.Id && a.ReadingRaw != null).GroupBy(a => a.PersonId)
                              .Select(g => string.Join("・", g.Select(a => a.ReadingRaw))).FirstOrDefault(),
                          IsDeceased = death != null
                      }).ToArrayAsync(token).ConfigureAwait(false);
    }

    public async ValueTask<IReadOnlyList<DeceasedListRow>> ListDeceasedAsync(string key, Guid? householdId, bool deleted, int? take, CancellationToken token)
    {
        if (key.Length == 0 && householdId is null && !deleted && take is null)
            return await ActiveDeceasedAsync(token).ConfigureAwait(false);
        var deaths = Deceased(key, householdId, deleted);
        if (take.HasValue) deaths = deaths.Take(take.Value);
        var links = db.Set<DeceasedHouseholdLink>().FromSqlRaw("SELECT * FROM DeceasedHouseholdLink WHERE IsDeleted = 0");
        var names = db.Set<DharmaNameRecord>().Where(n => n.Status == CurrentRecordStatus.Current);
        return await (from d in deaths
                      join person in db.Set<Person>().Where(p => !p.IsDeleted) on d.PersonId equals person.Id into people
                      from person in people.DefaultIfEmpty()
                      join name in names on d.PersonId equals name.PersonId into active
                      from name in active.DefaultIfEmpty()
                      select new DeceasedListRow(d.Id, d.Revision, d.IsDeleted, d.SecularNameRaw, d.SecularReadingRaw, name.NameRaw,
                          d.DeathDate.RawText, d.DeathDate.GregorianYear, d.DeathDate.VerificationStatus,
                          d.RecordedAgeLabel, d.RecordedAgeText, links.Count(l => l.DeceasedRecordId == d.Id))
                      {
                          PersonId = d.PersonId, DharmaReadingRaw = name.ReadingRaw, NoteRaw = d.NoteRaw,
                          BirthDateRaw = person.BirthDate == null ? null : person.BirthDate.RawText,
                          Households = (from link in links join home in db.Set<Household>() on link.HouseholdId equals home.Id
                              where link.DeceasedRecordId == d.Id && !home.IsDeleted group home by link.DeceasedRecordId into homes
                              select string.Join("・", homes.Select(h => h.DisplayNameRaw))).FirstOrDefault() ?? ""
                      })
            .ToArrayAsync(token).ConfigureAwait(false);
    }

    private async ValueTask<IReadOnlyList<DeceasedListRow>> ActiveDeceasedAsync(CancellationToken token)
    {
        var command = db.GetService<IRawSqlCommandBuilder>().Build("""
            SELECT d.Id, d.Revision, d.SecularNameRaw, d.SecularReadingRaw, n.NameRaw,
                   d.DeathDate_RawText, d.DeathDate_GregorianYear, d.DeathDate_VerificationStatus,
                   d.RecordedAgeLabel, d.RecordedAgeText,
                   (SELECT COUNT(*) FROM DeceasedHouseholdLink l WHERE l.IsDeleted = 0 AND l.DeceasedRecordId = d.Id), n.ReadingRaw, d.PersonId,
                   p.BirthDate_RawText, d.NoteRaw,
                   (SELECT group_concat(h.DisplayNameRaw, '・') FROM DeceasedHouseholdLink l
                    JOIN Household h ON l.HouseholdId = h.Id AND h.IsDeleted = 0
                    WHERE l.IsDeleted = 0 AND l.DeceasedRecordId = d.Id)
            FROM DeceasedRecord d
            LEFT JOIN Person p ON p.Id = d.PersonId AND p.IsDeleted = 0
            LEFT JOIN DharmaNameRecord n ON n.PersonId = d.PersonId AND n.Status = 'Current'
            WHERE NOT d.IsDeleted
            ORDER BY d.SecularSearchKey, d.Id
            """);
        await using var result = await command.ExecuteReaderAsync(new(db.GetService<IRelationalConnection>(), null, null,
            db, db.GetService<IRelationalCommandDiagnosticsLogger>()), token).ConfigureAwait(false);
        var reader = (SqliteDataReader)result.DbDataReader;
        var statement = reader.Handle!;
        var rows = new List<DeceasedListRow>();
        while (reader.Read())
        {
            token.ThrowIfCancellationRequested();
            rows.Add(new DeceasedListRow(Guid.Parse(raw.sqlite3_column_blob(statement, 0)), raw.sqlite3_column_int64(statement, 1), false,
                Encoding.UTF8.GetString(raw.sqlite3_column_blob(statement, 2)), OptionalText(3), OptionalText(4), OptionalText(5),
                raw.sqlite3_column_type(statement, 6) == raw.SQLITE_NULL ? null : raw.sqlite3_column_int(statement, 6),
                Verification(raw.sqlite3_column_blob(statement, 7)), OptionalText(8), OptionalText(9), raw.sqlite3_column_int(statement, 10))
            {
                PersonId = Guid.Parse(raw.sqlite3_column_blob(statement, 12)), DharmaReadingRaw = OptionalText(11),
                BirthDateRaw = OptionalText(13), NoteRaw = OptionalText(14), Households = OptionalText(15) ?? ""
            });
        }
        return rows;

        string? OptionalText(int index) => raw.sqlite3_column_type(statement, index) == raw.SQLITE_NULL
            ? null : Encoding.UTF8.GetString(raw.sqlite3_column_blob(statement, index));

        static VerificationStatus Verification(ReadOnlySpan<byte> value)
        {
            if (value.SequenceEqual("Confirmed"u8)) return VerificationStatus.Confirmed;
            if (value.SequenceEqual("Unverified"u8)) return VerificationStatus.Unverified;
            if (value.SequenceEqual("NeedsReview"u8)) return VerificationStatus.NeedsReview;
            throw new InvalidDataException("Unknown death date verification status.");
        }
    }

    public async ValueTask<IReadOnlyList<PersonSearchAlias>> AliasesAsync(IReadOnlyCollection<Guid> ids, CancellationToken token) => await db.Set<PersonSearchAlias>().Where(value => ids.Contains(value.PersonId) && !value.IsDeleted).OrderBy(value => value.Id).ToArrayAsync(token).ConfigureAwait(false);
    public async ValueTask<IReadOnlyList<PersonHouseholdLink>> PersonHouseholdsAsync(IReadOnlyCollection<Guid> ids, CancellationToken token) => await db.Set<PersonHouseholdLink>().Where(value => ids.Contains(value.PersonId) && !value.IsDeleted).OrderBy(value => value.Id).ToArrayAsync(token).ConfigureAwait(false);
    public async ValueTask<IReadOnlyList<DeceasedHouseholdLink>> DeceasedHouseholdsAsync(IReadOnlyCollection<Guid> ids, CancellationToken token) => await db.Set<DeceasedHouseholdLink>().Where(value => ids.Contains(value.DeceasedRecordId) && !value.IsDeleted).OrderBy(value => value.Id).ToArrayAsync(token).ConfigureAwait(false);
    public async ValueTask<IReadOnlyList<DeceasedPersonLink>> DeceasedPeopleAsync(IReadOnlyCollection<Guid> ids, CancellationToken token) => await db.Set<DeceasedPersonLink>().Where(value => ids.Contains(value.DeceasedRecordId) && !value.IsDeleted).OrderBy(value => value.Id).ToArrayAsync(token).ConfigureAwait(false);
    public async ValueTask<DharmaNameRecord?> CurrentDharmaNameAsync(Guid personId, CancellationToken token) => await db.Set<DharmaNameRecord>().SingleOrDefaultAsync(value => value.PersonId == personId && value.Status == CurrentRecordStatus.Current, token).ConfigureAwait(false);

    public async ValueTask<IReadOnlyList<DharmaNameRecord>> DharmaNamesAsync(Guid personId, CancellationToken token) =>
        await db.Set<DharmaNameRecord>().AsNoTracking().Where(value => value.PersonId == personId).ToArrayAsync(token).ConfigureAwait(false);

    public async ValueTask SupersedeDharmaNameAsync(DharmaNameRecord current, CancellationToken token)
    {
        if (current.Status != CurrentRecordStatus.Current) throw new InvalidOperationException("Only current names may be superseded.");
        current.Status = CurrentRecordStatus.Historical;
        await db.SaveChangesAsync(token).ConfigureAwait(false);
    }
    public async ValueTask<bool> IsRepresentativeAsync(Guid personId, Guid householdId, CancellationToken token) => await db.Set<Household>().AnyAsync(value => value.Id == householdId && !value.IsDeleted && value.RepresentativePersonId == personId, token).ConfigureAwait(false);

    public async ValueTask<bool> HasPersonDependenciesAsync(Guid personId, CancellationToken token) =>
        await db.Set<Household>().AnyAsync(value => value.RepresentativePersonId == personId && !value.IsDeleted, token).ConfigureAwait(false) ||
        await db.Set<PersonHouseholdLink>().AnyAsync(value => value.PersonId == personId && !value.IsDeleted, token).ConfigureAwait(false) ||
        await db.Set<KinshipLink>().AnyAsync(link => !link.IsDeleted && (link.FirstPersonId == personId || link.SecondPersonId == personId), token).ConfigureAwait(false) ||
        await db.Set<DeceasedRecord>().AnyAsync(value => value.PersonId == personId && !value.IsDeleted, token).ConfigureAwait(false) ||
        await db.Set<DeceasedPersonLink>().AnyAsync(value => value.RelatedPersonId == personId && !value.IsDeleted, token).ConfigureAwait(false) ||
        await db.Set<BurialRight>().AnyAsync(value => (value.HolderPersonId == personId || value.ContactPersonId == personId) && value.Status == CurrentRecordStatus.Current, token).ConfigureAwait(false);

    public async ValueTask<bool> HasDeceasedDependenciesAsync(Guid deceasedId, CancellationToken token) =>
        await db.Set<MemorialTabletRecord>().AnyAsync(t => !t.IsDeleted && t.DeceasedRecordId == deceasedId, token).ConfigureAwait(false) ||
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
