using System.Security.Cryptography;
using Danka.NET.Application.Common;
using Danka.NET.Application.Security;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Records;

namespace Danka.NET.Application.Assets;

public sealed class MapImageService
{
    public const int MaxFileBytes = 64 * 1024 * 1024;
    public const int MaxDimension = 16384;
    public const long MaxPixels = 16_000_000;
    private readonly WorkspaceExecutor executor;
    private readonly AuthenticationSession session;
    private readonly IAssetStore assets;
    private readonly IMapImageCodec? codec;

    public MapImageService(IWorkspaceTransactionFactory transactions, AuthenticationSession session, IAssetStore assets, TimeProvider? clock = null, IMapImageCodec? codec = null)
    {
        this.session = session;
        this.assets = assets;
        this.codec = codec;
        executor = new(transactions, session, clock ?? TimeProvider.System);
    }

    public async ValueTask<ImageImportResult> ImportAsync(ImportMapImage request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var lease = session.Capture(Permission.EditDraftMap);
        if (codec is null) throw new InvalidOperationException("The host must register IMapImageCodec to import images.");
        InputValidation.Text(request.OriginalFileNameRaw, "元のファイル名", 1024, true);
        if (request.OperationId == Guid.Empty || request.Kind is not (AssetKind.InternalMapImage or AssetKind.VisitorMapImage)
            || request.Bytes.Length is 0 or > MaxFileBytes) throw InvalidImage();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lease.CancellationToken);
        var token = linked.Token;
        // Freeze user-owned input before decoding or reserving the workspace writer.
        var original = request.Bytes.ToArray();
        DecodedMapImage? decoded = null;
        try
        {
            token.ThrowIfCancellationRequested();
            decoded = await codec.DecodeAsync(original, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (decoded.OriginalMediaType is not ("image/png" or "image/jpeg") || !ValidDimensions(decoded.OriginalWidth, decoded.OriginalHeight)
                || !ValidDimensions(decoded.Width, decoded.Height) || decoded.PngBytes.Length is 0 or > MaxFileBytes) throw InvalidImage();
            var metadata = new ImageImportMetadata(request.OriginalFileNameRaw, request.Kind, Convert.ToHexString(SHA256.HashData(original)), "pixels-srgb-png-v1");
            StoredAsset originalStored = null!, imageStored = null!;
            return await executor.ExecuteAsync(request.OperationId, "MapImage.Import.v1", Permission.EditDraftMap, metadata, (operation, input, ct) =>
            {
                var source = Descriptor(originalStored, AssetKind.OriginalImage, decoded.OriginalMediaType, decoded.OriginalWidth, decoded.OriginalHeight);
                source.OriginalFileNameRaw = input.OriginalFileNameRaw;
                source.MetadataPolicy = MetadataPolicy.PreservedInternal;
                var image = Descriptor(imageStored, input.Kind, "image/png", decoded.Width, decoded.Height);
                image.DerivativeOfAssetId = source.Id;
                image.MetadataPolicy = MetadataPolicy.ReencodedWithoutMetadata;
                operation.Transaction.Maps.Add(source);
                operation.Transaction.Maps.Add(image);
                operation.Audit(nameof(AssetDescriptor), source.Id, "ImportOriginal", null, new { after = source });
                operation.Audit(nameof(AssetDescriptor), image.Id, "CreateMapImage", null, new { after = image });
                return ValueTask.FromResult(new ImageImportResult(source.Id, image.Id, decoded.Width, decoded.Height, operation.ResultContentSequence));
            }, token, prepare: async ct =>
            {
                originalStored = await assets.WriteAsync(Guid.NewGuid(), original, ct).ConfigureAwait(false);
                imageStored = await assets.WriteAsync(Guid.NewGuid(), decoded.PngBytes, ct).ConfigureAwait(false);
                await VerifyStoredAsync(originalStored, ct).ConfigureAwait(false);
                await VerifyStoredAsync(imageStored, ct).ConfigureAwait(false);
            }).ConfigureAwait(false);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(original);
            if (decoded is not null) CryptographicOperations.ZeroMemory(decoded.PngBytes);
        }
    }

    public async ValueTask<MapImageData> ReadAsync(Guid assetId, CancellationToken cancellationToken = default)
    {
        byte[]? plaintext = null;
        try
        {
            var lease = session.Capture(Permission.Read);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lease.CancellationToken);
            var descriptor = await executor.ReadAsync(Permission.Read, async (transaction, token) =>
            {
                var row = await transaction.Maps.FindAssetAsync(assetId, token).ConfigureAwait(false);
                if (row is null || row.Kind is not (AssetKind.InternalMapImage or AssetKind.VisitorMapImage)
                    || row.MediaType != "image/png" || row.MetadataPolicy != MetadataPolicy.ReencodedWithoutMetadata
                    || !ValidDimensions(row.WidthPx ?? 0, row.HeightPx ?? 0)) throw InvalidImage();
                return row;
            }, linked.Token).ConfigureAwait(false);
            plaintext = await assets.ReadAsync(Stored(descriptor), linked.Token).ConfigureAwait(false);
            session.EnsureCurrent(lease);
            return await executor.ReadAsync(Permission.Read, async (transaction, token) =>
            {
                var current = await transaction.Maps.FindAssetAsync(assetId, token).ConfigureAwait(false);
                if (current?.Revision != descriptor.Revision || Stored(current) != Stored(descriptor)) throw InvalidImage();
                return new MapImageData(descriptor.Id, descriptor.WidthPx!.Value, descriptor.HeightPx!.Value, plaintext);
            }, linked.Token).ConfigureAwait(false);
        }
        catch
        {
            if (plaintext is not null) CryptographicOperations.ZeroMemory(plaintext);
            throw;
        }
    }

    public static bool ValidDimensions(int width, int height) => width is > 0 and <= MaxDimension && height is > 0 and <= MaxDimension && (long)width * height <= MaxPixels;

    private async ValueTask VerifyStoredAsync(StoredAsset stored, CancellationToken token)
    {
        var verified = await assets.ReadAsync(stored, token).ConfigureAwait(false);
        try
        {
            if (verified.LongLength != stored.PlaintextLength || Convert.ToHexString(SHA256.HashData(verified)) != stored.PlaintextSha256)
                throw new UseCaseException("MAP_ASSET_CORRUPT", "保存した画像を確認できません。");
        }
        finally { CryptographicOperations.ZeroMemory(verified); }
    }

    private static AssetDescriptor Descriptor(StoredAsset value, AssetKind kind, string mediaType, int width, int height) => new()
    {
        Id = value.AssetId, StorageObjectId = value.AssetId.ToString("N") + ".dasset", Kind = kind, MediaType = mediaType,
        PlaintextSha256 = value.PlaintextSha256, CiphertextSha256 = value.CiphertextSha256, PlaintextLength = value.PlaintextLength,
        StoredLength = value.StoredLength, CryptoProfileId = value.CryptoProfileId, KeyId = value.KeyId, WidthPx = width, HeightPx = height
    };

    private static StoredAsset Stored(AssetDescriptor value) => new(value.Id, value.KeyId, value.CryptoProfileId, value.PlaintextLength, value.StoredLength, value.PlaintextSha256, value.CiphertextSha256);
    private static UseCaseException InvalidImage() => new("MAP_IMAGE_INVALID", "画像は64MiB以下のPNGまたはJPEGで、縦横16,384ピクセル以下、全体で1,600万画素以下にしてください。");

    private sealed record ImageImportMetadata(string OriginalFileNameRaw, AssetKind Kind, string OriginalSha256, string ConversionProfile);
}
