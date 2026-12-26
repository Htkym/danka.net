using System.Security.Cryptography;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Records;
using Danka.NET.Infrastructure.Protection;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Storage;

public sealed partial class WorkspaceBootstrap
{
    private static async Task ValidateRestoredGenerationAsync(EncryptedDatasetDatabase database, string generation, DatasetKeys keys, ArchiveHeader header,
        ArchiveDatasetManifest manifest, CancellationToken token)
    {
        await using var db = database.OpenContext();
        DatasetSchemaValidator.Validate(db, database.SchemaVersion);
        var protection = await db.Set<ProtectionSettings>().AsNoTracking().SingleAsync(token).ConfigureAwait(false);
        if (header.Kind == ArchiveKind.Backup && protection.RecoveryKeyId != header.KeyId) throw InvalidWorkspace();
        await ValidateDatabaseAsync(database, protection.RecoveryKeyId, token).ConfigureAwait(false);
        var connection = (SqliteConnection)db.Database.GetDbConnection();
        await PortableTableCodec.ValidateLogicalRowsAsync(connection, token, database.SchemaVersion).ConfigureAwait(false);
        var inventory = await PortableTableCodec.InspectAsync(connection, token, database.SchemaVersion).ConfigureAwait(false);
        foreach (var table in inventory)
        {
            var expected = manifest.Entities.Single(row => row.Table == table.Table);
            if (table.Rows != expected.Rows || table.DeletedRows != expected.DeletedRows ||
                !table.States.OrderBy(pair => pair.Key, StringComparer.Ordinal).SequenceEqual(expected.States.OrderBy(pair => pair.Key, StringComparer.Ordinal)))
                throw new InvalidDataException("Restored table inventory mismatch.");
        }
        var metadata = await db.Set<DatasetMetadata>().AsNoTracking().SingleAsync(token).ConfigureAwait(false);
        if (metadata.DatasetId != header.DatasetId || metadata.ContentChangeSequence != manifest.SnapshotContentSequence ||
            (await db.Set<AuditEvent>().MaxAsync(row => (long?)row.Sequence, token).ConfigureAwait(false) ?? 0) != manifest.SnapshotAuditSequence)
            throw new InvalidDataException("Restored sequence mismatch.");
        var revisions = await db.Set<MapRevision>().AsNoTracking().Select(row => new ArchiveMapRevision(row.Id, row.MapDocumentId, row.Version, row.Status.ToString())).ToArrayAsync(token).ConfigureAwait(false);
        if (!revisions.OrderBy(row => row.Id).SequenceEqual(manifest.RetainedRevisions.OrderBy(row => row.Id))) throw new InvalidDataException("Restored map history mismatch.");
        var templates = await db.Set<GuideTemplateSettings>().AsNoTracking().ToDictionaryAsync(row => row.TemplateId, row => row.TemplateVersion, token).ConfigureAwait(false);
        if (!templates.OrderBy(pair => pair.Key, StringComparer.Ordinal).SequenceEqual(manifest.TemplateVersions.OrderBy(pair => pair.Key, StringComparer.Ordinal)))
            throw new InvalidDataException("Restored template version mismatch.");
        await ValidateArchiveRelationsAsync(connection, token).ConfigureAwait(false);
        var descriptors = await db.Set<AssetDescriptor>().AsNoTracking().ToArrayAsync(token).ConfigureAwait(false);
        var expectedAssets = manifest.Files.Where(file => file.AssetId is not null).ToDictionary(file => file.AssetId!.Value);
        if (descriptors.Length != expectedAssets.Count) throw new InvalidDataException("Restored asset inventory mismatch.");
        // The database's owner holds these keys until all validation and publication have finished.
        var store = new EncryptedAssetStore(Path.Combine(generation, "assets"), keys);
        foreach (var asset in descriptors)
        {
            if (!expectedAssets.TryGetValue(asset.Id, out var expected) || asset.StorageObjectId != asset.Id.ToString("N") + ".dasset" ||
                expected.Length != (header.Kind == ArchiveKind.Backup ? asset.StoredLength : asset.PlaintextLength) ||
                expected.Sha256 != (header.Kind == ArchiveKind.Backup ? asset.CiphertextSha256 : asset.PlaintextSha256))
                throw new InvalidDataException("Restored asset reference mismatch.");
            var bytes = await store.ReadAsync(new StoredAsset(asset.Id, asset.KeyId, asset.CryptoProfileId, asset.PlaintextLength,
                asset.StoredLength, asset.PlaintextSha256, asset.CiphertextSha256), token).ConfigureAwait(false);
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    private static async Task ValidateArchiveRelationsAsync(SqliteConnection connection, CancellationToken token)
    {
        // These are compiled predicates over the trusted schema, never SQL supplied by the archive.
        string[] checks =
        [
            "SELECT 1 FROM MapDocument d JOIN MapRevision r ON r.Id=d.PublishedRevisionId WHERE r.MapDocumentId<>d.Id OR r.Status<>'Published' LIMIT 1",
            "SELECT 1 FROM MapRevision r JOIN MapDocument d ON d.Id=r.MapDocumentId WHERE r.Status='Published' AND (d.PublishedRevisionId IS NULL OR d.PublishedRevisionId<>r.Id) LIMIT 1",
            "SELECT 1 FROM MapRevision r JOIN MapRevision b ON b.Id=r.BaseRevisionId WHERE b.MapDocumentId<>r.MapDocumentId OR b.Version>=r.Version OR b.Status='Draft' LIMIT 1",
            "SELECT 1 FROM MapShape s JOIN MapRevision r ON r.Id=s.MapRevisionId WHERE s.X+s.Width>r.CanvasWidth OR s.Y+s.Height>r.CanvasHeight LIMIT 1",
            "SELECT 1 FROM MapShape s JOIN MapRevision r ON r.Id=s.MapRevisionId JOIN MapDocument d ON d.Id=r.MapDocumentId JOIN BurialSpace b ON b.Id=s.BurialSpaceId WHERE b.BurialSiteId<>d.BurialSiteId LIMIT 1",
            "SELECT 1 FROM MapVerificationRecord v JOIN MapRevision r ON r.Id=v.SourceRevisionId WHERE v.MapDocumentId<>r.MapDocumentId LIMIT 1",
            "SELECT 1 FROM MapRevision r JOIN VisitorBackgroundApproval a ON a.Id=r.VisitorBackgroundApprovalId WHERE a.MapDocumentId<>r.MapDocumentId OR r.VisitorBackgroundAssetId IS NULL OR a.AssetId<>r.VisitorBackgroundAssetId LIMIT 1",
            "SELECT 1 FROM BurialSpace b JOIN LocationNode n ON n.Id=b.NumberingScopeNodeId WHERE b.BurialSiteId<>n.BurialSiteId LIMIT 1",
            "SELECT 1 FROM LocationNode n JOIN LocationNode p ON p.Id=n.ParentId WHERE n.BurialSiteId<>p.BurialSiteId LIMIT 1",
            "WITH RECURSIVE parents(start,id) AS (SELECT Id,ParentId FROM LocationNode WHERE ParentId IS NOT NULL UNION SELECT p.start,n.ParentId FROM parents p JOIN LocationNode n ON n.Id=p.id WHERE n.ParentId IS NOT NULL) SELECT 1 FROM parents WHERE start=id LIMIT 1"
        ];
        foreach (var sql in checks)
        {
            using var command = connection.CreateCommand(); command.CommandText = sql;
            if (await command.ExecuteScalarAsync(token).ConfigureAwait(false) is not null) throw new InvalidDataException("Restored relationship mismatch.");
        }
    }
}
