using Danka.NET.Application.Genealogy;
using Danka.NET.Domain.Genealogy;
using Danka.NET.Domain.Records;
using Microsoft.EntityFrameworkCore;
using ZenPredicator;

namespace Danka.NET.Infrastructure.Storage;

internal sealed class SqliteGenealogyRepository(DankaDbContext db) : IGenealogyRepository
{
    private static readonly Filter<KinshipLink> Active = Filter.For<KinshipLink>().Equal(row => row.IsDeleted, false);

    public async ValueTask<Guid?> HouseholdForAsync(Guid personId, CancellationToken token) =>
        await db.Set<Household>().AsNoTracking()
            .Where(h => !h.IsDeleted && (h.RepresentativePersonId == personId ||
                db.Set<PersonHouseholdLink>().Any(l => !l.IsDeleted && l.HouseholdId == h.Id && l.PersonId == personId) ||
                (from l in db.Set<DeceasedHouseholdLink>()
                 join d in db.Set<DeceasedRecord>() on l.DeceasedRecordId equals d.Id
                 where !l.IsDeleted && l.HouseholdId == h.Id && !d.IsDeleted && d.PersonId == personId select d).Any()))
            .OrderByDescending(h => h.RepresentativePersonId == personId).ThenBy(h => h.SearchKey).ThenBy(h => h.Id)
            .Select(h => (Guid?)h.Id).FirstOrDefaultAsync(token).ConfigureAwait(false);

    public async ValueTask<IReadOnlyList<FamilyMember>> MembersAsync(Guid? householdId, Guid[] people, CancellationToken token)
    {
        var homes = db.Set<PersonHouseholdLink>().FromSqlRaw("SELECT * FROM PersonHouseholdLink WHERE IsDeleted = 0")
            .Where(l => l.HouseholdId == householdId);
        var registers = db.Set<DeceasedHouseholdLink>().FromSqlRaw("SELECT * FROM DeceasedHouseholdLink WHERE IsDeleted = 0")
            .Where(l => l.HouseholdId == householdId);
        var deceased = db.Set<DeceasedRecord>().Where(d => !d.IsDeleted);
        var members = db.Set<Person>().AsNoTracking().Where(p => !p.IsDeleted);
        if (householdId.HasValue)
        {
            var ids = homes.Select(l => l.PersonId)
                .Union(from r in registers join d in deceased on r.DeceasedRecordId equals d.Id select d.PersonId);
            members = members.Where(p => ids.Contains(p.Id) || people.Contains(p.Id));
        }
        else members = members.Where(p => people.Contains(p.Id));
        var names = db.Set<DharmaNameRecord>().Where(n => n.Status == CurrentRecordStatus.Current);
        return await (from p in members
                      join name in names on p.Id equals name.PersonId into current
                      from name in current.DefaultIfEmpty()
                      join d in db.Set<DeceasedRecord>() on p.Id equals d.PersonId into deaths
                      from d in deaths.DefaultIfEmpty()
                      select new FamilyMember(p.Id, d == null || d.IsDeleted ? p.NameRaw : d.SecularNameRaw,
                          d == null || d.IsDeleted ? p.ReadingRaw : d.SecularReadingRaw,
                          name.NameRaw, name.ReadingRaw, p.BirthDate, d != null && d.IsDeleted ? new() : d.DeathDate,
                          d == null || d.IsDeleted || d.RecordedAgeText == null ? null : (d.RecordedAgeLabel ?? "享年") + d.RecordedAgeText,
                          homes.Where(l => l.PersonId == p.Id).Select(l => l.RelationshipRaw).FirstOrDefault() ??
                          registers.Where(l => !d.IsDeleted && l.DeceasedRecordId == d.Id).Select(l => l.RelationshipRaw).FirstOrDefault(),
                          p.CreatedAtUtc, false, false))
            .ToArrayAsync(token).ConfigureAwait(false);
    }

    public async ValueTask<IReadOnlyList<KinshipLink>> LinksAsync(Guid[] people, CancellationToken token)
    {
        if (people.Length == 0) return [];
        var endpoints = Filter.For<KinshipLink>().In(row => row.FirstPersonId, people).OrIn(row => row.SecondPersonId, people);
        return await db.Set<KinshipLink>().AsNoTracking().Apply(ScopedFilter<KinshipLink>.Create(Active, endpoints))
            .ToArrayAsync(token).ConfigureAwait(false);
    }

    public async ValueTask<IReadOnlyList<FamilyConnection>> ConnectionsAsync(CancellationToken token) =>
        await db.Set<KinshipLink>().AsNoTracking().Apply(Active)
            .Select(l => new FamilyConnection(l.Id, l.FirstPersonId, l.SecondPersonId, l.Kind, l.LineageKind, l.SortOrder))
            .ToArrayAsync(token).ConfigureAwait(false);

    public ValueTask<KinshipLink?> FindAsync(Guid id, CancellationToken token) => db.Set<KinshipLink>().FindAsync([id], token);

    public void Add(KinshipLink link) => db.Add(link);
}
