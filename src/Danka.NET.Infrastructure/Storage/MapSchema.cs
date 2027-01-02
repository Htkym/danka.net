using System.Text.Json;
using System.Text.Json.Serialization;
using Danka.NET.Domain.Maps;
using Danka.NET.Domain.Records;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Storage;

internal static class MapSchema
{
    private static readonly JsonSerializerOptions Vertices = new()
    {
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false
    };

    internal static void Configure(ModelBuilder model, int version)
    {
        var documents = DatasetSchema.Row<MapDocument>(model);
        documents.HasOne<BurialSite>().WithMany().HasForeignKey(value => value.BurialSiteId);
        documents.HasOne<MapRevision>().WithMany().HasForeignKey(value => value.PublishedRevisionId);
        DatasetSchema.Check(documents, "Name", "length(trim(InternalNameRaw)) > 0");
        var revisions = DatasetSchema.Row<MapRevision>(model);
        revisions.HasOne<MapDocument>().WithMany().HasForeignKey(value => value.MapDocumentId);
        revisions.HasOne<MapRevision>().WithMany().HasForeignKey(value => value.BaseRevisionId);
        revisions.HasOne<AssetDescriptor>().WithMany().HasForeignKey(value => value.InternalBackgroundAssetId);
        revisions.HasOne<AssetDescriptor>().WithMany().HasForeignKey(value => value.VisitorBackgroundAssetId);
        revisions.HasOne<VisitorBackgroundApproval>().WithMany().HasForeignKey(value => value.VisitorBackgroundApprovalId);
        revisions.HasOne<AppUser>().WithMany().HasForeignKey(value => value.PublishedByUserId);
        revisions.HasIndex(value => new { value.MapDocumentId, value.Version }).IsUnique();
        revisions.HasIndex(value => new { value.MapDocumentId, value.Status }).IsUnique().HasFilter("Status IN ('Draft', 'Published')");
        DatasetSchema.Check(revisions, "Version", version switch
        {
            < 3 => "Version >= 1 AND SchemaVersion = '1'",
            < 5 => "Version >= 1 AND SchemaVersion IN ('1','2')",
            _ => "Version >= 1 AND SchemaVersion IN ('1','2','3')"
        });
        DatasetSchema.Check(revisions, "Canvas", "CanvasWidth > 0 AND CanvasWidth <= 1.7976931348623157e308 AND CanvasHeight > 0 AND CanvasHeight <= 1.7976931348623157e308");
        DatasetSchema.Check(revisions, "BackgroundTransform", "InternalBackgroundScale > 0 AND InternalBackgroundScale <= 1.7976931348623157e308 AND VisitorBackgroundScale > 0 AND VisitorBackgroundScale <= 1.7976931348623157e308 AND abs(InternalBackgroundOffsetX) <= 1.7976931348623157e308 AND abs(InternalBackgroundOffsetY) <= 1.7976931348623157e308 AND abs(VisitorBackgroundOffsetX) <= 1.7976931348623157e308 AND abs(VisitorBackgroundOffsetY) <= 1.7976931348623157e308");
        DatasetSchema.Check(revisions, "Published", "Status = 'Draft' OR (PublishedByUserId IS NOT NULL AND PublishedAtUtc IS NOT NULL AND length(ContentDigest) = 64)");

        var shapes = model.Entity<MapShape>();
        shapes.ToTable(nameof(MapShape));
        shapes.HasKey(value => new { value.MapRevisionId, value.ShapeId });
        shapes.HasOne<MapRevision>().WithMany().HasForeignKey(value => value.MapRevisionId);
        shapes.HasOne<BurialSpace>().WithMany().HasForeignKey(value => value.BurialSpaceId);
        shapes.HasOne<MapVerificationRecord>().WithMany().HasForeignKey(value => value.VerificationRecordId);
        shapes.HasIndex(value => new { value.MapRevisionId, value.BurialSpaceId }).IsUnique().HasFilter("BurialSpaceId IS NOT NULL");
        if (version < 5)
        {
            shapes.Ignore(value => value.Role);
            shapes.Ignore(value => value.LocationNodeId);
            shapes.Ignore(value => value.LabelRaw);
            shapes.Ignore(value => value.IsLocked);
            shapes.Ignore(value => value.StylePreset);
        }
        else
        {
            shapes.Property(value => value.Role).HasDefaultValue(MapShapeRole.Slot).HasSentinel(MapShapeRole.Slot);
            shapes.HasOne<LocationNode>().WithMany().HasForeignKey(value => value.LocationNodeId).OnDelete(DeleteBehavior.SetNull);
            shapes.Property(value => value.IsLocked).HasDefaultValue(false);
            shapes.Property(value => value.StylePreset).HasDefaultValue(MapShapeStyle.Default);
            DatasetSchema.Check(shapes, "Locked", "IsLocked IN (0, 1)");
            DatasetSchema.Check(shapes, "Label", "length(LabelRaw) <= 256");
        }
        const string bounds = "X >= 0 AND X <= 1.7976931348623157e308 AND Y >= 0 AND Y <= 1.7976931348623157e308 AND Width > 0 AND Width <= 1.7976931348623157e308 AND Height > 0 AND Height <= 1.7976931348623157e308";
        if (version < 3)
        {
            model.Ignore<MapFacility>();
            model.Ignore<MapPolygon>();
            revisions.Ignore(value => value.Facilities);
            shapes.Ignore(value => value.Polygon);
            DatasetSchema.Check(shapes, "Rectangle", bounds + " AND RotationDegrees = 0");
        }
        else
        {
            shapes.Property(value => value.Polygon).HasColumnName("VerticesJson").HasConversion(
                polygon => JsonSerializer.Serialize(polygon!.Vertices, Vertices),
                text => new MapPolygon(JsonSerializer.Deserialize<MapPoint[]>(text, Vertices)!));
            DatasetSchema.Check(shapes, "Geometry", bounds + " AND RotationDegrees >= 0 AND RotationDegrees < 360 AND " +
                "((ShapeKind = 'Rectangle' AND VerticesJson IS NULL) OR (ShapeKind = 'Polygon' AND VerticesJson IS NOT NULL AND " +
                $"length(VerticesJson) <= 8192 AND json_valid(VerticesJson) AND json_array_length(VerticesJson) BETWEEN 3 AND {MapPolygon.MaxVertices}))");
            var facilities = model.Entity<MapFacility>();
            facilities.ToTable(nameof(MapFacility));
            if (version < 5) facilities.Ignore(value => value.LabelRaw);
            else DatasetSchema.Check(facilities, "Label", "length(LabelRaw) <= 256");
            facilities.HasKey(value => new { value.MapRevisionId, value.MarkerId });
            facilities.HasOne<MapRevision>().WithMany(revision => revision.Facilities).HasForeignKey(value => value.MapRevisionId);
            DatasetSchema.Check(facilities, "Position", "X >= 0 AND X <= 1.7976931348623157e308 AND Y >= 0 AND Y <= 1.7976931348623157e308");
        }
        var verification = DatasetSchema.Row<MapVerificationRecord>(model);
        verification.HasOne<MapDocument>().WithMany().HasForeignKey(value => value.MapDocumentId);
        if (version == 1) verification.HasOne<MapShape>().WithMany().HasForeignKey(value => new { value.SourceRevisionId, value.ShapeId });
        else verification.HasOne<MapRevision>().WithMany().HasForeignKey(value => value.SourceRevisionId);
        // A verification is immutable historical evidence. Deleting a draft shape must retain it.
        verification.HasOne<BurialSpace>().WithMany().HasForeignKey(value => value.BurialSpaceId);
        verification.HasOne<AppUser>().WithMany().HasForeignKey(value => value.CheckedByUserId);
        DatasetSchema.Check(verification, "Result", "Result IN ('Confirmed', 'NeedsReview') AND length(ContentDigest) = 64");

        var assets = DatasetSchema.Row<AssetDescriptor>(model);
        assets.HasOne<AssetDescriptor>().WithMany().HasForeignKey(value => value.DerivativeOfAssetId);
        assets.HasIndex(value => value.StorageObjectId).IsUnique();
        DatasetSchema.Check(assets, "Lengths", "PlaintextLength >= 0 AND StoredLength > 0 AND length(PlaintextSha256) = 64 AND length(CiphertextSha256) = 64 AND (WidthPx IS NULL OR WidthPx > 0) AND (HeightPx IS NULL OR HeightPx > 0)");
        var approvals = DatasetSchema.Row<VisitorBackgroundApproval>(model);
        approvals.HasOne<MapDocument>().WithMany().HasForeignKey(value => value.MapDocumentId);
        approvals.HasOne<AssetDescriptor>().WithMany().HasForeignKey(value => value.AssetId);
        approvals.HasOne<AppUser>().WithMany().HasForeignKey(value => value.ApprovedByUserId);
        DatasetSchema.Check(approvals, "Digest", "length(PlaintextSha256) = 64 AND length(PlacementDigest) = 64");
    }
}
