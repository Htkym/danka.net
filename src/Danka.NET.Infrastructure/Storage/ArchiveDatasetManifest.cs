using Danka.NET.Infrastructure.Protection;

namespace Danka.NET.Infrastructure.Storage;

internal sealed record ArchiveDatasetManifest(int FormatVersion, ArchiveKind Kind, Guid ArchiveId, Guid DatasetId, DateTimeOffset CreatedAtUtc,
    string ApplicationVersion, int DatabaseSchemaVersion, string MapSchemaVersion, string DatabaseProfile, long SnapshotContentSequence,
    long SnapshotAuditSequence, IReadOnlyList<ArchiveTableCount> Entities, IReadOnlyList<ArchiveMapRevision> RetainedRevisions,
    IReadOnlyDictionary<string, int> TemplateVersions, IReadOnlyList<ArchiveFileReference> Files, IReadOnlyList<string> OmittedSecrets,
    string CompletenessStatus);
