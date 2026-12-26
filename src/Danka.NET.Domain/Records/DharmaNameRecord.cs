namespace Danka.NET.Domain.Records;

public sealed class DharmaNameRecord : Entity, ICsvImportedRecord
{
    public Guid? ImportBatchId { get; set; }
    public Guid PersonId { get; set; }
    public string NameRaw { get; set; } = "";
    public string? ReadingRaw { get; set; }
    public string SearchKey { get; set; } = "";
    public CurrentRecordStatus Status { get; set; }
    public Guid? CorrectionOfId { get; set; }
}
