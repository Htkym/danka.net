namespace Danka.NET.Application.Maps;
public sealed record MapSaveResult(Guid DocumentId, long DocumentRevision, Guid RevisionId, long Revision, long ContentChangeSequence);
