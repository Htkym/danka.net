using Zendiator;

namespace Danka.NET.Application.Ledger;

public sealed record SetPersonDeleted(Guid OperationId, Guid PersonId, long ExpectedRevision, bool Deleted, string Reason) : ICommand<LedgerSaveResult>
{
    public override string ToString() => nameof(SetPersonDeleted);
}
