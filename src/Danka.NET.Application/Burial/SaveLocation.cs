using Zendiator;
using Danka.NET.Application.Ledger;
namespace Danka.NET.Application.Burial;
public sealed record SaveLocation(Guid OperationId, Guid LocationId, long ExpectedRevision, LocationInput Input, string? Reason = null) : ICommand<LedgerSaveResult>
{
    public override string ToString() => nameof(SaveLocation);
}
