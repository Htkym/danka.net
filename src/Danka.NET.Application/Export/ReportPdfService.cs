using System.Security.Cryptography;
using Danka.NET.Application.Common;
using Danka.NET.Application.Genealogy;
using Danka.NET.Application.Maps;
using Danka.NET.Application.Memorial;
using Danka.NET.Application.Security;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Common;
using Danka.NET.Domain.Genealogy;
using Danka.NET.Domain.Maps;
using Danka.NET.Domain.Memorial;
using Danka.NET.Domain.Records;

namespace Danka.NET.Application.Export;

public sealed partial class ReportPdfService(IWorkspaceTransactionFactory transactions, AuthenticationSession session,
    IReportPdfRenderer renderer, IOutputFileStore output, TimeProvider? timeProvider = null, IAssetStore? assets = null)
{
    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;

    public ValueTask<ReportPdfResult> ExportAsync(ExportReportPdf request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ReportSelection selection = request.Selection switch
        {
            ReportSelection.Register { Rows.Count: > 0 } register => register with { Rows = register.Rows.ToArray() },
            ReportSelection.Memorial { Rows.Count: > 0 } memorial => memorial with { Rows = memorial.Rows.ToArray() },
            ReportSelection.InternalMap map => map,
            ReportSelection.DaySchedule schedule => schedule,
            ReportSelection.FamilyTree { Query: not null } family => family,
            _ => throw new UseCaseException("REPORT_EMPTY", "出力する記録を選んでください。")
        };
        return ExportAsync(request.Destination, request.PersonalDataExportConfirmed, selection.Permission,
            (read, token) => selection switch
            {
                ReportSelection.FamilyTree family => FamilyTreeAsync(read, family, token),
                ReportSelection.DaySchedule schedule => DayScheduleAsync(read, schedule, token),
                ReportSelection.Register register => RegisterAsync(read, register, token),
                ReportSelection.Memorial memorial => MemorialAsync(read, memorial, token),
                ReportSelection.InternalMap map => MapAsync(read, map, token),
                _ => throw new InvalidOperationException()
            }, cancellationToken);
    }

    private async ValueTask<ReportPdfResult> ExportAsync(string destination, bool confirmed, Permission permission,
        Func<IReadOnlyWorkspaceTransaction, CancellationToken, ValueTask<ReportPdf>> read, CancellationToken cancellationToken)
    {
        var lease = session.Capture(permission);
        if (!confirmed) throw new UseCaseException("PERSONAL_DATA_EXPORT_NOT_CONFIRMED", "帳票の内容と保存先を確認してください。");
        if (!string.Equals(Path.GetExtension(destination), ".pdf", StringComparison.OrdinalIgnoreCase))
            throw new UseCaseException("REPORT_PATH_INVALID", "PDFの保存先を確認してください。");
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lease.CancellationToken);
        var token = linked.Token;
        ReportPdf report;
        long sequence;
        Guid dataset;
        await using (var transaction = await transactions.BeginReadAsync(lease.User.UserId, token).ConfigureAwait(false))
        {
            var user = transaction.Actor;
            session.Commit(lease, permission, user, static () => true);
            sequence = transaction.ContentChangeSequence;
            dataset = transaction.DatasetId;
            report = await read(transaction, token).ConfigureAwait(false);
        }
        session.EnsureCurrent(lease);
        var bytes = await RenderAsync(report, token).ConfigureAwait(false);
        try
        {
            session.EnsureCurrent(lease);
            await using var file = await output.StageAsync(destination, bytes, token).ConfigureAwait(false);
            await using var final = await transactions.BeginAsync(token).ConfigureAwait(false);
            if (final.DatasetId != dataset || final.ContentChangeSequence != sequence) throw Changed();
            var latest = await final.ReadUserAccessAsync(lease.User.UserId, token).ConfigureAwait(false);
            return session.Commit(lease, permission, latest, () =>
            {
                token.ThrowIfCancellationRequested();
                var result = new ReportPdfResult(report.TemplateId, report.RowCount, bytes.LongLength);
                var operation = new WorkspaceOperation(final, lease.User.UserId, Guid.NewGuid(), clock.GetUtcNow());
                operation.Audit(nameof(DatasetMetadata), dataset, "ExportPdf", new { sequence, result });
                file.Complete(() => final.CommitMaintenance(operation.Audits, CancellationToken.None));
                return result;
            });
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    private async Task<byte[]> RenderAsync(ReportPdf report, CancellationToken token)
    {
        byte[]? png = null;
        try
        {
            if (report is InternalMapPdf { Image: { } image, Background: { } placement } map)
            {
                png = await (assets ?? throw Changed()).ReadAsync(image, token).ConfigureAwait(false);
                report = map with { Background = placement with { Png = png }, Image = null };
            }
            return await Task.Run(() => renderer.Render(report, token), token).ConfigureAwait(false);
        }
        finally { if (png is not null) CryptographicOperations.ZeroMemory(png); }
    }

    private async ValueTask<ReportPdf> FamilyTreeAsync(IReadOnlyWorkspaceTransaction read,
        ReportSelection.FamilyTree selection, CancellationToken token)
    {
        if (selection.ContentSequence != read.ContentChangeSequence) throw Changed();
        var tree = await GenealogyService.ReadAsync(read, selection.Query, token).ConfigureAwait(false);
        if (tree.Members.Count == 0) throw new UseCaseException("REPORT_EMPTY", "家系図に表示する人がいません。");
        var layout = FamilyTreeLayout.Calculate(tree.Members, tree.Connections);
        var cards = layout.Cards.Values.Select(c => new FamilyPrintCard(c.X, c.Y, FamilyCardText.Caption(c.Member),
            c.Member.NameRaw, c.Member.ReadingRaw, c.Member.DharmaNameRaw, c.Member.DharmaReadingRaw,
            FamilyCardText.Dates(c.Member))).ToArray();
        FamilyOfficeCopy? office = null;
        if (selection.Office)
        {
            var notes = new List<string>();
            if (tree.HouseholdId is { } id &&
                (await read.Households.FindAsync(id, token).ConfigureAwait(false))?.NoteRaw is { Length: > 0 } note)
                notes.Add($"世帯　{note}");
            foreach (var link in tree.Links.Select(l => l.Input))
                if (!string.IsNullOrWhiteSpace(link.NoteRaw))
                    notes.Add($"{layout.Cards[link.FirstPersonId].Member.NameRaw}・{layout.Cards[link.SecondPersonId].Member.NameRaw}　{link.NoteRaw}");
            office = new(tree.HouseholdCode, notes);
        }
        return new FamilyTreePdf(tree.Title, read.Directory.Metadata.TempleNameRaw, DateOnly.FromDateTime(clock.GetLocalNow().DateTime),
            cards, layout.Segments, layout.Labels, layout.UnlinkedHeadingY, office);
    }

    private static async ValueTask<ReportPdf> DayScheduleAsync(IReadOnlyWorkspaceTransaction read,
        ReportSelection.DaySchedule selection, CancellationToken token)
    {
        var deceased = await read.People.FindDeceasedAsync(selection.DeceasedId, token).ConfigureAwait(false);
        var rule = await read.Memorials.LatestDayRuleAsync(token).ConfigureAwait(false);
        if (deceased is null || deceased.IsDeleted || deceased.Revision != selection.Revision || rule?.Id != selection.RuleId)
            throw Changed();
        var days = DayRuleDetails.From(rule).Policy.Calculate(deceased.DeathDate);
        if (days is null || deceased.DeathDate.GetDateOrNull() is not { } death)
            throw new UseCaseException("DATE_INVALID", "忌日表には確認済みの没年月日が必要です。");
        var name = await read.People.CurrentDharmaNameAsync(deceased.PersonId, token).ConfigureAwait(false);
        return new DaySchedulePdf(deceased.SecularNameRaw, death, days, name?.NameRaw, name?.ReadingRaw, deceased.SecularReadingRaw);
    }

    private static async ValueTask<ReportPdf> RegisterAsync(IReadOnlyWorkspaceTransaction transaction, ReportSelection.Register selection, CancellationToken token)
    {
        var ids = selection.Rows.Select(row => row.Id).ToArray();
        var records = await transaction.Memorials.ReadRegisterAsync(ids, token).ConfigureAwait(false);
        if (records.Count != ids.Length || selection.Rows.Any(row => records[row.Id].Revision != row.Revision)) throw Changed();
        return new DeathRegisterPdf(selection.Vertical, ids.Select(id => records[id]).ToArray());
    }

    private async ValueTask<ReportPdf> MemorialAsync(IReadOnlyWorkspaceTransaction transaction, ReportSelection.Memorial selection, CancellationToken token)
    {
        if (transaction.ContentChangeSequence != selection.ContentSequence) throw Changed();
        var repository = transaction.Memorials;
        var rule = await repository.FindAsync(selection.RuleId, token).ConfigureAwait(false);
        if (rule is not { Status: RuleSetStatus.Confirmed }) throw Changed();
        var items = await repository.ItemsAsync(rule.Id, token).ConfigureAwait(false);
        var inputs = await repository.ReadInputsAsync(selection.TargetYear, items, token).ConfigureAwait(false);
        MemorialCandidateBatch batch;
        try
        {
            batch = MemorialCalculator.Calculate(selection.TargetYear, MemorialService.ToSnapshot(rule, items), inputs,
                selection.ContentSequence, clock.GetUtcNow());
        }
        catch (DomainValidationException) { throw Changed(); }
        var selected = selection.Rows.ToHashSet();
        if (selection.Rows.Count != selected.Count) throw Changed();
        var candidates = batch.Candidates.Where(row => selected.Contains((row.DeceasedRecordId, row.RuleItemId))).ToArray();
        if (selection.AddressLabels)
        {
            if (candidates.Length != selected.Count || candidates.Any(row => row.ReviewReasons.Count > 0 || row.Households.Count != 1))
                throw new UseCaseException("MAILING_REVIEW_REQUIRED", "確認済みで、関連世帯が1つの方に絞ってください。");
            var ids = candidates.Select(row => row.Households[0].Id).Distinct().ToArray();
            var addresses = await repository.ReadAddressesAsync(ids, token).ConfigureAwait(false);
            if (addresses.Count != ids.Length || addresses.Values.Any(value => !value.CanMail))
                throw new UseCaseException("MAILING_ADDRESS_INCOMPLETE", "代表者・郵便番号・住所が揃っていない世帯があります。名簿を確認してください。");
            return new AddressLabelsPdf(ids.Select(id => addresses[id]).ToArray());
        }
        var lines = candidates.Select(row => new MemorialLine(row.SecularName, row.DharmaName, Families(row.Households),
            row.MemorialLabel, row.TheoreticalDate, MemorialText.ReviewReasons(row.ReviewReasons))).ToList();
        var known = inputs.ToDictionary(input => input.DeceasedRecordId);
        foreach (var row in batch.UnresolvedRecords.Where(row => selected.Contains((row.DeceasedRecordId, null))))
        {
            var input = known[row.DeceasedRecordId];
            lines.Add(new(input.SecularName, input.DharmaName, Families(input.Households), MemorialText.Unresolved, null, MemorialText.ReviewReasons(row.Reasons)));
        }
        if (lines.Count != selected.Count) throw Changed();
        return new MemorialListPdf(batch.TargetYear, batch.RuleVersion, lines);

        static string Families(IReadOnlyList<RelatedHousehold> households) => string.Join("・", households.Select(home => home.DisplayName));
    }

    private static async ValueTask<ReportPdf> MapAsync(IReadOnlyWorkspaceTransaction transaction, ReportSelection.InternalMap selection, CancellationToken token)
    {
        var maps = transaction.Maps;
        var revision = await maps.FindRevisionAsync(selection.RevisionId, token).ConfigureAwait(false);
        if (revision is null || revision.Revision != selection.Revision || revision.Status is not (MapRevisionStatus.Draft or MapRevisionStatus.Published)) throw Changed();
        var document = await maps.FindDocumentAsync(revision.MapDocumentId, token).ConfigureAwait(false);
        if (document is not { Status: MapDocumentStatus.Active } ||
            revision.Status == MapRevisionStatus.Published && document.PublishedRevisionId != revision.Id) throw Changed();
        var shapes = await maps.ShapesAsync(revision.Id, token).ConfigureAwait(false);
        var content = MapService.ToContent(revision, shapes);
        var internalAsset = revision.InternalBackgroundAssetId is { } internalId ? await maps.FindAssetAsync(internalId, token).ConfigureAwait(false) : null;
        var visitorAsset = revision.VisitorBackgroundAssetId is { } visitorId ? await maps.FindAssetAsync(visitorId, token).ConfigureAwait(false) : null;
        if (revision.ContentDigest != MapContentDigest.Revision(content, internalAsset, visitorAsset)) throw Changed();
        var spaces = await transaction.Burials.ListBurialSpaceAsync(document.BurialSiteId, null, "", false, null, null, false, token).ConfigureAwait(false);
        var codes = spaces.ToDictionary(space => space.Id, space =>
            space.Input.Kind == BurialSpaceKind.MemorialTabletSlot && !string.IsNullOrWhiteSpace(space.CurrentHolders)
                ? space.CurrentHolders : space.Input.CodeRaw);
        var locations = content.Shapes.Any(shape => shape.LocationNodeId.HasValue)
            ? (await transaction.Burials.LocationsAsync(document.BurialSiteId, token).ConfigureAwait(false)).ToDictionary(row => row.Id, row => row.NameRaw)
            : null;
        MapRectangle? area = null;
        if (selection.FocusShapeId is { } focus)
        {
            var selected = content.Shapes.SingleOrDefault(shape => shape.ShapeId == focus) ?? throw Changed();
            area = selected.VisualBounds().Surroundings(content.CanvasWidth, content.CanvasHeight);
        }
        var plots = content.Shapes.Where(shape =>
            {
                if (area is null) return true;
                var box = shape.VisualBounds();
                return area.Value.Contains(new(box.X + box.Width / 2, box.Y + box.Height / 2));
            })
            .OrderByDescending(shape => shape.Role == MapShapeRole.Structure)
            .Select(shape =>
            {
                var label = shape.BurialSpaceId is { } id ? codes.GetValueOrDefault(id) ?? throw Changed()
                    : shape.LocationNodeId is { } location ? locations!.GetValueOrDefault(location) ?? throw Changed()
                    : shape.Role == MapShapeRole.Slot ? "区画未設定" : "";
                return new NumberedPlot(shape.Bounds, string.IsNullOrWhiteSpace(shape.LabelRaw) ? label : shape.LabelRaw,
                    shape.RotationDegrees, shape.Polygon, shape.Role == MapShapeRole.Structure);
            }).ToArray();
        InternalMapBackground? background = null;
        StoredAsset? image = null;
        if (selection.IncludeInternalBackground)
        {
            MapService.RequireAsset(internalAsset, AssetKind.InternalMapImage, MetadataPolicy.ReencodedWithoutMetadata);
            if (content.InternalBackground is not { } placement || internalAsset.MediaType != "image/png") throw Changed();
            image = new(internalAsset.Id, internalAsset.KeyId, internalAsset.CryptoProfileId, internalAsset.PlaintextLength,
                internalAsset.StoredLength, internalAsset.PlaintextSha256, internalAsset.CiphertextSha256);
            background = new([], placement.Scale, new(placement.OffsetX, placement.OffsetY));
        }
        var markers = content.Markers?.Select(marker => new InternalMapMarker(marker.Kind, marker.Position, marker.LabelRaw)).ToArray();
        return new InternalMapPdf(document.InternalNameRaw, revision.Version, revision.Status == MapRevisionStatus.Draft,
            content.CanvasWidth, content.CanvasHeight, plots, markers, area, background) { Image = image };
    }

    private static UseCaseException Changed() => new("REPORT_SOURCE_CHANGED", "出力対象が変わりました。一覧や図面を開き直して内容を確認してください。");
}
