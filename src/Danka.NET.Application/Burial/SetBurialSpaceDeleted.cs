using Zendiator;
using Danka.NET.Application.Ledger;
namespace Danka.NET.Application.Burial;
public sealed record SetBurialSpaceDeleted(Guid OperationId, Guid SpaceId, long ExpectedRevision, bool Deleted, string Reason) : ICommand<LedgerSaveResult>
{
    public override string ToString() => nameof(SetBurialSpaceDeleted);
}
