using Zendiator;

namespace Danka.NET.Application.Ledger;

public sealed record SetDeceasedDeleted(Guid OperationId, Guid DeceasedId, long ExpectedRevision, bool Deleted, string Reason) : ICommand<LedgerSaveResult>
{
    public override string ToString() => nameof(SetDeceasedDeleted);
}
