namespace Danka.NET.Infrastructure.Storage;

internal sealed record ArchiveFileReference(string Path, string Purpose, Guid? AssetId, long Length, string Sha256);
