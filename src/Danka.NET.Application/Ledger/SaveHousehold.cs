namespace Danka.NET.Application.Ledger;

public sealed record SaveHousehold(Guid OperationId, Guid HouseholdId, long ExpectedRevision, HouseholdInput Input, string? Reason = null)
{
    public override string ToString() => nameof(SaveHousehold);
}
