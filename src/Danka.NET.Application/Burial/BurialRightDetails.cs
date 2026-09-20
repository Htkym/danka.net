using Danka.NET.Domain.Records;
namespace Danka.NET.Application.Burial;
public sealed record BurialRightDetails(Guid Id, long Revision, BurialRightInput Input, EntryKind EntryKind, CurrentRecordStatus Status, Guid? CorrectsRecordId, string? CorrectionReason)
{
    public override string ToString() => nameof(BurialRightDetails);
}
