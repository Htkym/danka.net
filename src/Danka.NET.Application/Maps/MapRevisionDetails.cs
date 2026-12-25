using Danka.NET.Domain.Records;
namespace Danka.NET.Application.Maps;
public sealed record MapRevisionDetails(Guid Id, long Revision, Guid MapDocumentId, int Version, Guid? BaseRevisionId,
    MapRevisionStatus Status, MapDraftInput Content, string ContentDigest, long? ActiveApprovalRevision = null);
