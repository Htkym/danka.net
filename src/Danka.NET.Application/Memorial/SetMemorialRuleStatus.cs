using Danka.NET.Domain.Memorial;
using Danka.NET.Application.Ledger;
using Zendiator;

namespace Danka.NET.Application.Memorial;

public sealed record SetMemorialRuleStatus(Guid OperationId, Guid RuleSetId, long ExpectedRevision, RuleSetStatus Status, string Reason) : ICommand<LedgerSaveResult>
{
    public override string ToString() => nameof(SetMemorialRuleStatus);
}
