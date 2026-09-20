using Danka.NET.Domain.Records;
namespace Danka.NET.Application.Burial;
public sealed record IntermentDetails(Guid Id, long Revision, IntermentInput Input, EntryKind EntryKind, CurrentRecordStatus Status, Guid? CorrectsRecordId, string? CorrectionReason)
{
    public override string ToString() => nameof(IntermentDetails);
}
