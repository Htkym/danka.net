using Danka.NET.Domain.Dates;

namespace Danka.NET.Domain.Records;

public sealed class Person : SoftDeletableEntity, ICsvImportedRecord
{
    public Guid? ImportBatchId { get; set; }
    public string NameRaw { get; set; } = "";
    public string? ReadingRaw { get; set; }
    public string SearchKey { get; set; } = "";
    public string? PostalCodeRaw { get; set; }
    public string? AddressRaw { get; set; }
    public string PhoneKey { get; set; } = "";
    public string? PhoneRaw { get; set; }
    public HistoricalDate? BirthDate { get; set; }
    public string? NoteRaw { get; set; }
}
