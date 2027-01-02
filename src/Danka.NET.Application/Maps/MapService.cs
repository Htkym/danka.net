using System.Security.Cryptography;
using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using Danka.NET.Application.Common;
using Danka.NET.Application.Ledger;
using Danka.NET.Application.Security;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Common;
using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Maps;
using Danka.NET.Domain.Records;

namespace Danka.NET.Application.Maps;

public sealed partial class MapService
{
    private readonly WorkspaceExecutor executor;
    private readonly IAssetStore assets;
    private readonly AuthenticationSession session;

    public MapService(IWorkspaceTransactionFactory transactions, AuthenticationSession session, IAssetStore assets, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(assets);
        executor = new(transactions, session, timeProvider ?? TimeProvider.System);
        this.assets = assets;
        this.session = session;
    }

    private static void ValidateDraft(MapDraftInput? content)
    {
        if (content?.Shapes is null || content.Shapes.Count > 1000) throw Invalid();
        try { _ = new MapEditHistory(content.CanvasWidth, content.CanvasHeight, content.Shapes, content.Markers); }
        catch (DomainValidationException) { throw Invalid(); }
        ValidateBackground(content.InternalBackground);
        ValidateBackground(content.VisitorBackground);
    }

    private static void ValidateBackground(MapBackgroundInput? background)
    {
        if (background is null) return;
        if (background.AssetId == Guid.Empty || !double.IsFinite(background.Scale) || background.Scale <= 0 ||
            !double.IsFinite(background.OffsetX) || !double.IsFinite(background.OffsetY)) throw Invalid();
    }

    internal static MapDraftInput ToContent(MapRevision revision, IReadOnlyList<MapShape> shapes) => new(
        revision.CanvasWidth, revision.CanvasHeight,
        shapes.Select(value => new MapShapeDraft(value.ShapeId, new(value.X, value.Y, value.Width, value.Height), value.BurialSpaceId,
            value.VerificationRecordId, value.DisplayOrder, value.RotationDegrees, value.Polygon,
            value.Role, value.LocationNodeId, value.LabelRaw, value.IsLocked, value.StylePreset)).ToArray(),
        revision.InternalBackgroundAssetId is { } internalId ? new(internalId, revision.InternalBackgroundScale, revision.InternalBackgroundOffsetX, revision.InternalBackgroundOffsetY) : null,
        revision.VisitorBackgroundAssetId is { } visitorId ? new(visitorId, revision.VisitorBackgroundScale, revision.VisitorBackgroundOffsetX, revision.VisitorBackgroundOffsetY) : null,
        revision.VisitorBackgroundApprovalId, revision.Facilities.Count == 0 ? null : revision.Facilities.OrderBy(value => value.MarkerId)
            .Select(value => new MapMarkerDraft(value.MarkerId, value.Kind, new(value.X, value.Y), value.LabelRaw)).ToArray());

    private static void CheckRevision(Guid id, long expected, Entity? value)
    {
        if (id == Guid.Empty || expected < 0) throw Invalid();
        if (expected == 0 ? value is not null : value is null || value.Revision != expected) throw Conflict();
    }

    internal static void RequireAsset([NotNull] AssetDescriptor? asset, AssetKind kind, MetadataPolicy? policy = null)
    {
        if (asset is null || asset.Kind != kind || (policy is not null && asset.MetadataPolicy != policy) || !IsSha256(asset.PlaintextSha256))
            throw new UseCaseException("MAP_ASSET_INVALID", "地図素材の参照または形式を確認してください。");
        if (kind == AssetKind.VisitorMapImage && (asset.MediaType != "image/png" || asset.MetadataPolicy != MetadataPolicy.ReencodedWithoutMetadata
            || asset.WidthPx is not > 0 || asset.HeightPx is not > 0 || asset.DerivativeOfAssetId is null || asset.DerivativeOfAssetId == asset.Id))
            throw new UseCaseException("MAP_ASSET_INVALID", "来訪者用背景には元素材と寸法を記録した安全化PNGが必要です。");
    }

    private static async ValueTask<Guid?> MatchingApprovalAsync(IMapRepository repository, Guid documentId, MapDraftInput content, AssetDescriptor? asset, CancellationToken token)
    {
        if (content.VisitorBackgroundApprovalId is not { } id || content.VisitorBackground is not { } background || asset is null) return null;
        var approval = await repository.FindApprovalAsync(id, token).ConfigureAwait(false);
        return approval is { Status: ApprovalStatus.Approved } && approval.MapDocumentId == documentId && approval.AssetId == asset.Id
            && approval.PlaintextSha256 == asset.PlaintextSha256
            && approval.PlacementDigest == MapContentDigest.VisitorPlacement(background, asset.PlaintextSha256, content.CanvasWidth, content.CanvasHeight) ? id : null;
    }

    private static async ValueTask ValidateVisitorOriginAsync(IMapRepository repository, AssetDescriptor asset, CancellationToken token)
    {
        RequireAsset(asset, AssetKind.VisitorMapImage, MetadataPolicy.ReencodedWithoutMetadata);
        var origin = await repository.FindAssetAsync(asset.DerivativeOfAssetId!.Value, token).ConfigureAwait(false);
        if (origin is null || origin.Kind is not (AssetKind.OriginalImage or AssetKind.InternalMapImage))
            throw new UseCaseException("MAP_ASSET_INVALID", "来訪者背景の元素材を確認してください。");
    }

    private async ValueTask VerifyAssetAsync(AssetDescriptor asset, CancellationToken token)
    {
        byte[]? plaintext = null;
        try
        {
            plaintext = await assets.ReadAsync(new(asset.Id, asset.KeyId, asset.CryptoProfileId, asset.PlaintextLength, asset.StoredLength, asset.PlaintextSha256, asset.CiphertextSha256), token).ConfigureAwait(false);
            if (!Convert.ToHexString(SHA256.HashData(plaintext)).Equals(asset.PlaintextSha256, StringComparison.OrdinalIgnoreCase)) throw AssetCorrupt();
            if (asset.Kind == AssetKind.VisitorMapImage && (plaintext.Length < 33
                || !plaintext.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })
                || !plaintext.AsSpan(12, 4).SequenceEqual("IHDR"u8)
                || BinaryPrimitives.ReadUInt32BigEndian(plaintext.AsSpan(16, 4)) != asset.WidthPx
                || BinaryPrimitives.ReadUInt32BigEndian(plaintext.AsSpan(20, 4)) != asset.HeightPx)) throw AssetCorrupt();
        }
        catch (OperationCanceledException) { throw; }
        catch (UseCaseException) { throw; }
        catch (Exception) { throw AssetCorrupt(); }
        finally { if (plaintext is not null) CryptographicOperations.ZeroMemory(plaintext); }
    }

    private static bool IsSha256(string? value) => value is { Length: 64 } && value.All(Uri.IsHexDigit);
    private static UseCaseException Invalid() => new("VALIDATION_FAILED", "地図の入力を確認してください。");
    private static UseCaseException Conflict() => new("CONFLICT", "保存先の内容が変更されています。入力を保持したまま最新の内容を確認してください。");
    private static UseCaseException AssetCorrupt() => new("MAP_ASSET_CORRUPT", "地図素材が見つからないか、内容を確認できません。");
}
