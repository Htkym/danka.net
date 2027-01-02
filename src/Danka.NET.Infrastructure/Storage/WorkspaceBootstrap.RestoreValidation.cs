using System.Security.Cryptography;
using Danka.NET.Application.Storage;
using Danka.NET.Application.Tables;
using Danka.NET.Domain.Genealogy;
using Danka.NET.Domain.Maps;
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
        await ValidateArchiveRelationsAsync(db, database.SchemaVersion, token).ConfigureAwait(false);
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

    private static async Task ValidateGeometryAsync(DankaDbContext db, CancellationToken token)
    {
        var shapes = from shape in db.Set<MapShape>().AsNoTracking()
                     join map in db.Set<MapRevision>() on shape.MapRevisionId equals map.Id
                     where shape.ShapeKind == ShapeKind.Polygon || shape.RotationDegrees != 0
                     select new { shape, map.CanvasWidth, map.CanvasHeight, map.SchemaVersion };
        await foreach (var row in shapes.AsAsyncEnumerable().WithCancellation(token).ConfigureAwait(false))
        {
            var shape = row.shape;
            var bounds = new MapRectangle(shape.X, shape.Y, shape.Width, shape.Height);
            if (row.SchemaVersion == "1" || !bounds.Fits(row.CanvasWidth, row.CanvasHeight, shape.RotationDegrees, shape.Polygon))
                throw new InvalidDataException("Invalid map outline.");
        }
        var invalid = from marker in db.Set<MapFacility>()
                      join map in db.Set<MapRevision>() on marker.MapRevisionId equals map.Id
                      where map.SchemaVersion == "1" || marker.X > map.CanvasWidth || marker.Y > map.CanvasHeight
                      select marker;
        if (await invalid.AnyAsync(token).ConfigureAwait(false) ||
            await db.Set<MapFacility>().GroupBy(marker => marker.MapRevisionId).AnyAsync(group => group.Count() > 1000, token).ConfigureAwait(false))
            throw new InvalidDataException("Invalid map facilities.");
    }

    private static async Task ValidateArchiveRelationsAsync(DankaDbContext db, int version, CancellationToken token)
    {
        var connection = db.Database.GetDbConnection();
        // These are compiled predicates over the trusted schema, never SQL supplied by the archive.
        List<string> checks =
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
        if (version >= 5)
        {
            checks.Add("SELECT 1 FROM MapShape s JOIN MapRevision r ON r.Id=s.MapRevisionId JOIN MapDocument d ON d.Id=r.MapDocumentId JOIN LocationNode n ON n.Id=s.LocationNodeId WHERE n.BurialSiteId<>d.BurialSiteId LIMIT 1");
            checks.Add("SELECT 1 FROM MemorialTabletRecord t JOIN BurialSpace b ON b.Id=t.BurialSpaceId WHERE t.IsDeleted=0 AND (b.IsDeleted=1 OR b.Kind<>'MemorialTabletSlot') LIMIT 1");
            checks.Add("SELECT 1 FROM MemorialTabletRecord WHERE IsDeleted=0 GROUP BY BurialSpaceId HAVING COUNT(*)>1 LIMIT 1");
            await foreach (var json in db.Set<TableExportTemplate>().Select(row => row.DefinitionJson).AsAsyncEnumerable().WithCancellation(token).ConfigureAwait(false))
                TableTemplates.Parse(json);
        }
        foreach (var sql in checks)
        {
            using var command = connection.CreateCommand(); command.CommandText = sql;
            if (await command.ExecuteScalarAsync(token).ConfigureAwait(false) is not null) throw new InvalidDataException("Restored relationship mismatch.");
        }
        if (version >= 3) await ValidateGeometryAsync(db, token).ConfigureAwait(false);
        if (version >= 4)
        {
            var links = await new SqliteGenealogyRepository(db).ConnectionsAsync(token).ConfigureAwait(false);
            if (FamilyTreeGraph.Validate(links) is not null || await db.Set<KinshipLink>().AnyAsync(link => !link.IsDeleted &&
                db.Set<Person>().Any(person => person.IsDeleted && (person.Id == link.FirstPersonId || person.Id == link.SecondPersonId)), token).ConfigureAwait(false))
                throw new InvalidDataException("Invalid family relationships.");
        }
    }
}
