namespace Danka.NET.Application.Ledger;

public sealed record HouseholdInput(string DisplayNameRaw, string? ReadingRaw = null, string? PostalCodeRaw = null,
    string? AddressRaw = null, string? PhoneRaw = null, Guid? DistrictId = null, Guid? CategoryId = null,
    Guid? RepresentativePersonId = null, string? NoteRaw = null)
{
    public override string ToString() => nameof(HouseholdInput);
}
