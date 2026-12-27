using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Records;
using Danka.NET.Application.Ledger;
using Zendiator;

namespace Danka.NET.Application.Burial;

public sealed record BurialPlacement(Guid SpaceId, long ExpectedRevision, HistoricalDate? Date, string? NoteRaw = null)
{
    public override string ToString() => nameof(BurialPlacement);
}

public sealed record TransferInterment(Guid OperationId, Guid RecordId, Guid PredecessorId, long ExpectedRevision,
    EntryKind Action, BurialPlacement Destination, string Reason) : ICommand<LedgerSaveResult>
{
    public override string ToString() => nameof(TransferInterment);
}

[Handler]
public sealed class TransferIntermentHandler(BurialService service) : ICommandHandler<TransferInterment, LedgerSaveResult>
{
    public ValueTask<LedgerSaveResult> HandleAsync(TransferInterment request, CancellationToken cancellationToken) =>
        service.TransferIntermentAsync(request, cancellationToken);
}
