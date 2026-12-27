namespace Danka.NET.Application.Memorial;

public sealed record MemorialAddress(Guid HouseholdId, string HouseholdName, string? RepresentativeName,
    string? PostalCode, string? Address, string? Phone, Guid? DistrictId, string? District, string? Category)
{
    public bool CanMail => !string.IsNullOrWhiteSpace(RepresentativeName) && !string.IsNullOrWhiteSpace(PostalCode)
        && !string.IsNullOrWhiteSpace(Address);

    public override string ToString() => nameof(MemorialAddress);
}
