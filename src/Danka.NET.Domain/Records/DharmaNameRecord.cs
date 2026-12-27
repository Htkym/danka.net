using Danka.NET.Domain.Dates;

namespace Danka.NET.Domain.Records;

public enum DharmaNameKind { Unspecified, Living, Jugo, Gyakushu, Posthumous }

public sealed class DharmaNameRecord : Entity, ICsvImportedRecord
{
    public Guid? ImportBatchId { get; set; }
    public Guid PersonId { get; set; }
    public DharmaNameKind Kind { get; set; }
    public HistoricalDate? GrantedOn { get; set; }
    public string? NoteRaw { get; set; }
    public string? ChangeReasonRaw { get; set; }
    public string NameRaw { get; set; } = "";
    public string? ReadingRaw { get; set; }
    public string SearchKey { get; set; } = "";
    public CurrentRecordStatus Status { get; set; }
    public Guid? CorrectionOfId { get; set; }
}
