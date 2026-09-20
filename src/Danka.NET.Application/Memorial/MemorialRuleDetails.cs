using Danka.NET.Domain.Memorial;

namespace Danka.NET.Application.Memorial;

public sealed record MemorialRuleDetails(Guid Id, long Revision, string RuleSetCode, string NameRaw, MemorialRuleSnapshot Snapshot, string? ConfirmationNoteRaw)
{
    public override string ToString() => nameof(MemorialRuleDetails);
}
