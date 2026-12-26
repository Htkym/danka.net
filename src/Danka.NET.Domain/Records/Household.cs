namespace Danka.NET.Domain.Records;

public sealed class Household : SoftDeletableEntity, ICsvImportedRecord
{
    public Guid? ImportBatchId { get; set; }
    public string? HouseholdCode { get; set; }
    public string? HouseholdCodeKey { get; set; }
    public string DisplayNameRaw { get; set; } = "";
    public string? ReadingRaw { get; set; }
    public string SearchKey { get; set; } = "";
    public string? PostalCodeRaw { get; set; }
    public string? AddressRaw { get; set; }
    public string PhoneKey { get; set; } = "";
    public string? PhoneRaw { get; set; }
    public Guid? DistrictId { get; set; }
    public Guid? CategoryId { get; set; }
    public Guid? RepresentativePersonId { get; set; }
    public string? NoteRaw { get; set; }
}
