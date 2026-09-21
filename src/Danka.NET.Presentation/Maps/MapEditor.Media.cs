using System.ComponentModel;
using System.Security.Cryptography;
using Danka.NET.Application.Assets;
using Danka.NET.Application.Common;
using Danka.NET.Application.Generated;
using Danka.NET.Application.Maps;
using Danka.NET.Application.Security;
using Danka.NET.Domain.Maps;
using Danka.NET.Domain.Records;
using Zen.Mvvm;

namespace Danka.NET.Presentation.Maps;

public sealed partial class MapEditor
{
    private static readonly PropertyChangedEventArgs InternalBackgroundAssetIdChanged = new(nameof(InternalBackgroundAssetId));
    private static readonly PropertyChangedEventArgs VisitorBackgroundAssetIdChanged = new(nameof(VisitorBackgroundAssetId));
    private static readonly PropertyChangedEventArgs InternalBackgroundScaleChanged = new(nameof(InternalBackgroundScale));
    private static readonly PropertyChangedEventArgs InternalBackgroundOffsetXChanged = new(nameof(InternalBackgroundOffsetX));
    private static readonly PropertyChangedEventArgs InternalBackgroundOffsetYChanged = new(nameof(InternalBackgroundOffsetY));
    private static readonly PropertyChangedEventArgs VisitorBackgroundScaleChanged = new(nameof(VisitorBackgroundScale));
    private static readonly PropertyChangedEventArgs VisitorBackgroundOffsetXChanged = new(nameof(VisitorBackgroundOffsetX));
    private static readonly PropertyChangedEventArgs VisitorBackgroundOffsetYChanged = new(nameof(VisitorBackgroundOffsetY));
    private static readonly PropertyChangedEventArgs CanApproveVisitorBackgroundChanged = new(nameof(CanApproveVisitorBackground));
    private static readonly PropertyChangedEventArgs CanExportVisitorGuideChanged = new(nameof(CanExportVisitorGuide));
    private static readonly PropertyChangedEventArgs CanShowBackgroundsChanged = new(nameof(CanShowBackgrounds));
    private static readonly PropertyChangedEventArgs EntranceXChanged = new(nameof(EntranceX));
    private static readonly PropertyChangedEventArgs EntranceYChanged = new(nameof(EntranceY));
    private static readonly PropertyChangedEventArgs ArrowStartXChanged = new(nameof(ArrowStartX));
    private static readonly PropertyChangedEventArgs ArrowStartYChanged = new(nameof(ArrowStartY));
    private static readonly PropertyChangedEventArgs ArrowEndXChanged = new(nameof(ArrowEndX));
    private static readonly PropertyChangedEventArgs ArrowEndYChanged = new(nameof(ArrowEndY));

    private PendingImageImport? pendingImageImport;
    private MapPoint entrance;
    private MapPoint arrowStart;
    private MapPoint arrowEnd;

    [Observable] public partial int BackgroundDisplayIndex { get; set; }
    [Observable] public partial bool IncludeApprovedVisitorBackground { get; set; }
    [Observable] public partial bool IncludeGuideEntrance { get; set; }
    [Observable] public partial bool IncludeGuideArrow { get; set; }
    [Observable, Notify(nameof(CanApproveVisitorBackground))] public partial string VisitorApprovalReason { get; set; }

    public Guid? InternalBackgroundAssetId => internalBackground?.AssetId;
    public Guid? VisitorBackgroundAssetId => visitorBackground?.AssetId;
    public double InternalBackgroundScale => internalBackground?.Scale ?? 1;
    public double InternalBackgroundOffsetX => internalBackground?.OffsetX ?? 0;
    public double InternalBackgroundOffsetY => internalBackground?.OffsetY ?? 0;
    public double VisitorBackgroundScale => visitorBackground?.Scale ?? 1;
    public double VisitorBackgroundOffsetX => visitorBackground?.OffsetX ?? 0;
    public double VisitorBackgroundOffsetY => visitorBackground?.OffsetY ?? 0;
    public bool CanApproveVisitorBackground => CanEditDraft && !HasDraft && visitorBackground is not null && visitorBackgroundApprovalId is null
        && !string.IsNullOrWhiteSpace(VisitorApprovalReason)
        && Session.Current is { } user && RolePermissions.Allows(user.Role, Permission.ApproveVisitorBackground);
    public bool CanShowBackgrounds => mapEditorActive && IsEditing && Session.Current is { } user
        && (retainedOwnerId == Guid.Empty || retainedOwnerId == user.UserId);
    public bool CanExportVisitorGuide => CanRead && SelectedDocument?.PublishedRevisionId == SelectedVersion?.Id
        && SelectedVersion?.Status == MapRevisionStatus.Published && SelectedShape?.Value.BurialSpaceId is not null
        && Session.Current is { } user && RolePermissions.Allows(user.Role, Permission.ExportVisitorGuide);
    public double EntranceX => entrance.X;
    public double EntranceY => entrance.Y;
    public double ArrowStartX => arrowStart.X;
    public double ArrowStartY => arrowStart.Y;
    public double ArrowEndX => arrowEnd.X;
    public double ArrowEndY => arrowEnd.Y;

    public Task ImportInternalBackgroundAsync(CancellationToken cancellationToken = default) => ImportBackgroundAsync(false, cancellationToken);
    public Task ImportVisitorBackgroundAsync(CancellationToken cancellationToken = default) => ImportBackgroundAsync(true, cancellationToken);

    public Task RemoveInternalBackgroundAsync(CancellationToken cancellationToken = default) => SetBackgroundAsync(false, null, cancellationToken);
    public Task RemoveVisitorBackgroundAsync(CancellationToken cancellationToken = default) => SetBackgroundAsync(true, null, cancellationToken);

    public bool TryUpdateBackgroundTransform(bool visitor, double? scale = null, double? offsetX = null, double? offsetY = null)
    {
        if (!IsEditableDraft()) return false;
        var current = visitor ? visitorBackground : internalBackground;
        if (current is null) return GeometryError("先に背景画像を選択してください。");
        var next = new MapBackgroundInput(current.AssetId, scale ?? current.Scale, offsetX ?? current.OffsetX, offsetY ?? current.OffsetY);
        if (!double.IsFinite(next.Scale) || next.Scale <= 0 || !double.IsFinite(next.OffsetX) || !double.IsFinite(next.OffsetY))
            return GeometryError("背景の倍率は正の有限値にし、位置には有限値を入力してください。");
        if (next == current) return true;
        if (visitor) { visitorBackground = next; visitorBackgroundApprovalId = null; }
        else internalBackground = next;
        ErrorText = string.Empty;
        NotifyBackgroundState();
        return true;
    }

    public Task LoadBackgroundAsync(Guid? assetId, Func<MapImageData, CancellationToken, Task> render, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(render);
        if (assetId is not { } id) return Task.CompletedTask;
        return RunAsync(Permission.Read, async (lease, token) =>
        {
            using var image = await Application.SendAsync(new GetMapImage(id), token);
            await render(image, token);
            Apply(lease, static () => { });
        }, cancellationToken);
    }

    public async Task ApproveVisitorBackgroundAsync(string reason, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw new UseCaseException("MAP_APPROVAL_REASON_REQUIRED", "来訪者用背景を承認する理由を入力してください。");
        await RunAsync(Permission.ApproveVisitorBackground, async (lease, token) =>
        {
            if (!IsEditableDraft() || HasDraft || visitorBackground is not { } background || visitorBackgroundApprovalId is not null)
                throw new UseCaseException("MAP_APPROVAL_NOT_READY", "保存済みの下書きで来訪者用背景を確認してから承認してください。");
            var targetDocumentId = documentId;
            var targetRevisionId = revisionId;
            var expectedRevision = revision;
            using var image = await Application.SendAsync(new GetMapImage(background.AssetId), token);
            if (!await files.ConfirmVisitorBackgroundAsync(image.PngBytes, token)) return;
            if (!IsEditableDraft() || HasDraft || documentId != targetDocumentId || revisionId != targetRevisionId || revision != expectedRevision
                || visitorBackground != background || visitorBackgroundApprovalId is not null)
                throw new UseCaseException("MAP_APPROVAL_SOURCE_CHANGED", "確認した背景または下書きが変更されています。もう一度確認してください。");
            Session.EnsureCurrent(lease);
            var result = await Application.SendAsync(new ApproveVisitorBackground(Guid.NewGuid(), targetRevisionId, expectedRevision, reason), token);
            await ReloadAfterMutationAsync(lease, result, token);
            Apply(lease, () => StatusText = "来訪者用背景を承認しました。");
        }, cancellationToken);
    }

    public bool TryUpdateGuidePoint(int point, double? x = null, double? y = null)
    {
        var current = point switch { 0 => entrance, 1 => arrowStart, 2 => arrowEnd, _ => throw new ArgumentOutOfRangeException(nameof(point)) };
        var next = new MapPoint(x ?? current.X, y ?? current.Y);
        if (!double.IsFinite(next.X) || !double.IsFinite(next.Y) || next.X < 0 || next.X > CanvasWidth || next.Y < 0 || next.Y > CanvasHeight)
            return GeometryError("入口と矢印は地図の範囲内に配置してください。");
        if (next == current) return true;
        if (point == 0) entrance = next;
        else if (point == 1) arrowStart = next;
        else arrowEnd = next;
        ErrorText = string.Empty;
        NotifyGuidePoint(point);
        return true;
    }

    public Task ExportVisitorGuideAsync(CancellationToken cancellationToken = default) => RunAsync(Permission.ExportVisitorGuide, async (lease, token) =>
    {
        if (!IsCurrentPublishedSelection() || SelectedShape?.Value is not { BurialSpaceId: not null } selected)
            throw new UseCaseException("GUIDE_INPUT_INVALID", "公開中の地図版で紐付け済みの区画を選択してください。");
        var targetRevisionId = revisionId;
        var targetShapeId = selected.ShapeId;
        var includeBackground = IncludeApprovedVisitorBackground;
        MapPoint? entrancePoint = IncludeGuideEntrance ? entrance : null;
        MapPoint? arrowStartPoint = IncludeGuideArrow ? arrowStart : null;
        MapPoint? arrowEndPoint = IncludeGuideArrow ? arrowEnd : null;
        using var preview = await Application.SendAsync(new PreviewVisitorGuide(targetRevisionId, targetShapeId, includeBackground, entrancePoint, arrowStartPoint, arrowEndPoint), token);
        if (!await files.ConfirmGuideAsync(preview.PdfBytes, token)) return;
        var destination = await files.ChooseOutputPathAsync("visitor-guide.pdf", ".pdf", token);
        if (string.IsNullOrWhiteSpace(destination)) return;
        if (!IsCurrentPublishedSelection() || revisionId != targetRevisionId || SelectedShape?.Value.ShapeId != targetShapeId)
            throw new UseCaseException("GUIDE_SOURCE_CHANGED", "公開地図または選択した区画が変更されています。対象を選び直してください。");
        var result = await Application.SendAsync(new ExportVisitorGuide(targetRevisionId, targetShapeId, destination, includeBackground,
            entrancePoint, arrowStartPoint, arrowEndPoint, GuideConfirmed: true), token);
        Apply(lease, () => StatusText = $"案内PDFを出力しました（{result.BytesWritten:N0} バイト）。");
    }, cancellationToken);

    private async Task ImportBackgroundAsync(bool visitor, CancellationToken cancellationToken)
    {
        await RunAsync(WritePermission, async (lease, token) =>
        {
            if (!IsEditableDraft()) throw new UseCaseException("MAP_DRAFT_READ_ONLY", "下書きを選択してから背景画像を変更してください。");
            var pending = pendingImageImport;
            if (pending is null)
            {
                using var picked = await files.ChooseImageAsync(token);
                if (picked is null) return;
                pending = new PendingImageImport(lease.User.UserId, documentId, revisionId, visitor, picked.Name,
                    visitor ? AssetKind.VisitorMapImage : AssetKind.InternalMapImage, picked.Bytes.ToArray());
                pendingImageImport = pending;
                NotifyDraftState();
            }
            else if (!MatchesPendingImageImport(pending, lease, visitor))
                throw new UseCaseException("MAP_IMAGE_IMPORT_PENDING", "前の画像取込結果を復元できる地図を選択してから、同じ背景の取込をもう一度実行してください。");

            if (pending.Result is null)
                pending.SetResult(await Application.SendAsync(pending.CreateRequest(), token));
            var result = pending.Result ?? throw new InvalidOperationException("画像の取込結果を確認できません。");
            var scale = Math.Min(CanvasWidth / result.Width, CanvasHeight / result.Height);
            var background = new MapBackgroundInput(result.ImageAssetId, scale, (CanvasWidth - result.Width * scale) / 2, (CanvasHeight - result.Height * scale) / 2);
            Apply(lease, () =>
            {
                if (!MatchesPendingImageImport(pending, lease, visitor))
                    throw new UseCaseException("MAP_IMAGE_IMPORT_SOURCE_CHANGED", "画像を選択した下書きが変更されています。取込結果を適用できません。");
                SetBackground(visitor, background);
                ClearPendingImageImport();
            });
        }, cancellationToken);
    }

    private Task SetBackgroundAsync(bool visitor, MapBackgroundInput? background, CancellationToken cancellationToken) => RunAsync(WritePermission, (lease, _) =>
    {
        if (!IsEditableDraft()) throw new UseCaseException("MAP_DRAFT_READ_ONLY", "下書きを選択してから背景画像を変更してください。");
        Apply(lease, () => SetBackground(visitor, background));
        return Task.CompletedTask;
    }, cancellationToken);

    private void SetBackground(bool visitor, MapBackgroundInput? background)
    {
        if (visitor)
        {
            visitorBackground = background;
            visitorBackgroundApprovalId = null;
        }
        else internalBackground = background;
        ErrorText = string.Empty;
        NotifyBackgroundState();
    }

    private bool IsEditableDraft() => IsEditing && !saveRequiresConfirmation && SelectedVersion is { Status: MapRevisionStatus.Draft };
    private bool IsCurrentPublishedSelection() => SelectedDocument?.PublishedRevisionId == SelectedVersion?.Id && SelectedVersion?.Status == MapRevisionStatus.Published;

    private bool MatchesPendingImageImport(PendingImageImport pending, SessionLease lease, bool visitor) => pending.OwnerId == lease.User.UserId
        && pending.DocumentId == documentId && pending.RevisionId == revisionId && pending.Visitor == visitor && IsEditableDraft();

    private void ClearPendingImageImport()
    {
        pendingImageImport?.Dispose();
        pendingImageImport = null;
    }

    private void NotifyBackgroundState()
    {
        OnPropertyChanged(InternalBackgroundAssetIdChanged); OnPropertyChanged(VisitorBackgroundAssetIdChanged);
        OnPropertyChanged(InternalBackgroundScaleChanged); OnPropertyChanged(InternalBackgroundOffsetXChanged); OnPropertyChanged(InternalBackgroundOffsetYChanged);
        OnPropertyChanged(VisitorBackgroundScaleChanged); OnPropertyChanged(VisitorBackgroundOffsetXChanged); OnPropertyChanged(VisitorBackgroundOffsetYChanged);
        OnPropertyChanged(CanApproveVisitorBackgroundChanged); OnPropertyChanged(HasDraftChanged); OnPropertyChanged(CanPublishChanged);
    }

    private void NotifyGuidePoint(int point)
    {
        if (point == 0) { OnPropertyChanged(EntranceXChanged); OnPropertyChanged(EntranceYChanged); }
        else if (point == 1) { OnPropertyChanged(ArrowStartXChanged); OnPropertyChanged(ArrowStartYChanged); }
        else { OnPropertyChanged(ArrowEndXChanged); OnPropertyChanged(ArrowEndYChanged); }
    }

    private void NotifyMediaCommands()
    {
        OnPropertyChanged(CanApproveVisitorBackgroundChanged);
        OnPropertyChanged(CanExportVisitorGuideChanged);
        OnPropertyChanged(CanShowBackgroundsChanged);
    }

    private sealed class PendingImageImport(Guid ownerId, Guid documentId, Guid revisionId, bool visitor, string fileName, AssetKind kind, byte[] bytes) : IDisposable
    {
        public Guid OwnerId { get; } = ownerId;
        public Guid DocumentId { get; } = documentId;
        public Guid RevisionId { get; } = revisionId;
        public bool Visitor { get; } = visitor;
        public Guid OperationId { get; } = Guid.NewGuid();
        public string FileName { get; private set; } = fileName;
        public AssetKind Kind { get; } = kind;
        public byte[]? Bytes { get; private set; } = bytes;
        public ImageImportResult? Result { get; private set; }

        public ImportMapImage CreateRequest() => new(OperationId, FileName, Kind, Bytes ?? throw new InvalidOperationException("画像の取込結果を再試行できません。"));

        public void SetResult(ImageImportResult result)
        {
            Result = result;
            if (Bytes is { } value) CryptographicOperations.ZeroMemory(value);
            Bytes = null;
            FileName = string.Empty;
        }

        public void Dispose()
        {
            if (Bytes is { } value) CryptographicOperations.ZeroMemory(value);
            Bytes = null;
            FileName = string.Empty;
            Result = null;
        }
    }
}
