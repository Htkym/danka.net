using Zendiator;
using Danka.NET.Application.Ledger;
namespace Danka.NET.Application.Burial;
public sealed record SaveBurialSpace(Guid OperationId, Guid SpaceId, long ExpectedRevision, BurialSpaceInput Input, string? Reason = null) : ICommand<LedgerSaveResult>
{
    public override string ToString() => nameof(SaveBurialSpace);
}
