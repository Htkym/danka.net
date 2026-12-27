using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Records;
namespace Danka.NET.Application.Burial;
public sealed record IntermentDetails(Guid Id, long Revision, IntermentInput Input, EntryKind EntryKind, CurrentRecordStatus Status, Guid? CorrectsRecordId, string? CorrectionReason,
    Guid? PredecessorId = null, HistoricalDate? EndedOn = null, IntermentKind IntermentKind = IntermentKind.Main)
{
    public override string ToString() => nameof(IntermentDetails);
}
