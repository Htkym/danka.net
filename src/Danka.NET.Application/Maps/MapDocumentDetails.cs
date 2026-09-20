namespace Danka.NET.Application.Maps;
public sealed record MapDocumentDetails(Guid Id, long Revision, Guid BurialSiteId, string InternalNameRaw, Guid? PublishedRevisionId,
    IReadOnlyList<MapRevisionSummary> Versions);
