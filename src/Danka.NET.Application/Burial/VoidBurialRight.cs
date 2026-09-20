using Zendiator;
using Danka.NET.Application.Ledger;
namespace Danka.NET.Application.Burial;
public sealed record VoidBurialRight(Guid OperationId, Guid RecordId, long ExpectedRevision, string Reason) : ICommand<LedgerSaveResult>
{
    public override string ToString() => nameof(VoidBurialRight);
}
