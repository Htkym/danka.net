using Danka.NET.Domain.Dates;
namespace Danka.NET.Application.Burial;
public sealed record IntermentInput(Guid DeceasedRecordId, Guid BurialSpaceId, HistoricalDate? IntermentDate = null, string? NoteRaw = null)
{
    public override string ToString() => nameof(IntermentInput);
}
