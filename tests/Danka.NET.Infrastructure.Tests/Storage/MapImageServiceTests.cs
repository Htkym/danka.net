using Danka.NET.Application.Assets;
using Danka.NET.Application.Common;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Records;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Tests.Storage;

public sealed class MapImageServiceTests
{
    [Fact]
    public async Task FailedAssetWriteRollsBackDescriptorsAndRetryPreservesOriginalWithOneReceipt()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.SignInAsync();
        var assets = new FailingStore(fixture.CreateAssetStore());
        var codec = new FixtureCodec();
        var service = new MapImageService(fixture.Transactions, fixture.Session, assets, fixture.Clock, codec);
        var original = new byte[1024 * 1024 + 1];
        original[0] = 123;
        var request = new ImportMapImage(Guid.NewGuid(), "架空の原本.png", AssetKind.VisitorMapImage, original);
        await Assert.ThrowsAsync<IOException>(() => service.ImportAsync(request).AsTask());
        using (var db = fixture.Database.OpenContext())
        {
            Assert.Empty(db.Set<AssetDescriptor>());
            Assert.Empty(db.Set<OperationReceipt>().Where(value => value.OperationId == request.OperationId));
        }
        var saved = await service.ImportAsync(request);
        var retried = await service.ImportAsync(request);
        Assert.Equal(saved, retried);
        Assert.Equal(4, assets.Writes); // failed attempt wrote only its original; the receipt retry writes nothing.
        using (var db = fixture.Database.OpenContext())
        {
            var rows = await db.Set<AssetDescriptor>().ToArrayAsync();
            Assert.Equal(2, rows.Length);
            var source = rows.Single(value => value.Id == saved.OriginalAssetId);
            var image = rows.Single(value => value.Id == saved.ImageAssetId);
            Assert.Equal("架空の原本.png", source.OriginalFileNameRaw);
            Assert.Equal(MetadataPolicy.PreservedInternal, source.MetadataPolicy);
            Assert.Equal(saved.OriginalAssetId, image.DerivativeOfAssetId);
            Assert.Equal(MetadataPolicy.ReencodedWithoutMetadata, image.MetadataPolicy);
            Assert.Null(image.OriginalFileNameRaw);
            var bytes = await assets.ReadAsync(new(source.Id, source.KeyId, source.CryptoProfileId, source.PlaintextLength, source.StoredLength, source.PlaintextSha256, source.CiphertextSha256));
            Assert.Equal(original, bytes);
            Assert.Single(db.Set<OperationReceipt>().Where(value => value.OperationId == request.OperationId));
            Assert.Equal(2, db.Set<AuditEvent>().Count(value => value.OperationId == request.OperationId));
        }
        using var preview = await service.ReadAsync(saved.ImageAssetId);
        Assert.Equal(new byte[] { 1, 2, 3 }, preview.PngBytes.ToArray());
        original[0] = 124;
        Assert.Equal("OPERATION_MISMATCH", (await Assert.ThrowsAsync<UseCaseException>(() => service.ImportAsync(request).AsTask())).Code);
        await fixture.SignInAsync("viewer");
        Assert.Equal("ACCESS_DENIED", (await Assert.ThrowsAsync<UseCaseException>(() => service.ImportAsync(request with { OperationId = Guid.NewGuid() }).AsTask())).Code);
    }

    [Fact]
    public async Task CallerMutationIsFrozenAndLockDuringIgnoringDecoderPreventsFileWrites()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.SignInAsync();
        var assets = new FailingStore(fixture.CreateAssetStore());
        var codec = new FixtureCodec { Wait = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var service = new MapImageService(fixture.Transactions, fixture.Session, assets, fixture.Clock, codec);
        var bytes = new byte[] { 7 };
        var pending = service.ImportAsync(new(Guid.NewGuid(), "架空.png", AssetKind.InternalMapImage, bytes)).AsTask();
        await codec.Started.Task;
        bytes[0] = 9;
        fixture.Session.Lock();
        codec.Wait.SetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Equal(7, codec.Observed);
        Assert.Equal(0, assets.Writes);
        Assert.Equal(0, codec.LastInput.Span[0]);
        Assert.All(codec.LastPng!, value => Assert.Equal(0, value));
    }

    private sealed class FixtureCodec : IMapImageCodec
    {
        internal TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource? Wait;
        internal byte Observed;
        internal ReadOnlyMemory<byte> LastInput;
        internal byte[]? LastPng;
        public async ValueTask<DecodedMapImage> DecodeAsync(ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken)
        {
            LastInput = bytes; Started.TrySetResult();
            if (Wait is not null) await Wait.Task;
            Observed = bytes.Span[0];
            LastPng = [1, 2, 3]; // Native pixel decoding is a separate WinUI boundary.
            return new("image/png", 1, 1, 1, 1, LastPng);
        }
    }

    private sealed class FailingStore(IAssetStore inner) : IAssetStore
    {
        internal int Writes;
        public ValueTask<StoredAsset> WriteAsync(Guid assetId, ReadOnlyMemory<byte> plaintext, CancellationToken cancellationToken = default)
        {
            if (++Writes == 2) throw new IOException("fixture-second-file-failure");
            return inner.WriteAsync(assetId, plaintext, cancellationToken);
        }
        public ValueTask<byte[]> ReadAsync(StoredAsset asset, CancellationToken cancellationToken = default) => inner.ReadAsync(asset, cancellationToken);
    }
}
