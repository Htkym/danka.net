using Danka.NET.Domain.Records;

namespace Danka.NET.Application.Ledger;

public sealed record HouseholdDetails(Guid Id, long Revision, HouseholdInput Input, bool IsDeleted, string? DeleteReason)
{
    public string? RepresentativeName { get; init; }

    public string? RepresentativeReading { get; init; }
    public int LinkedDeceasedCount { get; init; }
    public int ActiveBurialRightCount { get; init; }
    public int? BuddhaCountOverride => Input.BuddhaCountOverride;
    public int EffectiveBuddhaCount => BuddhaCountOverride ?? LinkedDeceasedCount;

    public static HouseholdDetails From(Household entity, string? representativeName = null,
        string? representativeReading = null, int linkedDeceasedCount = 0, int activeBurialRightCount = 0) =>
        new(entity.Id, entity.Revision, LedgerMappingProfileMaps.MapToHouseholdInput(entity), entity.IsDeleted, entity.DeleteReason)
        {
            RepresentativeName = representativeName, RepresentativeReading = representativeReading,
            LinkedDeceasedCount = linkedDeceasedCount, ActiveBurialRightCount = activeBurialRightCount
        };

    public override string ToString() => nameof(HouseholdDetails);
}
