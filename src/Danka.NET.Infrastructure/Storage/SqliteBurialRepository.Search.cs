using Danka.NET.Domain.Records;
using Danka.NET.Application.Burial;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Storage;

internal sealed partial class SqliteBurialRepository
{
    public async ValueTask<IReadOnlyList<BurialSpace>> SpacesAsync(Guid? siteId, Guid? locationId, string key, bool deleted, int skip, int take, CancellationToken token, Guid? householdId = null) =>
        await Filter(siteId, locationId, key, deleted, householdId).Skip(skip).Take(take).ToArrayAsync(token).ConfigureAwait(false);

    public async ValueTask<IReadOnlyList<BurialSpaceListRow>> ListBurialSpaceAsync(Guid? siteId, Guid? locationId, string key,
        bool deleted, Guid? householdId, int? take, CancellationToken token)
    {
        var spaces = Filter(siteId, locationId, key, deleted, householdId);
        if (take.HasValue) spaces = spaces.Take(take.Value);
        var rows = await (from space in spaces
                          join right in db.Set<BurialRight>().Where(r => r.Status == CurrentRecordStatus.Current)
                              on space.Id equals right.BurialSpaceId into rights
                          from right in rights.DefaultIfEmpty()
                          join home in db.Set<Household>().Where(h => !h.IsDeleted) on right.HouseholdId equals home.Id into homes
                          from home in homes.DefaultIfEmpty()
                          join person in db.Set<Person>().Where(p => !p.IsDeleted) on right.HolderPersonId equals person.Id into people
                          from person in people.DefaultIfEmpty()
                          select new
                          {
                              space.Id, space.IsDeleted,
                              Input = new BurialSpaceInput(space.BurialSiteId, space.NumberingScopeNodeId, space.CodeRaw, space.Kind,
                                  space.UsageStatus, space.CheckStatus, space.CheckReasonRaw, space.RestrictionStatus, space.RestrictionNoteRaw, space.NoteRaw),
                              Home = right.HouseholdId == null ? null : home.DisplayNameRaw ?? "削除済み世帯",
                              Holder = right.HolderPersonId == null ? null : person.NameRaw ?? "削除済み人物"
                          }).ToArrayAsync(token).ConfigureAwait(false);
        return rows.GroupBy(row => row.Id).Select(group =>
        {
            var row = group.First();
            var holders = group.Select(r => r.Home is null ? r.Holder : r.Holder is null ? r.Home : r.Home + " ・ " + r.Holder);
            return new BurialSpaceListRow(row.Id, row.IsDeleted, row.Input, string.Join("、", holders));
        }).ToArray();
    }

    private IQueryable<BurialSpace> Filter(Guid? siteId, Guid? locationId, string key, bool deleted, Guid? householdId)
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
            var ids = SearchIndex.Matches(db, key, nameof(BurialSpace));
            spaces = spaces.Where(space => ids.Contains(space.Id));
        }
        return spaces.OrderBy(value => value.CodeKey).ThenBy(value => value.BurialSiteId).ThenBy(value => value.NumberingScopeNodeId)
            .ThenBy(value => value.Id);
    }
}
