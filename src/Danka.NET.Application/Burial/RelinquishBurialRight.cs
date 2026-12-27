using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Records;
using Danka.NET.Application.Ledger;
using Zendiator;

namespace Danka.NET.Application.Burial;

public sealed record RelinquishBurialRight(Guid OperationId, Guid RecordId, Guid PredecessorId, long ExpectedRevision,
    long ExpectedSpaceRevision, HistoricalDate Date, UsageStatus NewUsage, string Reason) : ICommand<LedgerSaveResult>
{
    public override string ToString() => nameof(RelinquishBurialRight);
}

[Handler]
public sealed class RelinquishBurialRightHandler(BurialService service) : ICommandHandler<RelinquishBurialRight, LedgerSaveResult>
{
    public ValueTask<LedgerSaveResult> HandleAsync(RelinquishBurialRight request, CancellationToken cancellationToken) =>
        service.RelinquishRightAsync(request, cancellationToken);
}
