using Danka.NET.Domain.Records;

namespace Danka.NET.Application.Ledger;

public sealed record HouseholdDetails(Guid Id, long Revision, HouseholdInput Input, bool IsDeleted, string? DeleteReason)
{
    public string? RepresentativeName { get; init; }

    public static HouseholdDetails From(Household entity, string? representativeName = null) =>
        new(entity.Id, entity.Revision, new HouseholdInput(entity.DisplayNameRaw, null, entity.PostalCodeRaw,
            entity.AddressRaw, entity.PhoneRaw, entity.DistrictId, entity.CategoryId, entity.RepresentativePersonId, entity.NoteRaw, entity.HouseholdCode), entity.IsDeleted, entity.DeleteReason)
        { RepresentativeName = representativeName };

    public override string ToString() => nameof(HouseholdDetails);
}
