using System.Security.Cryptography;
using System.Text;
using Danka.NET.Application.Common;
using Danka.NET.Application.Storage;
using Danka.NET.Infrastructure.Protection;
using Danka.NET.Infrastructure.Storage;

namespace Danka.NET.Infrastructure.Tests.Storage;

public sealed class EncryptedAssetStoreTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "Danka.NET.AssetTests", Guid.NewGuid().ToString("N"));
    private readonly DatasetKeys keys = DatasetKeys.Create(Guid.NewGuid());
    private readonly EncryptedAssetStore store;

    public EncryptedAssetStoreTests()
    {
        Directory.CreateDirectory(directory);
        store = new EncryptedAssetStore(directory, keys);
    }

    [Fact]
    public async Task EncryptsUnicodeBytesAndReturnsTheSameBorrowedKeyMaterial()
    {
        var id = Guid.NewGuid();
        var plaintext = Encoding.UTF8.GetBytes("素材\U000E0100の架空データ");
        var asset = await store.WriteAsync(id, plaintext);
        var path = AssetPath(id);
        Assert.Equal(id.ToString("N") + ".dasset", Path.GetFileName(path));
        Assert.Equal(AuthenticatedEnvelope.Profile, asset.CryptoProfileId);
        Assert.Equal(keys.KeyId, asset.KeyId);
        Assert.Equal(plaintext.Length, asset.PlaintextLength);
        Assert.Equal(File.ReadAllBytes(path).Length, asset.StoredLength);
        Assert.Equal(-1, File.ReadAllBytes(path).AsSpan().IndexOf(plaintext));
        Assert.Equal(plaintext, await store.ReadAsync(asset));
        Assert.Equal(32, keys.AssetKey.Length);
    }

    [Fact]
    public async Task RejectsWrongKeysContextsRenamedIdsCorruptionAndManifestMismatches()
    {
        var id = Guid.NewGuid();
        var asset = await store.WriteAsync(id, "fixture asset"u8.ToArray());
        var original = File.ReadAllBytes(AssetPath(id));
        using var wrongKeys = DatasetKeys.Create(Guid.NewGuid());
        var wrongStore = new EncryptedAssetStore(directory, wrongKeys);
        await AssertInvalidAsync(() => wrongStore.ReadAsync(asset with { KeyId = wrongKeys.KeyId }));

        var renamedId = Guid.NewGuid();
        File.Copy(AssetPath(id), AssetPath(renamedId));
        await AssertInvalidAsync(() => store.ReadAsync(asset with { AssetId = renamedId }));

        var corrupted = original.ToArray();
        corrupted[^1] ^= 1;
        File.WriteAllBytes(AssetPath(id), corrupted);
        await AssertInvalidAsync(() => store.ReadAsync(asset));
        File.WriteAllBytes(AssetPath(id), original);
        await AssertInvalidAsync(() => store.ReadAsync(asset with { CiphertextSha256 = new string('0', 64) }));
        File.WriteAllBytes(AssetPath(id), original);
        await AssertInvalidAsync(() => store.ReadAsync(asset with { PlaintextSha256 = new string('0', 64) }));
        File.WriteAllBytes(AssetPath(id), original);
        await AssertInvalidAsync(() => store.ReadAsync(asset with { PlaintextLength = asset.PlaintextLength + 1 }));
        File.WriteAllBytes(AssetPath(id), original);
        await AssertInvalidAsync(() => store.ReadAsync(asset with { CryptoProfileId = "unsupported" }));
    }

    [Fact]
    public async Task PreservesExistingAssetsAndCleansUpAfterCancellation()
    {
        var id = Guid.NewGuid();
        var asset = await store.WriteAsync(id, "first"u8.ToArray());
        var before = SHA256.HashData(File.ReadAllBytes(AssetPath(id)));
        var existing = await Assert.ThrowsAsync<UseCaseException>(async () => await store.WriteAsync(id, "second"u8.ToArray()));
        Assert.Equal("ASSET_EXISTS", existing.Code);
        Assert.Equal(before, SHA256.HashData(File.ReadAllBytes(AssetPath(id))));

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await store.WriteAsync(Guid.NewGuid(), "cancelled"u8.ToArray(), cancellation.Token));
        Assert.Empty(Directory.EnumerateFiles(directory, ".tmp-*.dasset"));
    }

    [Fact]
    public async Task CleansItsTempWhenConcurrentFinalPromotionFailsAndParallelWritersPreserveOneAsset()
    {
        var id = Guid.NewGuid();
        var finalPath = AssetPath(id);
        using var created = new FileSystemWatcher(directory, ".tmp-*.dasset") { EnableRaisingEvents = true };
        var finalCreated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        created.Created += (_, _) =>
        {
            try { File.WriteAllBytes(finalPath, [1]); finalCreated.TrySetResult(); }
            catch (Exception exception) { finalCreated.TrySetException(exception); }
        };
        var failure = await Assert.ThrowsAsync<UseCaseException>(async () => await store.WriteAsync(id, new byte[8 * 1024 * 1024]));
        await finalCreated.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("ASSET_EXISTS", failure.Code);
        Assert.Empty(Directory.EnumerateFiles(directory, ".tmp-*.dasset"));
        File.Delete(finalPath);

        var parallelId = Guid.NewGuid();
        var one = store.WriteAsync(parallelId, "one"u8.ToArray()).AsTask();
        var two = store.WriteAsync(parallelId, "two"u8.ToArray()).AsTask();
        var results = await Task.WhenAll(Observe(one), Observe(two));
        var success = Assert.Single(results, result => result.Asset is not null).Asset!;
        Assert.Single(results, result => result.Error?.Code == "ASSET_EXISTS");
        Assert.Empty(Directory.EnumerateFiles(directory, ".tmp-*.dasset"));
        Assert.Equal(success.CiphertextSha256, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(AssetPath(parallelId)))));

        static async Task<(StoredAsset? Asset, UseCaseException? Error)> Observe(Task<StoredAsset> task)
        {
            try { return (await task, null); }
            catch (UseCaseException exception) { return (null, exception); }
        }
    }

    [Fact]
    public async Task EnforcesMaximumBounds()
    {
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () => await store.WriteAsync(Guid.NewGuid(), new byte[AuthenticatedEnvelope.MaxPlaintextLength + 1]));
        var asset = new StoredAsset(Guid.NewGuid(), keys.KeyId, AuthenticatedEnvelope.Profile, AuthenticatedEnvelope.MaxPlaintextLength + 1, 0, new string('0', 64), new string('0', 64));
        await AssertInvalidAsync(() => store.ReadAsync(asset));
    }

    private string AssetPath(Guid id) => Path.Combine(directory, id.ToString("N") + ".dasset");

    private static async Task AssertInvalidAsync(Func<ValueTask<byte[]>> action)
    {
        var exception = await Assert.ThrowsAsync<UseCaseException>(async () => await action());
        Assert.Equal("ASSET_INVALID", exception.Code);
    }

    public void Dispose()
    {
        keys.Dispose();
        Directory.Delete(directory, recursive: true);
    }
}
