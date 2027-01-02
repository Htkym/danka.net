using Danka.NET.Application.Ledger;
using Zendiator;

namespace Danka.NET.Application.Burial;

public sealed record MemorialTabletInput(Guid BurialSpaceId, Guid? HouseholdId = null, Guid? DeceasedRecordId = null,
    string? InscriptionRaw = null, string? NoteRaw = null)
{
    public override string ToString() => nameof(MemorialTabletInput);
}

public sealed record MemorialTabletDetails(Guid Id, long Revision, MemorialTabletInput Input)
{
    public override string ToString() => nameof(MemorialTabletDetails);
}

public sealed record SaveMemorialTablet(Guid OperationId, Guid TabletId, long ExpectedRevision, MemorialTabletInput Input) : ICommand<LedgerSaveResult>
{
    public override string ToString() => nameof(SaveMemorialTablet);
}

public sealed record SwapMemorialTablets(Guid OperationId, Guid FirstSpaceId, long FirstRevision,
    Guid SecondSpaceId, long SecondRevision) : ICommand<LedgerSaveResult>
{
    public override string ToString() => nameof(SwapMemorialTablets);
}

public sealed record RemoveMemorialTablet(Guid OperationId, Guid TabletId, long ExpectedRevision) : ICommand<LedgerSaveResult>
{
    public override string ToString() => nameof(RemoveMemorialTablet);
}

[Handler]
public sealed class SaveMemorialTabletHandler(BurialService service) : ICommandHandler<SaveMemorialTablet, LedgerSaveResult>
{
    public ValueTask<LedgerSaveResult> HandleAsync(SaveMemorialTablet request, CancellationToken cancellationToken) =>
        service.SaveTabletAsync(request, cancellationToken);
}

[Handler]
public sealed class SwapMemorialTabletsHandler(BurialService service) : ICommandHandler<SwapMemorialTablets, LedgerSaveResult>
{
    public ValueTask<LedgerSaveResult> HandleAsync(SwapMemorialTablets request, CancellationToken cancellationToken) =>
        service.SwapTabletsAsync(request, cancellationToken);
}

[Handler]
public sealed class RemoveMemorialTabletHandler(BurialService service) : ICommandHandler<RemoveMemorialTablet, LedgerSaveResult>
{
    public ValueTask<LedgerSaveResult> HandleAsync(RemoveMemorialTablet request, CancellationToken cancellationToken) =>
        service.RemoveTabletAsync(request, cancellationToken);
}
