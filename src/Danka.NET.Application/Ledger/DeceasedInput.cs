using Danka.NET.Domain.Dates;

namespace Danka.NET.Application.Ledger;

public sealed record DeceasedInput(Guid PersonId, string SecularNameRaw, HistoricalDate DeathDate, string? SecularReadingRaw = null,
    string? RecordedAgeLabel = null, string? RecordedAgeText = null, string? NoteRaw = null, string? DharmaNameRaw = null, string? DharmaReadingRaw = null)
{
    public override string ToString() => nameof(DeceasedInput);
}
