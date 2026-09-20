using Zendiator;
using Danka.NET.Application.Ledger;
namespace Danka.NET.Application.Burial;
public sealed record RecordBurialRight(Guid OperationId, Guid RecordId, BurialRightInput Input, Guid? CorrectsRecordId = null, long ExpectedCorrectedRevision = 0, string? Reason = null) : ICommand<LedgerSaveResult>
{
    public override string ToString() => nameof(RecordBurialRight);
}
