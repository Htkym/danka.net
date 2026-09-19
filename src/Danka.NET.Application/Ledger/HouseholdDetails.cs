using Danka.NET.Domain.Records;

namespace Danka.NET.Application.Ledger;

public sealed record HouseholdDetails(Guid Id, long Revision, HouseholdInput Input, bool IsDeleted, string? DeleteReason)
{
    internal static HouseholdDetails From(Household entity) => new(entity.Id, entity.Revision,
        new(entity.DisplayNameRaw, entity.ReadingRaw, entity.PostalCodeRaw, entity.AddressRaw, entity.PhoneRaw,
            entity.DistrictId, entity.CategoryId, entity.RepresentativePersonId, entity.NoteRaw), entity.IsDeleted, entity.DeleteReason);
    public override string ToString() => nameof(HouseholdDetails);
}
