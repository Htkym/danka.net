using Danka.NET.Domain.Dates;

namespace Danka.NET.Domain.Records;

public sealed class IntermentRecord : Entity
{
    public Guid DeceasedRecordId { get; set; }
    public Guid BurialSpaceId { get; set; }
    public IntermentKind IntermentKind { get; set; }
    public Guid? PredecessorId { get; set; }
    public HistoricalDate? EndedOn { get; set; }
    public EntryKind EntryKind { get; set; }
    public HistoricalDate? IntermentDate { get; set; }
    public CurrentRecordStatus Status { get; set; }
    public Guid? CorrectsRecordId { get; set; }
    public string? CorrectionReason { get; set; }
    public string? NoteRaw { get; set; }
}
