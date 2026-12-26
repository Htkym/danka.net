namespace Danka.NET.Domain.Records;

public enum CsvImportKind { Household, Person, Deceased, BurialSpace }

public interface ICsvImportedRecord
{
    Guid? ImportBatchId { get; set; }
}

public sealed class CsvImportBatch : Entity
{
    public CsvImportKind Kind { get; set; }
    public Guid ApprovedByUserId { get; set; }
    public string EncodingName { get; set; } = "";
    public int RowCount { get; set; }
    public int RecordCount { get; set; }
    public DateTimeOffset? CancelledAtUtc { get; set; }
    public Guid? CancelledByUserId { get; set; }
    public string? CancelReason { get; set; }
}
