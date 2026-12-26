using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Records;
namespace Danka.NET.Application.Burial;
public sealed record BurialRightDetails(Guid Id, long Revision, BurialRightInput Input, EntryKind EntryKind, CurrentRecordStatus Status, Guid? CorrectsRecordId, string? CorrectionReason,
    Guid? PredecessorId = null, HistoricalDate? EndedOn = null)
{
    public override string ToString() => nameof(BurialRightDetails);
}
