using Zendiator;

namespace Danka.NET.Application.Ledger;

public sealed record SaveHousehold(Guid OperationId, Guid HouseholdId, long ExpectedRevision, HouseholdInput Input, string? Reason = null) : ICommand<HouseholdSaveResult>
{
    public override string ToString() => nameof(SaveHousehold);
}
