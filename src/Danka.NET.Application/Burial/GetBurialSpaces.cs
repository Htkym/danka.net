using Zendiator;
namespace Danka.NET.Application.Burial;
public sealed record GetBurialSpaces(Guid? SiteId = null, Guid? LocationId = null, string? Search = null, bool Deleted = false, int Skip = 0, int Take = 100, Guid? HouseholdId = null) : IQuery<IReadOnlyList<BurialSpaceDetails>>
{
    public override string ToString() => nameof(GetBurialSpaces);
}
