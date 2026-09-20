using Zendiator;
using Danka.NET.Application.Ledger;
namespace Danka.NET.Application.Burial;
public sealed record RecordInterment(Guid OperationId, Guid RecordId, IntermentInput Input, Guid? CorrectsRecordId = null, long ExpectedCorrectedRevision = 0, string? Reason = null) : ICommand<LedgerSaveResult>
{
    public override string ToString() => nameof(RecordInterment);
}
