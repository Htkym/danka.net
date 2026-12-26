using Danka.NET.Domain.Dates;

namespace Danka.NET.Domain.Records;

public sealed class BurialRight : Entity, ICsvImportedRecord
{
    public Guid? ImportBatchId { get; set; }
    public Guid BurialSpaceId { get; set; }
    public Guid? HouseholdId { get; set; }
    public Guid? HolderPersonId { get; set; }
    public Guid? ContactPersonId { get; set; }
    public string? ContactNoteRaw { get; set; }
    public Guid? PredecessorId { get; set; }
    public HistoricalDate? EndedOn { get; set; }
    public EntryKind EntryKind { get; set; }
    public HistoricalDate? KnownSince { get; set; }
    public CurrentRecordStatus Status { get; set; }
    public Guid? CorrectsRecordId { get; set; }
    public string? CorrectionReason { get; set; }
}
