using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Records;
namespace Danka.NET.Application.Burial;
public sealed record BurialSpaceInput(Guid BurialSiteId, Guid NumberingScopeNodeId, string CodeRaw, BurialSpaceKind Kind,
    UsageStatus UsageStatus = UsageStatus.Unknown, VerificationStatus CheckStatus = VerificationStatus.Unverified,
    string? CheckReasonRaw = null, RestrictionStatus RestrictionStatus = RestrictionStatus.Unknown, string? RestrictionNoteRaw = null, string? NoteRaw = null)
{
    public override string ToString() => nameof(BurialSpaceInput);
}
