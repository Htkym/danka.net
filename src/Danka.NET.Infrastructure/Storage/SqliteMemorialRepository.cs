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
    public void Add(MemorialRuleSet value) => db.Add(value);
    public void Add(MemorialRuleItem value) => db.Add(value);
    public void Remove(MemorialRuleItem value) => db.Remove(value);
    public void Update(MemorialRuleSet value) => db.Entry(value).Property(row => row.Revision).IsModified = true;
}
