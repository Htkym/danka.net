namespace Danka.NET.Infrastructure.Storage;

internal sealed record GenerationManifest(int FormatVersion, Guid DatasetId, Guid KeyId, Guid GenerationId, int SchemaVersion, string DatabaseProfile);
