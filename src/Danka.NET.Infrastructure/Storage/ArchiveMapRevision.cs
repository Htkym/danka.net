namespace Danka.NET.Infrastructure.Storage;

internal sealed record ArchiveMapRevision(Guid Id, Guid MapDocumentId, int Version, string Status);
