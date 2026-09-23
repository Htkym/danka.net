using System.Collections.ObjectModel;
using System.ComponentModel;
using Danka.NET.Application.Burial;
using Danka.NET.Application.Common;
using Danka.NET.Application.Generated;
using Danka.NET.Application.Maps;
using Danka.NET.Application.Security;
using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Common;
using Danka.NET.Domain.Maps;
using Danka.NET.Domain.Records;
using Zen.Mvvm;

namespace Danka.NET.Presentation.Maps;

[ViewModel]
public sealed partial class MapEditor : WorkspaceEditor
{
    private const int PageSize = 100;
    private static readonly PropertyChangedEventArgs HasDraftChanged = new(nameof(HasDraft));
    private static readonly PropertyChangedEventArgs CanEditDraftChanged = new(nameof(CanEditDraft));
    private static readonly PropertyChangedEventArgs CanPublishChanged = new(nameof(CanPublish));
    private static readonly PropertyChangedEventArgs CanVerifyChanged = new(nameof(CanVerify));
    private static readonly PropertyChangedEventArgs CanUndoChanged = new(nameof(CanUndo));
    private static readonly PropertyChangedEventArgs CanRedoChanged = new(nameof(CanRedo));
    private static readonly PropertyChangedEventArgs IsReadOnlyChanged = new(nameof(IsReadOnly));
    private static readonly PropertyChangedEventArgs PendingSaveChanged = new(nameof(HasPendingSave));
    private static readonly PropertyChangedEventArgs CanCreateDraftChanged = new(nameof(CanCreateDraft));

    private MapEditHistory? history;
    private IReadOnlyList<MapShapeDraft> baselineShapes = [];
    private Guid documentId;
    private long documentRevision;
    private Guid revisionId;
    private long revision;
    private Guid? baseRevisionId;
    private string baselineName = string.Empty;
    private double baselineCanvasWidth;
    private double baselineCanvasHeight;
    private MapBackgroundInput? internalBackground;
    private MapBackgroundInput? visitorBackground;
    private Guid? visitorBackgroundApprovalId;
    private MapBackgroundInput? baselineInternalBackground;
    private MapBackgroundInput? baselineVisitorBackground;
    private Guid? baselineVisitorBackgroundApprovalId;
    private SaveMapDraft? pendingSave;
    private bool saveRequiresConfirmation;
    private bool isNewDraft;
    private Guid dragShapeId;
    private MapRectangle dragBounds;
    private MapPoint dragStart;
    private bool dragResizes;
    private bool mapEditorActive;
    private Guid retainedSiteId;
    private MapRevisionSummary? retainedVersion;
    private Guid retainedOwnerId;
    private readonly Dictionary<Guid, LocationDetails> locations = [];
    private readonly Dictionary<Guid, BurialSpaceDetails> knownSpaces = [];

    private readonly IWorkspaceFileInteraction files;

    public MapEditor(IZendiator application, IAuthenticationSession session, IDispatcher dispatcher, IWorkspaceInteraction interaction, IWorkspaceFileInteraction files)
        : base(application, session, dispatcher, interaction)
    {
        this.files = files;
        Sites = [];
        Documents = [];
        Versions = [];
        Shapes = [];
        BurialSpaces = [];
        Diagnostics = [];
        PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(SelectedShape))
                foreach (var shape in Shapes) shape.SetSelected(ReferenceEquals(shape, SelectedShape));
        };
        ClearDraft();
    }

    public override string Title => "墓地区画図";
    protected override Permission WritePermission => Permission.EditDraftMap;
    public ObservableCollection<BurialSiteDetails> Sites { get; }
    public ObservableCollection<MapDocumentDetails> Documents { get; }
    public ObservableCollection<MapRevisionSummary> Versions { get; }
    public ObservableCollection<MapShapeEditor> Shapes { get; }
    public ObservableCollection<BurialSpaceDetails> BurialSpaces { get; }
    public ObservableCollection<MapDiagnostic> Diagnostics { get; }

    [Observable] public partial BurialSiteDetails? SelectedSite { get; private set; }
    [Observable, Notify(nameof(CanExportVisitorGuide))] public partial MapDocumentDetails? SelectedDocument { get; private set; }
    [Observable, Notify(nameof(CanEditDraft)), Notify(nameof(CanPublish)), Notify(nameof(IsReadOnly)), Notify(nameof(CanApproveVisitorBackground)), Notify(nameof(CanExportVisitorGuide))] public partial MapRevisionSummary? SelectedVersion { get; private set; }
    [Observable, Notify(nameof(CanVerify)), Notify(nameof(CanExportVisitorGuide)), Notify(nameof(CanOpenLinkedBurialSpace)), NotifyCanExecuteFor(nameof(OpenLinkedBurialSpaceCommand))] public partial MapShapeEditor? SelectedShape { get; private set; }
    [Observable] public partial BurialSpaceDetails? SelectedBurialSpace { get; set; }
    [Observable, Notify(nameof(HasDraft)), Notify(nameof(CanPublish))] public partial string InternalName { get; set; }
    [Observable, Notify(nameof(HasDraft)), Notify(nameof(CanPublish))] public partial double CanvasWidth { get; set; }
    [Observable, Notify(nameof(HasDraft)), Notify(nameof(CanPublish))] public partial double CanvasHeight { get; set; }
    [Observable, Notify(nameof(HasDraft)), Notify(nameof(CanPublish)), Notify(nameof(CanVerify))] public partial string Reason { get; set; }
    [Observable] public partial string BurialSpaceSearch { get; set; }
    [Observable] public partial int BurialSpaceSkip { get; private set; }
    [Observable] public partial VerificationStatus VerificationResult { get; set; }
    [Observable] public partial double Zoom { get; private set; }
    [Observable] public partial double PanX { get; private set; }
    [Observable] public partial double PanY { get; private set; }
    [Observable, Notify(nameof(CanEditDraft))] public partial bool IsEditing { get; private set; }

    public bool IsReadOnly => IsEditing && SelectedVersion is { Status: not MapRevisionStatus.Draft };
    public bool CanEditDraft => CanWrite && !saveRequiresConfirmation && IsEditing && SelectedVersion is { Status: MapRevisionStatus.Draft };
    public bool CanCreateDraft => CanWrite && !saveRequiresConfirmation;
    public bool HasPendingSave => saveRequiresConfirmation;
    public bool CanPublish => CanRead && !HasDraft && SelectedVersion is { Status: MapRevisionStatus.Draft }
        && Session.Current is { } user && RolePermissions.Allows(user.Role, Permission.PublishMap);
    public bool CanVerify => CanEditDraft && !isNewDraft && revision > 0 && SelectedShape?.Value.BurialSpaceId is not null && !string.IsNullOrWhiteSpace(Reason);
    public bool CanUndo => CanEditDraft && history?.CanUndo == true;
    public bool CanRedo => CanEditDraft && history?.CanRedo == true;
    public override bool HasDraft => IsEditing && (InternalName != baselineName || CanvasWidth != baselineCanvasWidth || CanvasHeight != baselineCanvasHeight
        || isNewDraft || !Equals(internalBackground, baselineInternalBackground) || !Equals(visitorBackground, baselineVisitorBackground)
        || visitorBackgroundApprovalId != baselineVisitorBackgroundApprovalId
        || !CurrentShapes().SequenceEqual(baselineShapes) || !string.IsNullOrEmpty(Reason) || pendingImageImport is not null);

    protected override ValueTask OnActivatedAsync(ActivationScope scope, CancellationToken cancellationToken)
    {
        mapEditorActive = true;
        if (Session.Current is { } user && retainedOwnerId != Guid.Empty && retainedOwnerId != user.UserId) ClearDraft();
        return base.OnActivatedAsync(scope, cancellationToken);
    }

    protected override ValueTask OnDeactivatedAsync()
    {
        mapEditorActive = false;
        NotifyMediaCommands();
        return base.OnDeactivatedAsync();
    }

    protected override async Task RefreshCoreAsync(SessionLease lease, CancellationToken cancellationToken)
    {
        var sites = await Application.SendAsync(new GetBurialSites(), cancellationToken);
        var requestedSiteId = SelectedSite?.Id ?? retainedSiteId;
        var site = requestedSiteId != Guid.Empty && sites.FirstOrDefault(value => value.Id == requestedSiteId) is { } retained
            ? retained : IsEditing && HasDraft ? null : sites.FirstOrDefault();
        var documents = site is null ? Array.Empty<MapDocumentDetails>()
            : await Application.SendAsync(new GetMaps(site.Id), cancellationToken);
        var document = !isNewDraft && documentId != Guid.Empty
            ? await Application.SendAsync(new GetMapDocument(documentId), cancellationToken) : null;
        var details = revisionId == Guid.Empty ? null : await Application.SendAsync(new GetMapRevision(revisionId), cancellationToken);
        var diagnostics = details is null ? Array.Empty<MapDiagnostic>() : await Application.SendAsync(new GetMapDiagnostics(details.Id), cancellationToken);
        var references = site is null ? (Array.Empty<LocationDetails>(), Array.Empty<BurialSpaceDetails>())
            : await ReadReferencesAsync(site.Id, IsEditing && HasDraft ? CurrentShapes() : details?.Content.Shapes ?? [], cancellationToken);
        Apply(lease, () =>
        {
            Replace(Sites, sites); SelectedSite = site;
            Replace(Documents, documents);
            if (document is not null && !Documents.Any(value => value.Id == document.Id)) Documents.Add(document);
            RememberReferences(references.Item1, references.Item2);
            if (IsEditing && HasDraft)
            {
                SelectedDocument = document;
                Replace(Versions, document?.Versions ?? []);
                if (retainedVersion is { } value && !Versions.Any(version => version.Id == value.Id)) Versions.Add(value);
                SelectedVersion = retainedVersion;
                ReplaceShapes(CurrentShapes());
                Replace(Diagnostics, diagnostics);
                StatusText = "未保存の地図入力を復元しました。";
            }
            else if (document is not null && details is not null)
                Load(document, document.Versions.SingleOrDefault(value => value.Id == details.Id), details, diagnostics, references.Item1, references.Item2);
            else { Replace(Diagnostics, diagnostics); StatusText = $"{documents.Count} 件の地図文書を表示しています。"; }
        });
    }

    protected override async Task SaveCoreAsync(SessionLease lease, CancellationToken cancellationToken)
    {
        if (pendingImageImport is not null)
            throw new UseCaseException("MAP_IMAGE_IMPORT_PENDING", "画像の取込結果を適用するため、同じ背景の取込をもう一度実行するか、入力を破棄してください。");
        var request = GetSaveRequest();
        var retryingUnknownCommit = saveRequiresConfirmation;
        SetSaveRequiresConfirmation(true);
        MapSaveResult result;
        try { result = await Application.SendAsync(request, cancellationToken); }
        catch (UseCaseException) { if (!retryingUnknownCommit) ClearFailedSave(request); throw; }
        await ReloadAfterMutationAsync(lease, result, cancellationToken);
        Apply(lease, () =>
        {
            pendingSave = null;
            SetSaveRequiresConfirmation(false);
            StatusText = "地図の下書きを保存しました。";
        });
    }

    public async Task<bool> ReloadAfterDiscardingDraftAsync(CancellationToken cancellationToken = default)
    {
        if (!await CanLeaveAsync(cancellationToken)) return false;
        await RefreshAsync(cancellationToken);
        return true;
    }

    protected override void ClearDraft()
    {
        ClearMapDraft();
        SelectedSite = null;
        retainedSiteId = Guid.Empty; retainedVersion = null; retainedOwnerId = Guid.Empty; locations.Clear(); knownSpaces.Clear();
    }

    protected override void ClearPrivateLists()
    {
        Sites.Clear(); Documents.Clear(); Versions.Clear(); Shapes.Clear(); BurialSpaces.Clear(); Diagnostics.Clear(); locations.Clear(); knownSpaces.Clear();
        SelectedSite = null; SelectedDocument = null; SelectedVersion = null; SelectedBurialSpace = null; SelectedShape = null;
        NotifyMediaCommands();
    }

    public async Task<bool> SelectSiteAsync(BurialSiteDetails? site, CancellationToken cancellationToken = default)
    {
        if (site?.Id == SelectedSite?.Id) return true;
        if (!await CanLeaveAsync(cancellationToken)) return false;
        await RunAsync(Permission.Read, async (lease, token) =>
        {
            var documents = site is null ? Array.Empty<MapDocumentDetails>() : await Application.SendAsync(new GetMaps(site.Id), token);
            Apply(lease, () =>
            {
                SelectedSite = site; retainedSiteId = site?.Id ?? Guid.Empty; retainedVersion = null; locations.Clear(); knownSpaces.Clear(); Replace(Documents, documents); ClearMapDraft();
                StatusText = site is null ? string.Empty : $"{documents.Count} 件の地図文書を表示しています。";
            });
        }, cancellationToken);
        return true;
    }

    public async Task<bool> SelectDocumentAsync(MapDocumentDetails? document, CancellationToken cancellationToken = default)
    {
        if (document?.Id == SelectedDocument?.Id) return true;
        if (!await CanLeaveAsync(cancellationToken)) return false;
        await RunAsync(Permission.Read, async (lease, token) =>
        {
            document = document is null ? null : await Application.SendAsync(new GetMapDocument(document.Id), token);
            var summary = PreferredVersion(document);
            var details = summary is null ? null : await Application.SendAsync(new GetMapRevision(summary.Id), token);
            var diagnostics = details is null ? Array.Empty<MapDiagnostic>() : await Application.SendAsync(new GetMapDiagnostics(details.Id), token);
            var references = document is null ? (Array.Empty<LocationDetails>(), Array.Empty<BurialSpaceDetails>()) : await ReadReferencesAsync(document.BurialSiteId, details?.Content.Shapes ?? [], token);
            Apply(lease, () => Load(document, summary, details, diagnostics, references.Item1, references.Item2));
        }, cancellationToken);
        return true;
    }

    public async Task<bool> SelectVersionAsync(MapRevisionSummary? version, CancellationToken cancellationToken = default)
    {
        if (version?.Id == SelectedVersion?.Id) return true;
        if (!await CanLeaveAsync(cancellationToken)) return false;
        await RunAsync(Permission.Read, async (lease, token) =>
        {
            var document = SelectedDocument is null ? null : await Application.SendAsync(new GetMapDocument(SelectedDocument.Id), token);
            var selected = version is null || document is null ? null : document.Versions.SingleOrDefault(value => value.Id == version.Id);
            var details = selected is null ? null : await Application.SendAsync(new GetMapRevision(selected.Id), token);
            var diagnostics = details is null ? Array.Empty<MapDiagnostic>() : await Application.SendAsync(new GetMapDiagnostics(details.Id), token);
            var references = document is null ? (Array.Empty<LocationDetails>(), Array.Empty<BurialSpaceDetails>()) : await ReadReferencesAsync(document.BurialSiteId, details?.Content.Shapes ?? [], token);
            Apply(lease, () => Load(document, selected, details, diagnostics, references.Item1, references.Item2));
        }, cancellationToken);
        return true;
    }

    [Command(CanExecute = nameof(CanCreateDraft))]
    private async Task NewBlankMapAsync(CancellationToken cancellationToken)
    {
        if (!await CanLeaveAsync(cancellationToken)) return;
        await RunAsync(WritePermission, (lease, _) =>
        {
            Apply(lease, () =>
            {
                if (SelectedSite is null) throw new UseCaseException("MAP_SITE_REQUIRED", "地図を作成する施設を選択してください。");
                ClearMapDraft();
                documentId = Guid.NewGuid(); revisionId = Guid.NewGuid();
                SelectedDocument = null; SelectedVersion = new(revisionId, 0, 1, MapRevisionStatus.Draft);
                IsEditing = true; isNewDraft = true; InternalName = "新しい地図"; SetHistory(1000, 700, []);
                retainedSiteId = SelectedSite.Id; retainedVersion = SelectedVersion; retainedOwnerId = lease.User.UserId; CaptureBaseline();
                StatusText = "新しい地図を入力してください。";
            });
            return Task.CompletedTask;
        }, cancellationToken);
    }

    [Command(CanExecute = nameof(CanCreateDraft))]
    private async Task NewDraftFromVersionAsync(CancellationToken cancellationToken)
    {
        if (SelectedDocument is null || SelectedVersion is null || SelectedVersion.Status == MapRevisionStatus.Draft)
            throw new UseCaseException("MAP_VERSION_REQUIRED", "公開済みまたは過去版を選択してください。");
        if (!await CanLeaveAsync(cancellationToken)) return;
        var document = SelectedDocument;
        var sourceVersion = SelectedVersion;
        await RunAsync(WritePermission, async (lease, token) =>
        {
            var source = await Application.SendAsync(new GetMapRevision(sourceVersion.Id), token)
                ?? throw new UseCaseException("MAP_REVISION_NOT_FOUND", "複製元の地図版を読み込めませんでした。");
            Apply(lease, () =>
            {
                ClearMapDraft();
                documentId = document.Id; documentRevision = document.Revision; revisionId = Guid.NewGuid(); revision = 0; baseRevisionId = source.Id;
                SelectedDocument = document; Replace(Versions, document.Versions);
                SelectedVersion = new(revisionId, 0, (document.Versions.Count == 0 ? 0 : document.Versions.Max(value => value.Version)) + 1, MapRevisionStatus.Draft);
                IsEditing = true; isNewDraft = true; InternalName = document.InternalNameRaw; internalBackground = source.Content.InternalBackground;
                visitorBackground = source.Content.VisitorBackground; visitorBackgroundApprovalId = source.Content.VisitorBackgroundApprovalId;
                SetHistory(source.Content.CanvasWidth, source.Content.CanvasHeight, source.Content.Shapes);
                NotifyBackgroundState();
                retainedSiteId = document.BurialSiteId; retainedVersion = SelectedVersion; retainedOwnerId = lease.User.UserId; CaptureBaseline(); StatusText = "選択した版から下書きを作成しました。図形の識別子は保持されています。";
            });
        }, cancellationToken);
    }

    [Command(CanExecute = nameof(CanEditDraft))]
    private Task AddRectangleAsync(CancellationToken cancellationToken) => RunAsync(WritePermission, (lease, _) =>
    {
        Apply(lease, () =>
        {
            var width = Math.Min(80, CanvasWidth); var height = Math.Min(50, CanvasHeight);
            ApplyHistory(CurrentShapes().Append(new MapShapeDraft(Guid.NewGuid(), new(0, 0, width, height), null, null, CurrentShapes().Count)));
            SelectedShape = Shapes.LastOrDefault();
        });
        return Task.CompletedTask;
    }, cancellationToken);

    [Command(CanExecute = nameof(CanEditDraft))]
    private Task DuplicateSelectedAsync(CancellationToken cancellationToken) => RunAsync(WritePermission, (lease, _) =>
    {
        Apply(lease, () =>
        {
            var source = SelectedShape?.Value ?? throw new UseCaseException("MAP_SHAPE_REQUIRED", "複製する図形を選択してください。");
            var duplicateId = Guid.NewGuid();
            history!.Duplicate(source.ShapeId, duplicateId, new(Math.Min(10, CanvasWidth - source.Bounds.X - source.Bounds.Width), Math.Min(10, CanvasHeight - source.Bounds.Y - source.Bounds.Height)));
            ReplaceShapes(history.Current); SelectedShape = Shapes.FirstOrDefault(value => value.Value.ShapeId == duplicateId); NotifyDraftState();
        });
        return Task.CompletedTask;
    }, cancellationToken);

    [Command(CanExecute = nameof(CanEditDraft))]
    private Task DeleteSelectedAsync(CancellationToken cancellationToken) => RunAsync(WritePermission, (lease, _) =>
    {
        Apply(lease, () =>
        {
            var id = SelectedShape?.Value.ShapeId ?? throw new UseCaseException("MAP_SHAPE_REQUIRED", "削除する図形を選択してください。");
            ApplyHistory(CurrentShapes().Where(value => value.ShapeId != id)); SelectedShape = null;
        });
        return Task.CompletedTask;
    }, cancellationToken);

    [Command(CanExecute = nameof(CanUndo))]
    private Task UndoAsync(CancellationToken cancellationToken) => RunAsync(WritePermission, (lease, _) =>
    {
        Apply(lease, () => { if (history!.Undo()) ReplaceShapes(history.Current); NotifyDraftState(); });
        return Task.CompletedTask;
    }, cancellationToken);

    [Command(CanExecute = nameof(CanRedo))]
    private Task RedoAsync(CancellationToken cancellationToken) => RunAsync(WritePermission, (lease, _) =>
    {
        Apply(lease, () => { if (history!.Redo()) ReplaceShapes(history.Current); NotifyDraftState(); });
        return Task.CompletedTask;
    }, cancellationToken);

    [Command(CanExecute = nameof(CanRead))]
    private Task SearchBurialSpacesAsync(CancellationToken cancellationToken) => RunAsync(Permission.Read, async (lease, token) =>
    {
        var siteId = SelectedSite?.Id ?? throw new UseCaseException("MAP_SITE_REQUIRED", "施設を選択してください。");
        var spaces = await Application.SendAsync(new GetBurialSpaces(siteId, Search: BurialSpaceSearch, Skip: 0, Take: PageSize), token);
        var locationRows = await Application.SendAsync(new GetLocations(siteId), token);
        Apply(lease, () => { BurialSpaceSkip = 0; RememberReferences(locationRows, spaces); Replace(BurialSpaces, spaces); SelectedBurialSpace = null; UpdateSpaceLabels(); });
    }, cancellationToken);

    [Command(CanExecute = nameof(CanRead))]
    private Task NextBurialSpacePageAsync(CancellationToken cancellationToken) => RunAsync(Permission.Read, async (lease, token) =>
    {
        var siteId = SelectedSite?.Id ?? throw new UseCaseException("MAP_SITE_REQUIRED", "施設を選択してください。");
        var skip = BurialSpaceSkip + PageSize;
        var spaces = await Application.SendAsync(new GetBurialSpaces(siteId, Search: BurialSpaceSearch, Skip: skip, Take: PageSize), token);
        var locationRows = await Application.SendAsync(new GetLocations(siteId), token);
        Apply(lease, () => { BurialSpaceSkip = skip; RememberReferences(locationRows, spaces); Replace(BurialSpaces, spaces); SelectedBurialSpace = null; UpdateSpaceLabels(); });
    }, cancellationToken);

    [Command(CanExecute = nameof(CanEditDraft))]
    private Task LinkSelectedSpaceAsync(CancellationToken cancellationToken) => RunAsync(WritePermission, async (lease, token) =>
    {
        var shape = SelectedShape?.Value ?? throw new UseCaseException("MAP_SHAPE_REQUIRED", "図形を選択してください。");
        var selected = SelectedBurialSpace ?? throw new UseCaseException("MAP_SPACE_REQUIRED", "紐付ける区画を選択してください。");
        var exact = await Application.SendAsync(new GetBurialSpace(selected.Id), token)
            ?? throw new UseCaseException("MAP_SPACE_INVALID", "選択した区画を読み込めませんでした。");
        if (exact.Input.BurialSiteId != SelectedSite?.Id || exact.IsDeleted) throw new UseCaseException("MAP_SPACE_INVALID", "同じ施設の使用可能な区画を選択してください。");
        var locationRows = await Application.SendAsync(new GetLocations(exact.Input.BurialSiteId), token);
        Apply(lease, () => { RememberReferences(locationRows, [exact]); CommitShape(shape with { BurialSpaceId = exact.Id, VerificationRecordId = null }); UpdateSpaceLabels(); });
    }, cancellationToken);

    [Command(CanExecute = nameof(CanEditDraft))]
    private Task UnlinkSelectedSpaceAsync(CancellationToken cancellationToken) => RunAsync(WritePermission, (lease, _) =>
    {
        Apply(lease, () =>
        {
            var shape = SelectedShape?.Value ?? throw new UseCaseException("MAP_SHAPE_REQUIRED", "図形を選択してください。");
            CommitShape(shape with { BurialSpaceId = null, VerificationRecordId = null });
        });
        return Task.CompletedTask;
    }, cancellationToken);

    [Command(CanExecute = nameof(CanVerify))]
    private Task VerifySelectedAsync(CancellationToken cancellationToken) => RunAsync(WritePermission, async (lease, token) =>
    {
        var shape = SelectedShape?.Value ?? throw new UseCaseException("MAP_SHAPE_REQUIRED", "図形を選択してください。");
        var result = await Application.SendAsync(new VerifyMapShape(Guid.NewGuid(), revisionId, revision, shape.ShapeId, VerificationResult, Reason), token);
        await ReloadAfterMutationAsync(lease, result, token);
        Apply(lease, () => StatusText = VerificationResult == VerificationStatus.Confirmed ? "図形を確認済みにしました。" : "図形を要確認にしました。");
    }, cancellationToken);

    public Task PublishMapAsync(CancellationToken cancellationToken = default) => RunAsync(Permission.PublishMap, async (lease, token) =>
    {
        if (!CanPublish) throw new UseCaseException("MAP_PUBLISH_NOT_READY", "未保存の変更を保存し、下書き版を選択してから公開してください。");
        var result = await Application.SendAsync(new PublishMap(Guid.NewGuid(), revisionId, revision, Reason), token);
        await ReloadAfterMutationAsync(lease, result, token);
        Apply(lease, () => StatusText = "地図を公開しました。診断結果を確認してください。");
    }, cancellationToken);

    public void SelectShape(MapShapeEditor? shape) => SelectedShape = shape;

    public void BeginDrag(MapShapeEditor shape, MapPoint screen, bool resize)
    {
        if (!CanRead || !Shapes.Contains(shape)) return;
        SelectedShape = shape;
        if (!CanEditDraft || history is null) return;
        dragShapeId = shape.Value.ShapeId; dragBounds = shape.Value.Bounds; dragStart = Viewport.ToLocal(screen); dragResizes = resize;
    }

    public void UpdateDrag(MapPoint screen)
    {
        if (dragShapeId == Guid.Empty || SelectedShape?.Value.ShapeId != dragShapeId) return;
        var local = Viewport.ToLocal(screen); var dx = local.X - dragStart.X; var dy = local.Y - dragStart.Y;
        var bounds = dragResizes
            ? Clamp(new(dragBounds.X, dragBounds.Y, Math.Max(1, dragBounds.Width + dx), Math.Max(1, dragBounds.Height + dy)))
            : Clamp(new(dragBounds.X + dx, dragBounds.Y + dy, dragBounds.Width, dragBounds.Height));
        SelectedShape.Load(SelectedShape.Value with { Bounds = bounds }, SpaceName(SelectedShape.Value.BurialSpaceId));
    }

    public void EndDrag()
    {
        if (dragShapeId == Guid.Empty) return;
        var value = SelectedShape?.Value;
        dragShapeId = Guid.Empty;
        if (value is not null) CommitShape(value);
    }

    public void CancelDrag()
    {
        if (dragShapeId == Guid.Empty || history is null) return;
        var original = history.Current.FirstOrDefault(value => value.ShapeId == dragShapeId);
        if (original is not null) SelectedShape?.Load(original, SpaceName(original.BurialSpaceId));
        dragShapeId = Guid.Empty;
    }

    public bool TryUpdateSelectedBounds(double? x = null, double? y = null, double? width = null, double? height = null)
    {
        if (!CanEditDraft || SelectedShape is not { } selected) return false;
        var bounds = selected.Value.Bounds;
        var next = new MapRectangle(x ?? bounds.X, y ?? bounds.Y, width ?? bounds.Width, height ?? bounds.Height);
        if (next == bounds) return true;
        if (next.Validate(CanvasWidth, CanvasHeight).Count != 0) return GeometryError("図形がキャンバスの範囲内に収まる値を入力してください。");
        CommitShape(selected.Value with { Bounds = next });
        ErrorText = string.Empty;
        return true;
    }

    public bool TryUpdateCanvasSize(double? width = null, double? height = null)
    {
        if (!CanEditDraft) return false;
        var nextWidth = width ?? CanvasWidth; var nextHeight = height ?? CanvasHeight;
        if (nextWidth == CanvasWidth && nextHeight == CanvasHeight) return true;
        if (!double.IsFinite(nextWidth) || nextWidth <= 0 || !double.IsFinite(nextHeight) || nextHeight <= 0
            || CurrentShapes().Any(shape => shape.Bounds.Validate(nextWidth, nextHeight).Count != 0))
            return GeometryError("キャンバスを縮小する前に、すべての図形が新しい範囲内に収まるよう調整してください。");
        try
        {
            var next = new MapEditHistory(nextWidth, nextHeight, CurrentShapes());
            CanvasWidth = nextWidth; CanvasHeight = nextHeight; history = next; ReplaceShapes(next.Current); ErrorText = string.Empty; NotifyDraftState();
            return true;
        }
        catch (DomainValidationException) { return GeometryError("キャンバスの大きさを確認してください。"); }
    }

    public void FitToViewport(double width, double height)
    {
        if (width <= 0 || height <= 0 || CanvasWidth <= 0 || CanvasHeight <= 0) return;
        Zoom = Math.Clamp(Math.Min(width / CanvasWidth, height / CanvasHeight) * 0.9, 0.1, 4);
        PanX = (width - CanvasWidth * Zoom) / 2; PanY = (height - CanvasHeight * Zoom) / 2;
    }

    public void PanBy(double x, double y) { PanX += x; PanY += y; }
    public void ZoomBy(double factor, MapPoint anchor)
    {
        var before = Viewport.ToLocal(anchor); Zoom = Math.Clamp(Zoom * factor, 0.1, 4);
        PanX = anchor.X - before.X * Zoom; PanY = anchor.Y - before.Y * Zoom;
    }

    private MapViewport Viewport => new(Zoom, new(PanX, PanY));
    private IReadOnlyList<MapShapeDraft> CurrentShapes() => history?.Current ?? [];
    private MapRevisionSummary? PreferredVersion(MapDocumentDetails? document) => document?.Versions.FirstOrDefault(value => value.Status == MapRevisionStatus.Draft)
        ?? document?.Versions.FirstOrDefault(value => value.Id == document.PublishedRevisionId) ?? document?.Versions.OrderByDescending(value => value.Version).FirstOrDefault();

    private void Load(MapDocumentDetails? document, MapRevisionSummary? summary, MapRevisionDetails? details, IReadOnlyList<MapDiagnostic> diagnostics,
        IReadOnlyList<LocationDetails> locationRows, IReadOnlyList<BurialSpaceDetails> linkedSpaces)
    {
        ClearMapDraft(); RememberReferences(locationRows, linkedSpaces); SelectedDocument = document; Replace(Versions, document?.Versions ?? []); SelectedVersion = summary; Replace(Diagnostics, diagnostics);
        if (document is null || summary is null || details is null) { StatusText = "地図版を選択してください。"; return; }
        documentId = document.Id; documentRevision = document.Revision; revisionId = details.Id; revision = details.Revision; baseRevisionId = details.BaseRevisionId;
        IsEditing = true; InternalName = document.InternalNameRaw; internalBackground = details.Content.InternalBackground;
        visitorBackground = details.Content.VisitorBackground; visitorBackgroundApprovalId = details.Content.VisitorBackgroundApprovalId;
        SetHistory(details.Content.CanvasWidth, details.Content.CanvasHeight, details.Content.Shapes); CaptureBaseline();
        NotifyBackgroundState();
        retainedSiteId = document.BurialSiteId; retainedVersion = summary; retainedOwnerId = Session.Current?.UserId ?? retainedOwnerId;
        StatusText = summary.Status == MapRevisionStatus.Draft ? "下書きを編集中です。" : "公開済みまたは過去版は読み取り専用です。";
    }

    private async Task ReloadAfterMutationAsync(SessionLease lease, MapSaveResult result, CancellationToken token)
    {
        var details = await Application.SendAsync(new GetMapRevision(result.RevisionId), token)
            ?? throw new UseCaseException("MAP_REVISION_NOT_FOUND", "保存結果を読み直せませんでした。もう一度更新してください。");
        var document = await Application.SendAsync(new GetMapDocument(result.DocumentId), token)
            ?? throw new UseCaseException("MAP_DOCUMENT_NOT_FOUND", "保存した地図文書を読み直せませんでした。もう一度更新してください。");
        var documents = await Application.SendAsync(new GetMaps(document.BurialSiteId), token);
        var summary = document.Versions.SingleOrDefault(value => value.Id == result.RevisionId)
            ?? throw new UseCaseException("MAP_REVISION_NOT_FOUND", "保存した地図版を読み直せませんでした。もう一度更新してください。");
        var diagnostics = await Application.SendAsync(new GetMapDiagnostics(result.RevisionId), token);
        var references = await ReadReferencesAsync(document.BurialSiteId, details.Content.Shapes, token);
        Apply(lease, () =>
        {
            Replace(Documents, documents);
            if (!Documents.Any(value => value.Id == document.Id)) Documents.Add(document);
            Load(document, summary, details, diagnostics, references.Item1, references.Item2);
        });
    }

    private SaveMapDraft GetSaveRequest()
    {
        var siteId = SelectedSite?.Id ?? throw new UseCaseException("MAP_SITE_REQUIRED", "施設を選択してください。");
        var content = new MapDraftInput(CanvasWidth, CanvasHeight, CurrentShapes(), internalBackground, visitorBackground, visitorBackgroundApprovalId);
        var reason = NullIfEmpty(Reason);
        if (pendingSave is { } request && request.DocumentId == documentId && request.ExpectedDocumentRevision == documentRevision && request.RevisionId == revisionId
            && request.ExpectedRevision == revision && request.BurialSiteId == siteId && request.InternalNameRaw == InternalName && request.Content == content
            && request.BaseRevisionId == baseRevisionId && request.Reason == reason) return request;
        if (saveRequiresConfirmation) throw new UseCaseException("SAVE_CONFIRMATION_REQUIRED", "前の保存結果を確認中です。入力を変更せず保存をもう一度実行するか、入力を破棄して再読み込みしてください。");
        return pendingSave = new SaveMapDraft(Guid.NewGuid(), documentId, documentRevision, revisionId, revision, siteId, InternalName, content, baseRevisionId, reason);
    }

    private void ClearFailedSave(SaveMapDraft request)
    {
        if (pendingSave != request) return;
        pendingSave = null; SetSaveRequiresConfirmation(false);
    }

    private void ClearMapDraft()
    {
        documentId = revisionId = Guid.Empty; documentRevision = revision = 0; baseRevisionId = null; baselineName = string.Empty; baselineCanvasWidth = baselineCanvasHeight = 0;
        internalBackground = visitorBackground = baselineInternalBackground = baselineVisitorBackground = null; visitorBackgroundApprovalId = baselineVisitorBackgroundApprovalId = null;
        ClearPendingImageImport();
        pendingSave = null; saveRequiresConfirmation = false; isNewDraft = false;
        BackgroundDisplayIndex = 0; IncludeApprovedVisitorBackground = IncludeGuideEntrance = IncludeGuideArrow = false; VisitorApprovalReason = string.Empty;
        entrance = arrowStart = arrowEnd = default;
        NotifyGuidePoint(0); NotifyGuidePoint(1); NotifyGuidePoint(2);
        InternalName = Reason = BurialSpaceSearch = string.Empty; CanvasWidth = 1000; CanvasHeight = 700; VerificationResult = VerificationStatus.Confirmed;
        Zoom = 1; PanX = PanY = 0; IsEditing = false; SelectedDocument = null; SelectedVersion = null; SelectedShape = null; SelectedBurialSpace = null; BurialSpaceSkip = 0;
        SetHistory(CanvasWidth, CanvasHeight, []); Versions.Clear(); BurialSpaces.Clear(); Diagnostics.Clear(); NotifyBackgroundState(); NotifyDraftState();
    }

    private void SetHistory(double width, double height, IEnumerable<MapShapeDraft> shapes)
    {
        CanvasWidth = width; CanvasHeight = height; history = new MapEditHistory(width, height, shapes); ReplaceShapes(history.Current); FitToViewport(800, 500);
    }

    private void CaptureBaseline()
    {
        baselineName = InternalName; baselineCanvasWidth = CanvasWidth; baselineCanvasHeight = CanvasHeight;
        baselineInternalBackground = internalBackground; baselineVisitorBackground = visitorBackground; baselineVisitorBackgroundApprovalId = visitorBackgroundApprovalId;
        baselineShapes = CurrentShapes().ToArray(); Reason = string.Empty; NotifyDraftState();
    }

    private void ApplyHistory(IEnumerable<MapShapeDraft> shapes)
    {
        history!.Apply(shapes); ReplaceShapes(history.Current); NotifyDraftState();
    }

    private void CommitShape(MapShapeDraft next)
    {
        ApplyHistory(CurrentShapes().Select(value => value.ShapeId == next.ShapeId ? next : value));
        SelectedShape = Shapes.FirstOrDefault(value => value.Value.ShapeId == next.ShapeId);
    }

    private MapRectangle Clamp(MapRectangle value)
    {
        var width = Math.Clamp(value.Width, 1, CanvasWidth); var height = Math.Clamp(value.Height, 1, CanvasHeight);
        return new(Math.Clamp(value.X, 0, CanvasWidth - width), Math.Clamp(value.Y, 0, CanvasHeight - height), width, height);
    }

    private void ReplaceShapes(IReadOnlyList<MapShapeDraft> values)
    {
        var selectedId = SelectedShape?.Value.ShapeId;
        Shapes.Clear(); foreach (var value in values.OrderBy(value => value.ZIndex)) Shapes.Add(new(value, SpaceName(value.BurialSpaceId)));
        SelectedShape = selectedId is { } id ? Shapes.FirstOrDefault(value => value.Value.ShapeId == id) : null;
    }

    public string BurialSpaceLabel(BurialSpaceDetails space) => $"{space.Input.CodeRaw} / {LocationPath(space.Input.NumberingScopeNodeId)}";

    private string? SpaceName(Guid? id) => id is { } value && knownSpaces.TryGetValue(value, out var space) ? BurialSpaceLabel(space) : null;
    private void UpdateSpaceLabels() { foreach (var shape in Shapes) shape.SetSpaceLabel(SpaceName(shape.Value.BurialSpaceId)); }

    private async Task<(IReadOnlyList<LocationDetails>, IReadOnlyList<BurialSpaceDetails>)> ReadReferencesAsync(Guid siteId, IEnumerable<MapShapeDraft> shapes, CancellationToken token)
    {
        var locationRows = await Application.SendAsync(new GetLocations(siteId), token);
        var spaces = new List<BurialSpaceDetails>();
        foreach (var id in shapes.Where(value => value.BurialSpaceId is not null).Select(value => value.BurialSpaceId!.Value).Distinct())
            if (await Application.SendAsync(new GetBurialSpace(id), token) is { } space && space.Input.BurialSiteId == siteId) spaces.Add(space);
        return (locationRows, spaces);
    }

    private void RememberReferences(IEnumerable<LocationDetails> locationRows, IEnumerable<BurialSpaceDetails> spaces)
    {
        foreach (var location in locationRows) locations[location.Id] = location;
        foreach (var space in spaces) knownSpaces[space.Id] = space;
    }

    private string LocationPath(Guid id)
    {
        var names = new List<string>();
        var seen = new HashSet<Guid>();
        while (locations.TryGetValue(id, out var location) && seen.Add(id))
        {
            names.Add(location.NameRaw);
            if (location.ParentId is not { } parent) break;
            id = parent;
        }
        names.Reverse();
        return names.Count == 0 ? "場所を読み込めていません" : string.Join(" / ", names);
    }

    private bool GeometryError(string message)
    {
        ErrorText = message;
        return false;
    }
    private static void Replace<T>(ObservableCollection<T> target, IEnumerable<T> values) { target.Clear(); foreach (var value in values) target.Add(value); }
    private static string? NullIfEmpty(string value) => string.IsNullOrEmpty(value) ? null : value;

    private void NotifyDraftState()
    {
        OnPropertyChanged(HasDraftChanged); OnPropertyChanged(CanCreateDraftChanged); OnPropertyChanged(CanEditDraftChanged); OnPropertyChanged(CanPublishChanged); OnPropertyChanged(CanVerifyChanged); OnPropertyChanged(PendingSaveChanged);
        OnPropertyChanged(CanUndoChanged); OnPropertyChanged(CanRedoChanged); OnPropertyChanged(IsReadOnlyChanged); NotifyCommands();
    }

    private void SetSaveRequiresConfirmation(bool value)
    {
        if (saveRequiresConfirmation == value) return;
        saveRequiresConfirmation = value;
        OnPropertyChanged(PendingSaveChanged); OnPropertyChanged(CanCreateDraftChanged); OnPropertyChanged(CanEditDraftChanged); OnPropertyChanged(CanVerifyChanged); OnPropertyChanged(CanApproveVisitorBackgroundChanged);
        NewBlankMapCommand.NotifyCanExecuteChanged(); NewDraftFromVersionCommand.NotifyCanExecuteChanged();
    }

    protected override void NotifyCommands()
    {
        base.NotifyCommands();
        OnPropertyChanged(CanCreateDraftChanged); OnPropertyChanged(CanEditDraftChanged); OnPropertyChanged(CanPublishChanged); OnPropertyChanged(CanVerifyChanged); OnPropertyChanged(CanUndoChanged); OnPropertyChanged(CanRedoChanged); OnPropertyChanged(IsReadOnlyChanged);
        NotifyMediaCommands();
        NewBlankMapCommand.NotifyCanExecuteChanged(); NewDraftFromVersionCommand.NotifyCanExecuteChanged(); AddRectangleCommand.NotifyCanExecuteChanged(); DuplicateSelectedCommand.NotifyCanExecuteChanged();
        DeleteSelectedCommand.NotifyCanExecuteChanged(); UndoCommand.NotifyCanExecuteChanged(); RedoCommand.NotifyCanExecuteChanged(); SearchBurialSpacesCommand.NotifyCanExecuteChanged();
        NextBurialSpacePageCommand.NotifyCanExecuteChanged(); LinkSelectedSpaceCommand.NotifyCanExecuteChanged(); UnlinkSelectedSpaceCommand.NotifyCanExecuteChanged(); VerifySelectedCommand.NotifyCanExecuteChanged();
        OpenLinkedBurialSpaceCommand.NotifyCanExecuteChanged();
    }
}
