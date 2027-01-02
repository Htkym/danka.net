using Danka.NET.Domain.Records;

namespace Danka.NET.Application.Ledger;

public sealed record HouseholdInput(string DisplayNameRaw, string? PostalCodeRaw = null,
    string? AddressRaw = null, string? PhoneRaw = null, Guid? DistrictId = null, Guid? CategoryId = null,
    Guid? RepresentativePersonId = null, string? NoteRaw = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? HouseholdCode = null, int? MaintenanceFeeYen = null, GraveStatus GraveStatus = GraveStatus.Unknown,
    int? BuddhaCountOverride = null)
{
    public override string ToString() => nameof(HouseholdInput);
}
