using Danka.NET.Domain.Dates;

namespace Danka.NET.Domain.Records;

public sealed class DeceasedRecord : SoftDeletableEntity, ICsvImportedRecord
{
    public Guid? ImportBatchId { get; set; }
    public Guid PersonId { get; set; }
    public string SecularNameRaw { get; set; } = "";
    public string? SecularReadingRaw { get; set; }
    public string SecularSearchKey { get; set; } = "";
    public HistoricalDate DeathDate { get; set; } = new();
    public string? RecordedAgeLabel { get; set; }
    public string? RecordedAgeText { get; set; }
    public string? NoteRaw { get; set; }
}
