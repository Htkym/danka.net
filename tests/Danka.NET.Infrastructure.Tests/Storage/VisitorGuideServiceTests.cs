using Danka.NET.Application.Assets;
using Danka.NET.Application.Burial;
using Danka.NET.Application.Common;
using Danka.NET.Application.Export;
using Danka.NET.Application.Maps;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Maps;
using Danka.NET.Domain.Records;
using Danka.NET.Infrastructure.Pdf;
using Danka.NET.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Tests.Storage;

public sealed class VisitorGuideServiceTests
{
    [Fact]
    public async Task AreaUsesTheRotatedDestinationAndOnlyTheChosenAudienceBackground()
    {
        using var data = await GuideFixture.CreateAsync();
        var workspace = data.Workspace;
        var service = new VisitorGuideService(workspace.Transactions, workspace.Session, data.Assets, new GuidePdfRenderer(), new OutputFileStore());
        using var whole = await service.PreviewAsync(new(data.RevisionId, data.ShapeId));
        using var full = UglyToad.PdfPig.PdfDocument.Open(whole.PdfBytes.ToArray());
        var page = full.GetPage(1);
        Assert.Equal(0, page.NumberOfImages);
        Assert.Contains("入口", page.Text);
        Assert.Contains("駐車場", page.Text);
        var wholeWidth = DestinationWidth(page);
        using var preview = await service.PreviewAsync(new(data.RevisionId, data.ShapeId, true, ZoomToSelection: true));
        await service.ExportAsync(new(data.RevisionId, data.ShapeId, data.Path, true, GuideConfirmed: true, ZoomToSelection: true));
        foreach (var pdf in new[] { preview.PdfBytes.ToArray(), await File.ReadAllBytesAsync(data.Path) })
        {
            using var detail = UglyToad.PdfPig.PdfDocument.Open(pdf);
            var area = detail.GetPage(1);
            Assert.True(DestinationWidth(area) > wholeWidth * 1.2);
            Assert.Equal("墓所案内赤い枠が目的の墓所ですエリア拡大図入口", area.Text);
            Assert.True(Assert.Single(area.GetImages()).TryGetBytesAsMemory(out var pixels));
            Assert.Equal(2, pixels.Span[0]);
        }
        var path = Path.Combine(data.Directory, "area.pdf");
        var version = await new MapService(workspace.Transactions, workspace.Session, data.Assets, workspace.Clock).RevisionAsync(data.RevisionId);
        var reports = new ReportPdfService(workspace.Transactions, workspace.Session, new ReportPdfRenderer(), new OutputFileStore(), workspace.Clock, data.Assets);
        await reports.ExportAsync(new(new ReportSelection.InternalMap(data.RevisionId, version!.Revision, data.ShapeId, true), path, true));
        using var internalMap = UglyToad.PdfPig.PdfDocument.Open(path);
        var internalPage = internalMap.GetPage(1);
        Assert.Contains("個人情報を含む内部番号", internalPage.Text);
        Assert.Contains("エリア拡大図", internalPage.Text);
        Assert.Contains("入口", internalPage.Text);
        Assert.DoesNotContain("駐車場", internalPage.Text);
        Assert.True(Assert.Single(internalPage.GetImages()).TryGetBytesAsMemory(out var inside));
        Assert.Equal(1, inside.Span[0]);

        static double DestinationWidth(UglyToad.PdfPig.Content.Page page)
        {
            var path = Assert.Single(page.Paths, path => path.IsStroked && path.StrokeColor?.ToRGBValues() == (1d, 0d, 0d));
            Assert.True(path.Single().Commands.Count >= 6);
            return path.GetBoundingRectangle()!.Value.Width;
        }
    }

    [Fact]
    public async Task InternalMapIsAdminOnlyAndTheVisitorDocumentStillContainsNoPlotCodes()
    {
        using var data = await GuideFixture.CreateAsync(includeLabels: true);
        var workspace = data.Workspace;
        var internalPath = Path.Combine(data.Directory, "internal.pdf");
        var revision = await new MapService(workspace.Transactions, workspace.Session, data.Assets, workspace.Clock).RevisionAsync(data.RevisionId);
        var request = new ExportReportPdf(new ReportSelection.InternalMap(data.RevisionId, revision!.Revision), internalPath, true);
        var reports = new ReportPdfService(workspace.Transactions, workspace.Session, new ReportPdfRenderer(), new OutputFileStore(), workspace.Clock);
        await workspace.SignInAsync("editor");
        var denied = await Assert.ThrowsAsync<UseCaseException>(() => reports.ExportAsync(request).AsTask());
        Assert.Equal("ACCESS_DENIED", denied.Code);
        Assert.False(File.Exists(internalPath));
        var visitors = new VisitorGuideService(workspace.Transactions, workspace.Session, data.Assets, new GuidePdfRenderer(), new OutputFileStore());
        await visitors.ExportAsync(new(data.RevisionId, data.ShapeId, data.Path, GuideConfirmed: true));
        using var guide = UglyToad.PdfPig.PdfDocument.Open(data.Path);
        Assert.DoesNotContain("個人情報を含む内部番号", guide.GetPage(1).Text);
        Assert.DoesNotContain("内部専用の図名", guide.GetPage(1).Text);
        Assert.DoesNotContain("山田家", guide.GetPage(1).Text);
        Assert.DoesNotContain("位牌表書", guide.GetPage(1).Text);
        Assert.DoesNotContain("内部目印", guide.GetPage(1).Text);
        Assert.Contains("東区画", guide.GetPage(1).Text);
        await workspace.SignInAsync("admin");
        await reports.ExportAsync(request);
        using var map = UglyToad.PdfPig.PdfDocument.Open(internalPath);
        Assert.Contains("寺務内部用", map.GetPage(1).Text);
        Assert.Contains("内部専用の図名", map.GetPage(1).Text);
        Assert.Contains("山田家", map.GetPage(1).Text);
        Assert.Contains("位牌表書", map.GetPage(1).Text);
        Assert.Contains("内部目印", map.GetPage(1).Text);
    }

    [Fact, Trait("Acceptance", "T-PDF-01"), Trait("Acceptance", "T-PDF-02")]
    public async Task SafeGeometryHasNoBusinessIdsOrInternalBackgroundAndExistingOutputSurvives()
    {
        using var data = await GuideFixture.CreateAsync();
        var renderer = new InspectingRenderer(data.ShapeId);
        var service = new VisitorGuideService(data.Workspace.Transactions, data.Workspace.Session, data.Assets, renderer, new OutputFileStore());
        var request = new ExportVisitorGuide(data.RevisionId, data.ShapeId, data.Path, GuideConfirmed: true);
        using (var preview = await service.PreviewAsync(new(data.RevisionId, data.ShapeId)))
        {
            Assert.True(preview.PdfBytes.Span.StartsWith("%PDF"u8));
            Assert.False(File.Exists(data.Path));
        }
        await service.ExportAsync(request);
        Assert.True(renderer.WasCalled);
        var original = await File.ReadAllBytesAsync(data.Path);
        Assert.True(original.AsSpan().StartsWith("%PDF"u8));
        Assert.Equal("OUTPUT_EXISTS", (await Assert.ThrowsAsync<UseCaseException>(() => service.ExportAsync(request).AsTask())).Code);
        Assert.Equal(original, await File.ReadAllBytesAsync(data.Path));
        Assert.Empty(Directory.GetFiles(data.Directory, "*.tmp"));
        Assert.Equal("GUIDE_NOT_VERIFIED", (await Assert.ThrowsAsync<UseCaseException>(() => service.ExportAsync(request with { GuideConfirmed = false }).AsTask())).Code);
        var map = new MapService(data.Workspace.Transactions, data.Workspace.Session, data.Assets, data.Workspace.Clock);
        var saved = await map.RevisionAsync(data.RevisionId);
        Assert.NotNull(saved!.Content.InternalBackground);
    }

    [Theory, Trait("Acceptance", "T-PDF-06")]
    [InlineData("publication")]
    [InlineData("verification")]
    [InlineData("approval")]
    [InlineData("permission")]
    [InlineData("lock")]
    public async Task ChangesAfterStagingPreventFinalFileAndRemoveOwnedTemporaryFile(string change)
    {
        using var data = await GuideFixture.CreateAsync();
        var output = new AfterStageStore(async () =>
        {
            if (change == "lock") { data.Workspace.Session.Lock(); return; }
            using var db = data.Workspace.Database.OpenContext();
            switch (change)
            {
                case "publication": db.Set<MapDocument>().Single().PublishedRevisionId = null; break;
                case "verification": db.Set<BurialSpace>().Single().CheckStatus = VerificationStatus.NeedsReview; break;
                case "approval": db.Set<VisitorBackgroundApproval>().Single().Status = ApprovalStatus.Revoked; break;
                case "permission":
                    var user = db.Set<AppUser>().Single(value => value.Id == data.Workspace.AdministratorId);
                    user.Status = UserStatus.Disabled; user.SecurityVersion++;
                    break;
            }
            await db.SaveChangesAsync();
        });
        var service = new VisitorGuideService(data.Workspace.Transactions, data.Workspace.Session, data.Assets, new GuidePdfRenderer(), output);
        var request = new ExportVisitorGuide(data.RevisionId, data.ShapeId, data.Path, IncludeApprovedBackground: true, GuideConfirmed: true);
        var exception = await Record.ExceptionAsync(() => service.ExportAsync(request).AsTask());
        Assert.NotNull(exception);
        Assert.True(exception is UseCaseException or OperationCanceledException, exception.ToString());
        Assert.False(File.Exists(data.Path));
        Assert.Empty(Directory.GetFiles(data.Directory));
    }

    private sealed class InspectingRenderer(Guid businessShapeId) : IGuidePdfRenderer
    {
        internal bool WasCalled;
        public byte[] Render(VisitorGuide guide, CancellationToken cancellationToken = default)
        {
            WasCalled = true;
            Assert.Null(guide.Background);
            Assert.DoesNotContain(guide.Shapes, shape => shape.Id == businessShapeId);
            Assert.Equal(6, guide.Shapes.Single().Polygon!.Vertices.Count);
            Assert.Equal(20, guide.Shapes.Single().RotationDegrees);
            Assert.Equal(2, guide.Markers!.Count);
            return new GuidePdfRenderer().Render(guide, cancellationToken);
        }
    }

    private sealed class GuideFixture : IDisposable
    {
        internal WorkspaceFixture Workspace = new();
        internal IAssetStore Assets = null!;
        internal Guid ShapeId, RevisionId;
        internal string Directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "Danka.NET.GuideTests", Guid.NewGuid().ToString("N"));
        internal string Path => System.IO.Path.Combine(Directory, "墓所案内.pdf");
        internal static async Task<GuideFixture> CreateAsync(bool includeLabels = false)
        {
            var data = new GuideFixture();
            try
            {
                System.IO.Directory.CreateDirectory(data.Directory);
                await data.Workspace.SignInAsync();
                data.Assets = data.Workspace.CreateAssetStore();
                var images = new MapImageService(data.Workspace.Transactions, data.Workspace.Session, data.Assets, data.Workspace.Clock, new PngCodec());
                var original = await images.ImportAsync(new(Guid.NewGuid(), "内部氏名入り架空画像.png", AssetKind.InternalMapImage, new byte[] { 1 }));
                var visitor = await images.ImportAsync(new(Guid.NewGuid(), "架空来訪者画像.png", AssetKind.VisitorMapImage, new byte[] { 2 }));
                var burial = new BurialService(data.Workspace.Transactions, data.Workspace.Session, data.Workspace.Clock);
                var siteId = Guid.NewGuid(); var spaceId = Guid.NewGuid();
                await burial.SaveSiteAsync(new(Guid.NewGuid(), siteId, 0, new("架空内部施設名", BurialSiteKind.Cemetery)));
                var root = Assert.Single(await burial.LocationsAsync(siteId));
                await burial.SaveSpaceAsync(new(Guid.NewGuid(), spaceId, 0, new(siteId, root.Id, "個人情報を含む内部番号", BurialSpaceKind.GravePlot,
                    CheckStatus: VerificationStatus.Confirmed, CheckReasonRaw: "架空位置確認", RestrictionStatus: RestrictionStatus.None)));
                var map = new MapService(data.Workspace.Transactions, data.Workspace.Session, data.Assets, data.Workspace.Clock);
                data.RevisionId = Guid.NewGuid(); data.ShapeId = Guid.NewGuid();
                List<MapShapeDraft> plots =
                [
                    new(data.ShapeId, new(10, 10, 20, 20), spaceId, null, 0, 20,
                        new([new(0, 0), new(1, 0), new(1, 0.5), new(0.5, 0.5), new(0.5, 1), new(0, 1)]),
                        LabelRaw: includeLabels ? "山田家" : null)
                ];
                if (includeLabels)
                {
                    plots.Add(new(Guid.NewGuid(), new(2, 2, 96, 96), null, null, -1, Role: MapShapeRole.Structure, LabelRaw: "東区画"));
                    plots.Add(new(Guid.NewGuid(), new(40, 50, 20, 10), null, null, 1, Role: MapShapeRole.Annotation, LabelRaw: "位牌表書"));
                }
                var saved = await map.SaveDraftAsync(new(Guid.NewGuid(), Guid.NewGuid(), 0, data.RevisionId, 0, siteId, "内部専用の図名",
                    new(100, 100, plots, new(original.ImageAssetId, 100, 0, 0), new(visitor.ImageAssetId, 100, 0, 0),
                        Markers: [new(Guid.NewGuid(), FacilityKind.Entrance, new(10, 40), includeLabels ? "内部目印" : null),
                            new(Guid.NewGuid(), FacilityKind.Parking, new(90, 90))])));
                var verified = await map.VerifyShapeAsync(new(Guid.NewGuid(), data.RevisionId, saved.Revision, data.ShapeId, VerificationStatus.Confirmed));
                var approved = await map.ApproveVisitorBackgroundAsync(new(Guid.NewGuid(), data.RevisionId, verified.Revision));
                await map.PublishAsync(new(Guid.NewGuid(), data.RevisionId, approved.Revision));
                return data;
            }
            catch { data.Dispose(); throw; }
        }
        public void Dispose()
        {
            Workspace.Dispose();
            System.IO.Directory.Delete(Directory, true); // Fixture-created isolated directory only.
        }
    }

    private sealed class PngCodec : IMapImageCodec
    {
        public ValueTask<DecodedMapImage> DecodeAsync(ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken) => new(new DecodedMapImage("image/png", 1, 1, 1, 1,
            Danka.NET.Infrastructure.Tests.Pdf.GuidePdfRendererTests.CreatePngWithText("fixture", red: bytes.Span[0])));
    }
}
