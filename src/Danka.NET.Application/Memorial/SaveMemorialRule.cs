using Danka.NET.Domain.Memorial;
using Danka.NET.Application.Ledger;
using Zendiator;

namespace Danka.NET.Application.Memorial;

public sealed record SaveMemorialRule(Guid OperationId, Guid RuleSetId, long ExpectedRevision, string RuleSetCode, int Version,
    string NameRaw, int EffectiveFromTargetYear, int? EffectiveToTargetYear, LeapDayPolicy LeapDayPolicy,
    IReadOnlyList<MemorialRuleItemSnapshot> Items, string? Reason = null) : ICommand<LedgerSaveResult>
{
    public override string ToString() => nameof(SaveMemorialRule);
}
