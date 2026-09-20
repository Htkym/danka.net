using Zendiator;
namespace Danka.NET.Application.Maps;
public sealed record SaveMapDraft(Guid OperationId, Guid DocumentId, long ExpectedDocumentRevision, Guid RevisionId, long ExpectedRevision,
    Guid BurialSiteId, string InternalNameRaw, MapDraftInput Content, Guid? BaseRevisionId = null, string? Reason = null) : ICommand<MapSaveResult>
{
    public override string ToString() => nameof(SaveMapDraft);
}
