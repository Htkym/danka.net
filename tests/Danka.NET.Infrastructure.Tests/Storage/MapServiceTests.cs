using Danka.NET.Application.Burial;
using Danka.NET.Application.Common;
using Danka.NET.Application.Maps;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Maps;
using Danka.NET.Domain.Records;
using Microsoft.EntityFrameworkCore;
using System.Security.Cryptography;
using System.Text.Json;

namespace Danka.NET.Infrastructure.Tests.Storage;

public sealed class MapServiceTests : IDisposable
{
    private readonly WorkspaceFixture fixture = new();
    private MapService Service => new(fixture.Transactions, fixture.Session, new UnusedAssetStore(), fixture.Clock);

    [Fact]
    public async Task ThreeHundredPlotsLinkByScopedCodeAndVerifyInOneRevision()
    {
        await fixture.SignInAsync();
        var burial = new BurialService(fixture.Transactions, fixture.Session, fixture.Clock);
        var site = Guid.NewGuid();
        await burial.SaveSiteAsync(new(Guid.NewGuid(), site, 0, new("架空墓地", BurialSiteKind.Cemetery)));
        var scope = Assert.Single(await burial.LocationsAsync(site)).Id;
        var series = new BurialSeries("東-A-", 1, 3, 300);
        var request = new RegisterBurialSpaces(Guid.NewGuid(), Guid.NewGuid(), site, scope, BurialSpaceKind.GravePlot, series,
            "全区画の所在を台帳と現地で確認", RestrictionStatus.None);
        var result = await burial.RegisterSpacesAsync(request);
        Assert.Equal(result, await burial.RegisterSpacesAsync(request));
        var duplicate = request with { OperationId = Guid.NewGuid(), FirstSpaceId = Guid.NewGuid(), Series = new("東-Ａ-", 300, 3, 50) };
        Assert.Equal("SPACE_CODE_EXISTS", (await Assert.ThrowsAsync<UseCaseException>(() => burial.RegisterSpacesAsync(duplicate).AsTask())).Code);
        var spaces = await burial.ListAsync(site, scope);
        Assert.Equal(300, spaces.Count);
        Assert.All(spaces, value => Assert.Equal(UsageStatus.Unknown, value.Input.UsageStatus));
        var ids = series.Resolve(spaces.Reverse().ToList(), site, scope);
        Assert.Equal(request.FirstSpaceId, ids[0]);
        Assert.Equal("東-A-300", spaces.Single(value => value.Id == ids[^1]).Input.CodeRaw);
        var history = new MapEditHistory(1600, 1200, []);
        history.AddGrid(15, 20, 4, ids);
        var revision = Guid.NewGuid();
        var saved = await Service.SaveDraftAsync(new(Guid.NewGuid(), Guid.NewGuid(), 0, revision, 0, site, "東区画", new(1600, 1200, history.Current)));
        var shapes = history.Current.Select(shape => shape.ShapeId).ToArray();
        var check = new VerifyMapShapes(Guid.NewGuid(), revision, saved.Revision, shapes, VerificationStatus.Confirmed);
        var missing = check with { OperationId = Guid.NewGuid(), ShapeIds = [shapes[0], Guid.NewGuid()] };
        await Assert.ThrowsAsync<UseCaseException>(() => Service.VerifyShapesAsync(missing).AsTask());
        var verified = await Service.VerifyShapesAsync(check);
        Assert.Equal(verified, await Service.VerifyShapesAsync(check));
        Assert.Equal(saved.Revision + 1, verified.Revision);
        Assert.Empty(await Service.DiagnosticsAsync(revision));
        await Service.PublishAsync(new(Guid.NewGuid(), revision, verified.Revision));
        var published = (await Service.RevisionAsync(revision))!;
        Assert.Equal(ids, published.Content.Shapes.Select(shape => shape.BurialSpaceId!.Value));
        Assert.All(published.Content.Shapes, shape => Assert.NotNull(shape.VerificationRecordId));
        using var db = fixture.Database.OpenContext();
        Assert.Equal(300, db.Set<MapVerificationRecord>().Count());
        var next = request with { OperationId = Guid.NewGuid(), FirstSpaceId = Guid.NewGuid(), Series = new("東-B-", 1, 2, 1), LocationEvidence = null };
        await burial.RegisterSpacesAsync(next);
        Assert.Equal(VerificationStatus.Unverified, Assert.Single(await burial.ListAsync(site, scope, "東-B-01")).Input.CheckStatus);
    }

    [Fact]
    public async Task MapRevisionsPreserveFacilitiesAndInvalidateEvidenceForChangedContoursOnly()
    {
        await fixture.SignInAsync();
        var (site, space) = await AddSiteAndSpaceAsync();
        var shape = new MapShapeDraft(Guid.NewGuid(), new(20, 20, 40, 30), space, null, 0, 15,
            new([new(0, 0), new(1, 0), new(1, 0.4), new(0.5, 0.4), new(0.5, 1), new(0, 1)]));
        var markers = Enum.GetValues<FacilityKind>().Select((kind, i) => new MapMarkerDraft(Guid.NewGuid(), kind, new(10 + i * 15, 80), $"目印{i}")).ToArray();
        var initial = new SaveMapDraft(Guid.NewGuid(), Guid.NewGuid(), 0, Guid.NewGuid(), 0, site, "架空図面", new(100, 100, [shape], Markers: markers));
        var saved = await Service.SaveDraftAsync(initial);
        Assert.Equal(saved, await Service.SaveDraftAsync(initial));
        var read = (await Service.RevisionAsync(initial.RevisionId))!;
        Assert.Equal(shape, read.Content.Shapes.Single());
        Assert.Equal(markers.OrderBy(value => value.Id), read.Content.Markers!);
        var verified = await Service.VerifyShapeAsync(new(Guid.NewGuid(), read.Id, read.Revision, shape.ShapeId,
            Danka.NET.Domain.Dates.VerificationStatus.Confirmed));
        var published = await Service.PublishAsync(new(Guid.NewGuid(), read.Id, verified.Revision));
        var source = (await Service.RevisionAsync(read.Id))!;
        var copy = initial with
        {
            OperationId = Guid.NewGuid(), RevisionId = Guid.NewGuid(), BaseRevisionId = read.Id,
            ExpectedDocumentRevision = published.DocumentRevision, Content = source.Content
        };
        var copied = await Service.SaveDraftAsync(copy);
        var moved = markers[0] with { Position = new(40, 90) };
        var edit = copy with
        {
            OperationId = Guid.NewGuid(), ExpectedRevision = copied.Revision, ExpectedDocumentRevision = copied.DocumentRevision,
            Content = source.Content with { Markers = [moved] }
        };
        var adjusted = await Service.SaveDraftAsync(edit);
        var draft = (await Service.RevisionAsync(copy.RevisionId))!;
        Assert.NotEqual(source.ContentDigest, draft.ContentDigest);
        Assert.Equal(moved, draft.Content.Markers!.Single());
        var verifiedShape = draft.Content.Shapes.Single();
        Assert.NotNull(verifiedShape.VerificationRecordId);
        var rotated = edit with
        {
            OperationId = Guid.NewGuid(), ExpectedRevision = adjusted.Revision, ExpectedDocumentRevision = adjusted.DocumentRevision,
            Content = draft.Content with { Shapes = [verifiedShape with { RotationDegrees = 45 }] }
        };
        await Service.SaveDraftAsync(rotated);
        var result = (await Service.RevisionAsync(copy.RevisionId))!;
        Assert.Null(result.Content.Shapes.Single().VerificationRecordId);
        Assert.NotEqual(draft.ContentDigest, result.ContentDigest);
        var unchanged = (await Service.RevisionAsync(read.Id))!;
        Assert.Equal(source.ContentDigest, unchanged.ContentDigest);
        Assert.Equal(markers.Length, unchanged.Content.Markers!.Count);
        Assert.Equal(source.Content.Shapes, unchanged.Content.Shapes);
    }

    [Fact]
    public async Task StructureAndAnnotationRoundTripWithoutPlotWarningsOrAReasonForPublishing()
    {
        await fixture.SignInAsync();
        var (site, _) = await AddSiteAndSpaceAsync();
        var scope = Assert.Single(await new BurialService(fixture.Transactions, fixture.Session, fixture.Clock).LocationsAsync(site));
        var frame = new MapShapeDraft(Guid.NewGuid(), new(10, 10, 80, 80), null, null, 0, Role: MapShapeRole.Structure,
            LocationNodeId: scope.Id, LabelRaw: "東棚", IsLocked: true, StylePreset: MapShapeStyle.ShelfFrame);
        var label = new MapShapeDraft(Guid.NewGuid(), new(15, 15, 30, 10), null, null, 1, Role: MapShapeRole.Annotation, LabelRaw: "内部確認用");
        var empty = new MapShapeDraft(Guid.NewGuid(), new(20, 30, 25, 25), null, null, 2);
        var draft = new SaveMapDraft(Guid.NewGuid(), Guid.NewGuid(), 0, Guid.NewGuid(), 0, site, "東棚配置", new(100, 100, [frame, label, empty]));
        var invalid = draft with { Content = draft.Content with { Shapes = [frame with { LocationNodeId = Guid.NewGuid() }] } };
        Assert.Equal("MAP_LOCATION_INVALID", (await Assert.ThrowsAsync<UseCaseException>(() => Service.SaveDraftAsync(invalid).AsTask())).Code);
        var saved = await Service.SaveDraftAsync(draft);
        var read = await Service.RevisionAsync(saved.RevisionId);
        Assert.Equal(draft.Content.Shapes, read!.Content.Shapes);
        var diagnostics = await Service.DiagnosticsAsync(saved.RevisionId);
        Assert.Equal(empty.ShapeId, Assert.Single(diagnostics, d => d.Code == "UnlinkedShape").ShapeId);
        await Service.PublishAsync(new(Guid.NewGuid(), saved.RevisionId, saved.Revision));
        using var db = fixture.Database.OpenContext();
        var audit = db.Set<AuditEvent>().Single(row => row.EntityId == saved.RevisionId && row.Action == "Publish");
        Assert.Contains(empty.ShapeId.ToString(), audit.BeforeAfterJson);
        Assert.DoesNotContain(frame.ShapeId.ToString(), audit.BeforeAfterJson);
        Assert.DoesNotContain(label.ShapeId.ToString(), audit.BeforeAfterJson);
    }

    [Fact, Trait("Acceptance", "T-MAP-08")]
    public async Task DiagnosticsDistinguishUnconfirmedLocationFromMissingShape()
    {
        await fixture.SignInAsync();
        var (siteId, spaceId) = await AddSiteAndSpaceAsync();
        var revisionId = Guid.NewGuid();
        await Service.SaveDraftAsync(new(Guid.NewGuid(), Guid.NewGuid(), 0, revisionId, 0, siteId, "架空墓地図", new(100, 100, [])));
        var unconfirmed = await Service.DiagnosticsAsync(revisionId);
        Assert.Contains(unconfirmed, value => value.Code == "SpaceWithoutShape" && value.BurialSpaceId == spaceId);
        Assert.Contains(unconfirmed, value => value.Code == "SpaceLocationUnconfirmed" && value.BurialSpaceId == spaceId);

        using (var db = fixture.Database.OpenContext())
        {
            var space = db.Set<BurialSpace>().Single(value => value.Id == spaceId);
            space.CheckStatus = Danka.NET.Domain.Dates.VerificationStatus.Confirmed;
            space.CheckedByUserId = fixture.AdministratorId;
            space.CheckedAtUtc = DateTimeOffset.UtcNow;
            db.SaveChanges();
        }
        var confirmed = await Service.DiagnosticsAsync(revisionId);
        Assert.Contains(confirmed, value => value.Code == "SpaceWithoutShape" && value.BurialSpaceId == spaceId);
        Assert.DoesNotContain(confirmed, value => value.Code == "SpaceLocationUnconfirmed" && value.BurialSpaceId == spaceId);

        using (var db = fixture.Database.OpenContext())
        {
            db.Set<BurialSpace>().Single(value => value.Id == spaceId).CheckStatus = Danka.NET.Domain.Dates.VerificationStatus.NeedsReview;
            db.SaveChanges();
        }
        var linkedRevisionId = Guid.NewGuid();
        var shapeId = Guid.NewGuid();
        await Service.SaveDraftAsync(new(Guid.NewGuid(), Guid.NewGuid(), 0, linkedRevisionId, 0, siteId, "所在未確認の図", new(100, 100,
            [new(shapeId, new(10, 10, 20, 20), spaceId, null, 0)])));
        Assert.Contains(await Service.DiagnosticsAsync(linkedRevisionId),
            value => value.Code == "SpaceLocationUnconfirmed" && value.ShapeId == shapeId && value.BurialSpaceId == spaceId);
    }

    [Fact, Trait("Acceptance", "T-BUR-08")]
    public async Task ViewerSearchTargetsOnlyCurrentPublishedShapesAndDistinguishesMissingMaps()
    {
        await fixture.SignInAsync();
        var (site, space) = await AddSiteAndSpaceAsync();
        Assert.Equal(PublishedMapTargetState.MapNotRegistered, (await Service.PublishedTargetsAsync(space)).State);
        var firstDocument = Guid.NewGuid(); var firstRevision = Guid.NewGuid(); var firstShape = Guid.NewGuid();
        var first = await Service.SaveDraftAsync(new(Guid.NewGuid(), firstDocument, 0, firstRevision, 0, site, "公開図A",
            new(100, 100, [new(firstShape, new(10, 10, 20, 20), space, null, 0)])));
        Assert.Equal(PublishedMapTargetState.NoPublishedMap, (await Service.PublishedTargetsAsync(space)).State);
        var firstPublished = await Service.PublishAsync(new(Guid.NewGuid(), firstRevision, first.Revision));
        var secondDocument = Guid.NewGuid(); var secondRevision = Guid.NewGuid(); var secondShape = Guid.NewGuid();
        var second = await Service.SaveDraftAsync(new(Guid.NewGuid(), secondDocument, 0, secondRevision, 0, site, "公開図B",
            new(100, 100, [new(secondShape, new(20, 20, 20, 20), space, null, 0)])));
        await Service.PublishAsync(new(Guid.NewGuid(), secondRevision, second.Revision));
        var replacementRevision = Guid.NewGuid();
        var replacement = await Service.SaveDraftAsync(new(Guid.NewGuid(), firstDocument, firstPublished.DocumentRevision, replacementRevision, 0,
            site, "公開図A", new(100, 100, []), firstRevision));
        await fixture.SignInAsync("viewer");
        var targets = await Service.PublishedTargetsAsync(space);
        Assert.Equal(PublishedMapTargetState.Found, targets.State);
        Assert.Equal([firstRevision, secondRevision], targets.Targets.Select(value => value.PublishedRevisionId));
        Assert.Equal([firstShape, secondShape], targets.Targets.Select(value => value.ShapeId));
        await fixture.SignInAsync();
        await Service.PublishAsync(new(Guid.NewGuid(), replacementRevision, replacement.Revision));
        Assert.Equal(secondDocument, Assert.Single((await Service.PublishedTargetsAsync(space)).Targets).DocumentId);
        using (var db = fixture.Database.OpenContext())
        {
            db.Set<MapDocument>().Single(value => value.Id == secondDocument).Status = MapDocumentStatus.Archived;
            db.SaveChanges();
        }
        Assert.Equal(PublishedMapTargetState.NoPublishedMap, (await Service.PublishedTargetsAsync(space)).State);
    }

    [Fact, Trait("Acceptance", "T-MAP-01"), Trait("Acceptance", "T-MAP-02")]
    public async Task FirstDraftUsesLocalCoordinatesAndRejectsDuplicateShapeAndSpaceLinks()
    {
        await fixture.SignInAsync();
        var (siteId, spaceId) = await AddSiteAndSpaceAsync();
        var documentId = Guid.NewGuid(); var revisionId = Guid.NewGuid(); var shapeId = Guid.NewGuid();
        var request = new SaveMapDraft(Guid.NewGuid(), documentId, 0, revisionId, 0, siteId, "架空墓地図", new(100, 100, [new(shapeId, new(10, 10, 20, 20), spaceId, null, 0)]));
        var saved = await Service.SaveDraftAsync(request);
        Assert.Equal(1, saved.DocumentRevision); Assert.Equal(1, saved.Revision);
        var details = await Service.RevisionAsync(revisionId);
        await using var db = fixture.Database.OpenContext();
        Assert.Equal(CoordinateUnit.LocalUnit, (await db.Set<MapRevision>().SingleAsync(value => value.Id == revisionId)).CoordinateUnit);
        var duplicate = request with { OperationId = Guid.NewGuid(), ExpectedDocumentRevision = saved.DocumentRevision, ExpectedRevision = saved.Revision,
            Content = request.Content with { Shapes = [request.Content.Shapes[0], new(Guid.NewGuid(), new(40, 40, 10, 10), spaceId, null, 1)] } };
        Assert.Equal("VALIDATION_FAILED", (await Assert.ThrowsAsync<UseCaseException>(() => Service.SaveDraftAsync(duplicate).AsTask())).Code);
        Assert.Single(details!.Content.Shapes);
    }

    [Fact, Trait("Acceptance", "T-MAP-06"), Trait("Acceptance", "T-MAP-07")]
    public async Task ChangedDraftGeometryClearsButRetainsAppendOnlyVerificationEvidence()
    {
        await fixture.SignInAsync();
        var (siteId, spaceId) = await AddSiteAndSpaceAsync();
        var documentId = Guid.NewGuid(); var revisionId = Guid.NewGuid(); var shapeId = Guid.NewGuid();
        var saved = await Service.SaveDraftAsync(new(Guid.NewGuid(), documentId, 0, revisionId, 0, siteId, "架空墓地図", new(100, 100, [new(shapeId, new(10, 10, 20, 20), spaceId, null, 0)])));
        var verified = await Service.VerifyShapeAsync(new(Guid.NewGuid(), revisionId, saved.Revision, shapeId, Danka.NET.Domain.Dates.VerificationStatus.Confirmed));
        var before = await Service.RevisionAsync(revisionId);
        var updated = new SaveMapDraft(Guid.NewGuid(), documentId, saved.DocumentRevision, revisionId, verified.Revision, siteId, "架空墓地図",
            before!.Content with { Shapes = [before.Content.Shapes[0] with { Bounds = new(11, 10, 20, 20) }] });
        var changed = await Service.SaveDraftAsync(updated);
        var after = await Service.RevisionAsync(revisionId);
        Assert.Null(after!.Content.Shapes[0].VerificationRecordId);
        using (var auditDb = fixture.Database.OpenContext())
        using (var audit = JsonDocument.Parse(auditDb.Set<AuditEvent>().Single(value => value.OperationId == updated.OperationId && value.EntityType == nameof(MapRevision)).BeforeAfterJson))
            Assert.Equal(JsonValueKind.Null, audit.RootElement.GetProperty("changes").GetProperty("after").GetProperty("Shapes")[0].GetProperty("VerificationRecordId").ValueKind);
        await Service.SaveDraftAsync(updated with { OperationId = Guid.NewGuid(), ExpectedDocumentRevision = changed.DocumentRevision, ExpectedRevision = changed.Revision,
            Content = updated.Content with { Shapes = [] } });
        Assert.Empty((await Service.RevisionAsync(revisionId))!.Content.Shapes);
        await using var db = fixture.Database.OpenContext();
        Assert.Single(await db.Set<MapVerificationRecord>().ToArrayAsync());
    }

    [Fact, Trait("Acceptance", "T-MAP-09")]
    public async Task EditorCannotPublishDraft()
    {
        await fixture.SignInAsync();
        var (siteId, _) = await AddSiteAndSpaceAsync();
        var revisionId = Guid.NewGuid();
        var saved = await Service.SaveDraftAsync(new(Guid.NewGuid(), Guid.NewGuid(), 0, revisionId, 0, siteId, "架空墓地図", new(100, 100, [])));
        await fixture.SignInAsync("editor");
        Assert.Equal("ACCESS_DENIED", (await Assert.ThrowsAsync<UseCaseException>(() => Service.PublishAsync(new(Guid.NewGuid(), revisionId, saved.Revision)).AsTask())).Code);
    }

    [Fact]
    public async Task DiagnosticAssetVerificationRejectsConcurrentLedgerChanges()
    {
        await fixture.SignInAsync();
        var (site, _) = await AddSiteAndSpaceAsync();
        var store = new FixturePngStore();
        var service = new MapService(fixture.Transactions, fixture.Session, store, fixture.Clock);
        var original = NewImage(AssetKind.OriginalImage);
        var visitor = NewImage(AssetKind.VisitorMapImage);
        visitor.DerivativeOfAssetId = original.Id;
        visitor.MetadataPolicy = MetadataPolicy.ReencodedWithoutMetadata;
        using (var db = fixture.Database.OpenContext()) { db.AddRange(original, visitor); db.SaveChanges(); }
        var revision = Guid.NewGuid();
        await service.SaveDraftAsync(new(Guid.NewGuid(), Guid.NewGuid(), 0, revision, 0, site, "照合中の図",
            new(100, 100, [], VisitorBackground: new(visitor.Id, 1, 0, 0))));
        store.OnRead = () =>
        {
            using var db = fixture.Database.OpenContext();
            db.Set<DatasetMetadata>().Single().ContentChangeSequence++;
            db.SaveChanges();
        };
        var failure = await Assert.ThrowsAsync<UseCaseException>(() => service.DiagnosticsAsync(revision).AsTask());
        Assert.Equal("CONFLICT", failure.Code);
        store.OnRead = fixture.Session.Lock;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.DiagnosticsAsync(revision).AsTask());
    }

    [Fact, Trait("Acceptance", "T-MAP-10"), Trait("Acceptance", "T-MAP-11"), Trait("Acceptance", "T-PDF-02")]
    public async Task ApprovedBackgroundRoundTripsAndPublicationSwapRollsBackBeforeRetry()
    {
        await fixture.SignInAsync();
        var (siteId, _) = await AddSiteAndSpaceAsync();
        var store = new FixturePngStore();
        var service = new MapService(fixture.Transactions, fixture.Session, store, fixture.Clock);
        var original = NewImage(AssetKind.OriginalImage); var visitor = NewImage(AssetKind.VisitorMapImage);
        visitor.DerivativeOfAssetId = original.Id; visitor.MetadataPolicy = MetadataPolicy.ReencodedWithoutMetadata;
        using (var db = fixture.Database.OpenContext()) { db.AddRange(original, visitor); db.SaveChanges(); }
        var doc = Guid.NewGuid(); var firstId = Guid.NewGuid();
        var content = new MapDraftInput(100, 100, [], VisitorBackground: new(visitor.Id, 1, -0d, 0));
        var first = await service.SaveDraftAsync(new(Guid.NewGuid(), doc, 0, firstId, 0, siteId, "架空図", content));
        var approved = await service.ApproveVisitorBackgroundAsync(new(Guid.NewGuid(), firstId, first.Revision));
        content = (await service.RevisionAsync(firstId))!.Content;
        var saved = await service.SaveDraftAsync(new(Guid.NewGuid(), doc, first.DocumentRevision, firstId, approved.Revision, siteId, "架空図", content));
        Assert.Equal(content.VisitorBackgroundApprovalId, (await service.RevisionAsync(firstId))!.Content.VisitorBackgroundApprovalId);
        var published = await service.PublishAsync(new(Guid.NewGuid(), firstId, saved.Revision));
        var firstDigest = (await service.RevisionAsync(firstId))!.ContentDigest;
        var secondId = Guid.NewGuid();
        var second = await service.SaveDraftAsync(new(Guid.NewGuid(), doc, published.DocumentRevision, secondId, 0, siteId, "架空図", content, firstId));
        var publish = new PublishMap(Guid.NewGuid(), secondId, second.Revision);
        using (var db = fixture.Database.OpenContext())
            db.Database.ExecuteSqlRaw("CREATE TRIGGER fixture_fail_pointer BEFORE UPDATE OF PublishedRevisionId ON MapDocument BEGIN SELECT RAISE(ABORT, 'fixture'); END;");
        Assert.Equal("CONSTRAINT_FAILED", (await Assert.ThrowsAsync<UseCaseException>(() => service.PublishAsync(publish).AsTask())).Code);
        Assert.Equal(MapRevisionStatus.Published, (await service.RevisionAsync(firstId))!.Status);
        Assert.Equal(MapRevisionStatus.Draft, (await service.RevisionAsync(secondId))!.Status);
        using (var db = fixture.Database.OpenContext())
        {
            Assert.Equal(firstId, db.Set<MapDocument>().Single().PublishedRevisionId);
            Assert.False(db.Set<OperationReceipt>().Any(value => value.OperationId == publish.OperationId));
            db.Database.ExecuteSqlRaw("DROP TRIGGER fixture_fail_pointer;");
        }
        var replacement = await service.PublishAsync(publish);
        Assert.Equal(MapRevisionStatus.Superseded, (await service.RevisionAsync(firstId))!.Status);
        Assert.Equal(firstDigest, (await service.RevisionAsync(firstId))!.ContentDigest);
        var active = (await service.RevisionAsync(secondId))!;
        Assert.NotNull(active.ActiveApprovalRevision);
        await service.RevokeVisitorBackgroundAsync(new(Guid.NewGuid(), active.Content.VisitorBackgroundApprovalId!.Value, active.ActiveApprovalRevision.Value));
        var revoked = (await service.RevisionAsync(secondId))!;
        Assert.Null(revoked.ActiveApprovalRevision);
        Assert.Equal(active.ContentDigest, revoked.ContentDigest);
        var thirdId = Guid.NewGuid();
        var third = await service.SaveDraftAsync(new(Guid.NewGuid(), doc, replacement.DocumentRevision, thirdId, 0, siteId, "架空図", content with { CanvasWidth = 101 }, secondId));
        Assert.Null((await service.RevisionAsync(thirdId))!.Content.VisitorBackgroundApprovalId);
        using (var db = fixture.Database.OpenContext()) { db.Set<AssetDescriptor>().Single(value => value.Id == visitor.Id).DerivativeOfAssetId = null; db.SaveChanges(); }
        Assert.Equal("MAP_ASSET_INVALID", (await Assert.ThrowsAsync<UseCaseException>(() => service.ApproveVisitorBackgroundAsync(new(Guid.NewGuid(), thirdId, third.Revision)).AsTask())).Code);
    }

    private static AssetDescriptor NewImage(AssetKind kind)
    {
        var id = Guid.NewGuid(); var hash = Convert.ToHexString(SHA256.HashData(FixturePngStore.Png));
        return new() { Id = id, StorageObjectId = id.ToString("N") + ".dasset", Kind = kind, MediaType = "image/png", WidthPx = 1, HeightPx = 1,
            PlaintextLength = FixturePngStore.Png.Length, StoredLength = 200, PlaintextSha256 = hash, CiphertextSha256 = new('A', 64), CryptoProfileId = "fixture", KeyId = Guid.NewGuid() };
    }

    // Cryptographic asset I/O is independently covered by EncryptedAssetStoreTests; this test isolates the publication transaction.
    private sealed class FixturePngStore : IAssetStore
    {
        internal static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAusB9Wl2nQEAAAAASUVORK5CYII=");
        public ValueTask<StoredAsset> WriteAsync(Guid assetId, ReadOnlyMemory<byte> plaintext, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        internal Action? OnRead { get; set; }
        public ValueTask<byte[]> ReadAsync(StoredAsset asset, CancellationToken cancellationToken = default)
        {
            OnRead?.Invoke();
            cancellationToken.ThrowIfCancellationRequested();
            return new(Png.ToArray());
        }
    }

    private async Task<(Guid SiteId, Guid SpaceId)> AddSiteAndSpaceAsync()
    {
        var siteId = Guid.NewGuid();
        var burial = new BurialService(fixture.Transactions, fixture.Session, fixture.Clock);
        await burial.SaveSiteAsync(new(Guid.NewGuid(), siteId, 0, new("架空墓地", BurialSiteKind.Cemetery)));
        var root = Assert.Single(await burial.LocationsAsync(siteId));
        var spaceId = Guid.NewGuid();
        await burial.SaveSpaceAsync(new(Guid.NewGuid(), spaceId, 0, new(siteId, root.Id, "A-01", BurialSpaceKind.GravePlot)));
        return (siteId, spaceId);
    }

    public void Dispose() => fixture.Dispose();

    private sealed class UnusedAssetStore : IAssetStore
    {
        public ValueTask<StoredAsset> WriteAsync(Guid assetId, ReadOnlyMemory<byte> plaintext, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<byte[]> ReadAsync(StoredAsset asset, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
