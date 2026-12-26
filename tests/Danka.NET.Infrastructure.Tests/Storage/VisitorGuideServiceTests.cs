using Danka.NET.Application.Assets;
using Danka.NET.Application.Burial;
using Danka.NET.Application.Common;
using Danka.NET.Application.Export;
using Danka.NET.Application.Maps;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Records;
using Danka.NET.Infrastructure.Pdf;
using Danka.NET.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Tests.Storage;

public sealed class VisitorGuideServiceTests
{
    [Fact]
    public async Task InternalMapIsAdminOnlyAndTheVisitorDocumentStillContainsNoPlotCodes()
    {
        using var data = await GuideFixture.CreateAsync();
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
        await workspace.SignInAsync("admin");
        await reports.ExportAsync(request);
        using var map = UglyToad.PdfPig.PdfDocument.Open(internalPath);
        Assert.Contains("寺務内部用", map.GetPage(1).Text);
        Assert.Contains("内部専用の図名", map.GetPage(1).Text);
        Assert.Contains("個人情報を含む内部番号", map.GetPage(1).Text);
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
        internal static async Task<GuideFixture> CreateAsync()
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
                var saved = await map.SaveDraftAsync(new(Guid.NewGuid(), Guid.NewGuid(), 0, data.RevisionId, 0, siteId, "内部専用の図名",
                    new(100, 100, [new(data.ShapeId, new(10, 10, 20, 20), spaceId, null, 0)], new(original.ImageAssetId, 1, 0, 0), new(visitor.ImageAssetId, 1, 0, 0))));
                var verified = await map.VerifyShapeAsync(new(Guid.NewGuid(), data.RevisionId, saved.Revision, data.ShapeId, VerificationStatus.Confirmed, "架空位置確認"));
                var approved = await map.ApproveVisitorBackgroundAsync(new(Guid.NewGuid(), data.RevisionId, verified.Revision, "架空の背景確認"));
                await map.PublishAsync(new(Guid.NewGuid(), data.RevisionId, approved.Revision, "架空公開"));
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
            Danka.NET.Infrastructure.Tests.Pdf.GuidePdfRendererTests.CreatePngWithText("fixture")));
    }
}
