namespace Danka.NET.Application.Ledger;

public sealed record SetHouseholdDeleted(Guid OperationId, Guid HouseholdId, long ExpectedRevision, bool Deleted, string Reason)
{
    public override string ToString() => nameof(SetHouseholdDeleted);
}
