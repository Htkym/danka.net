using Danka.NET.Application.Burial;
using Danka.NET.Application.Common;
using Danka.NET.Application.Maps;
using Danka.NET.Application.Security;
using Danka.NET.Domain.Records;
using Zen.Mvvm;

namespace Danka.NET.Presentation.Maps;

public sealed partial class MapEditor
{
    internal Func<Guid, Guid, CancellationToken, Task<bool>>? NavigateToBurialSpaceAsync { get; set; }

    public bool CanOpenLinkedBurialSpace => CanRead && SelectedShape?.Value.BurialSpaceId is not null && NavigateToBurialSpaceAsync is not null;

    [Command(CanExecute = nameof(CanOpenLinkedBurialSpace))]
    private async Task OpenLinkedBurialSpaceAsync(CancellationToken cancellationToken)
    {
        var shape = SelectedShape?.Value;
        var navigate = NavigateToBurialSpaceAsync;
        if (shape?.BurialSpaceId is not { } spaceId || navigate is null) return;
        await navigate(shape.ShapeId, spaceId, cancellationToken);
    }

    internal sealed record PublishedTargetPreparation(Guid BurialSpaceId, PublishedMapTarget Target, MapDocumentDetails Document,
        MapRevisionSummary Summary, MapRevisionDetails Details, IReadOnlyList<BurialSiteDetails> Sites, BurialSiteDetails Site,
        IReadOnlyList<MapDocumentDetails> Documents, IReadOnlyList<MapDiagnostic> Diagnostics,
        IReadOnlyList<LocationDetails> Locations, IReadOnlyList<BurialSpaceDetails> Spaces);

    public async Task<bool> OpenPublishedTargetAsync(Guid burialSpaceId, PublishedMapTarget target, CancellationToken cancellationToken = default)
    {
        var prepared = await PreparePublishedTargetAsync(burialSpaceId, target, cancellationToken);
        return await OpenPreparedPublishedTargetAsync(prepared, cancellationToken);
    }

    internal async Task<PublishedTargetPreparation> PreparePublishedTargetAsync(Guid burialSpaceId, PublishedMapTarget target, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (burialSpaceId == Guid.Empty || target.DocumentId == Guid.Empty || target.PublishedRevisionId == Guid.Empty || target.ShapeId == Guid.Empty)
            throw TargetChanged();

        PublishedTargetPreparation? prepared = null;
        await RunAsync(Permission.Read, async (_, token) =>
        {
            var latest = await Application.SendAsync(new GetPublishedMapTargets(burialSpaceId), token);
            if (latest.State != PublishedMapTargetState.Found || !latest.Targets.Contains(target)) throw TargetChanged();

            var document = await Application.SendAsync(new GetMapDocument(target.DocumentId), token);
            if (document is null || document.InternalNameRaw != target.InternalNameRaw || document.PublishedRevisionId != target.PublishedRevisionId)
                throw TargetChanged();
            var summary = document.Versions.SingleOrDefault(value => value.Id == target.PublishedRevisionId && value.Status == MapRevisionStatus.Published);
            if (summary is null) throw TargetChanged();
            var details = await Application.SendAsync(new GetMapRevision(summary.Id), token);
            if (details is null || details.MapDocumentId != document.Id || details.Status != MapRevisionStatus.Published) throw TargetChanged();
            var shape = details.Content.Shapes.SingleOrDefault(value => value.ShapeId == target.ShapeId);
            if (shape?.BurialSpaceId != burialSpaceId) throw TargetChanged();

            var sites = await Application.SendAsync(new GetBurialSites(), token);
            var site = sites.SingleOrDefault(value => value.Id == document.BurialSiteId);
            if (site is null) throw TargetChanged();
            var documents = await Application.SendAsync(new GetMaps(site.Id), token);
            var diagnostics = await Application.SendAsync(new GetMapDiagnostics(details.Id), token);
            var references = await ReadReferencesAsync(site.Id, details.Content.Shapes, token);
            if (!references.Item2.Any(value => value.Id == burialSpaceId)) throw TargetChanged();
            prepared = new(burialSpaceId, target, document, summary, details, sites, site, documents, diagnostics, references.Item1, references.Item2);
        }, cancellationToken);
        return prepared ?? throw TargetChanged();
    }

    internal async Task<bool> OpenPreparedPublishedTargetAsync(PublishedTargetPreparation prepared, CancellationToken cancellationToken)
    {
        if (!await CanLeaveAsync(cancellationToken)) return false;
        await RunAsync(Permission.Read, async (lease, token) =>
        {
            var latest = await Application.SendAsync(new GetPublishedMapTargets(prepared.BurialSpaceId), token);
            if (latest.State != PublishedMapTargetState.Found || !latest.Targets.Contains(prepared.Target)) throw TargetChanged();
            var document = await Application.SendAsync(new GetMapDocument(prepared.Target.DocumentId), token);
            if (document?.PublishedRevisionId != prepared.Target.PublishedRevisionId || document.Revision != prepared.Document.Revision)
                throw TargetChanged();
            Apply(lease, () =>
            {
                Replace(Sites, prepared.Sites);
                SelectedSite = prepared.Site;
                Replace(Documents, prepared.Documents);
                if (!Documents.Any(value => value.Id == prepared.Document.Id)) Documents.Add(prepared.Document);
                Load(prepared.Document, prepared.Summary, prepared.Details, prepared.Diagnostics, prepared.Locations, prepared.Spaces);
                SelectedShape = Shapes.Single(value => value.Value.ShapeId == prepared.Target.ShapeId);
                StatusText = "公開地図で選択した区画を強調しています。";
            });
        }, cancellationToken);
        return true;
    }

    private static UseCaseException TargetChanged() => new("MAP_TARGET_CHANGED", "公開地図の対象が変更されています。区画から選び直してください。");
}
