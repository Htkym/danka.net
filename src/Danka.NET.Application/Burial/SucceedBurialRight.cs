using Danka.NET.Application.Ledger;
using Zendiator;

namespace Danka.NET.Application.Burial;

public sealed record SucceedBurialRight(Guid OperationId, Guid RecordId, Guid PredecessorId, long ExpectedRevision,
    BurialRightInput Successor, string Reason) : ICommand<LedgerSaveResult>
{
    public override string ToString() => nameof(SucceedBurialRight);
}

[Handler]
public sealed class SucceedBurialRightHandler(BurialService service) : ICommandHandler<SucceedBurialRight, LedgerSaveResult>
{
    public ValueTask<LedgerSaveResult> HandleAsync(SucceedBurialRight request, CancellationToken cancellationToken) =>
        service.SucceedRightAsync(request, cancellationToken);
}
