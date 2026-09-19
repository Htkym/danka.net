using System.Security.Cryptography;
using System.Text;
using Danka.NET.Application.Common;
using Danka.NET.Application.Storage;
using Danka.NET.Infrastructure.Protection;

namespace Danka.NET.Infrastructure.Storage;

/// <summary>Stores immutable encrypted asset bytes in a workspace-created directory.</summary>
public sealed class EncryptedAssetStore : IAssetStore
{
    private const int MaxPlaintextLength = AuthenticatedEnvelope.MaxPlaintextLength;
    private readonly string directory;
    private readonly DatasetKeys keys;
    private readonly Action<string, string> promote;

    public EncryptedAssetStore(string assetsDirectory, DatasetKeys keys) : this(assetsDirectory, keys, static (source, target) => File.Move(source, target, overwrite: false)) { }

    // The internal seam lets failure tests deterministically fail after a real temporary file has been flushed.
    internal EncryptedAssetStore(string assetsDirectory, DatasetKeys keys, Action<string, string> promote)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(assetsDirectory);
        this.keys = keys ?? throw new ArgumentNullException(nameof(keys));
        this.promote = promote;
        directory = Path.GetFullPath(assetsDirectory);
        EnsureDirectory();
    }

    public async ValueTask<StoredAsset> WriteAsync(Guid assetId, ReadOnlyMemory<byte> plaintext, CancellationToken cancellationToken = default)
    {
        if (assetId == Guid.Empty) throw new ArgumentException("An asset identifier is required.", nameof(assetId));
        if (plaintext.Length > MaxPlaintextLength) throw new ArgumentOutOfRangeException(nameof(plaintext));
        var snapshot = plaintext.ToArray();
        string? temporaryPath = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            EnsureDirectory();
            var finalPath = GetAssetPath(assetId);
            if (PathExists(finalPath))
            {
                EnsureNotReparsePoint(finalPath);
                throw new UseCaseException("ASSET_EXISTS", "この素材はすでに保存されています。");
            }

            var context = CreateContext(assetId);
            var encrypted = AuthenticatedEnvelope.Encrypt(snapshot, keys.AssetKey, context);
            try
            {
                var candidatePath = CreateTemporaryPath();
                await using (var stream = new FileStream(candidatePath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.Asynchronous | FileOptions.WriteThrough))
                {
                    temporaryPath = candidatePath;
                    await stream.WriteAsync(encrypted, cancellationToken);
                    cancellationToken.ThrowIfCancellationRequested();
                    stream.Flush(flushToDisk: true);
                }
                cancellationToken.ThrowIfCancellationRequested();
                try { promote(temporaryPath, finalPath); }
                catch (IOException) when (PathExists(finalPath)) { throw new UseCaseException("ASSET_EXISTS", "この素材はすでに保存されています。"); }
                temporaryPath = null;
                return new StoredAsset(assetId, keys.KeyId, AuthenticatedEnvelope.Profile, snapshot.Length, encrypted.Length,
                    Convert.ToHexString(SHA256.HashData(snapshot)), Convert.ToHexString(SHA256.HashData(encrypted)));
            }
            finally { CryptographicOperations.ZeroMemory(encrypted); }
        }
        catch (OperationCanceledException) { throw; }
        catch (UseCaseException) { throw; }
        catch (IOException) { throw InvalidAsset(); }
        catch (UnauthorizedAccessException) { throw InvalidAsset(); }
        finally
        {
            CryptographicOperations.ZeroMemory(snapshot);
            if (temporaryPath is not null) TryDeleteTemporary(temporaryPath);
        }
    }

    public async ValueTask<byte[]> ReadAsync(StoredAsset asset, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(asset);
        ValidateAsset(asset);
        byte[]? plaintext = null;
        byte[]? encrypted = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            EnsureDirectory();
            var path = GetAssetPath(asset.AssetId);
            if (!PathExists(path)) throw InvalidAsset();
            EnsureNotReparsePoint(path);
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
            if (stream.Length != asset.StoredLength) throw InvalidAsset();
            encrypted = GC.AllocateUninitializedArray<byte>((int)asset.StoredLength);
            await stream.ReadExactlyAsync(encrypted, cancellationToken);
            if (await stream.ReadAsync(new byte[1], cancellationToken) != 0 || !HashesMatch(encrypted, asset.CiphertextSha256)) throw InvalidAsset();
            cancellationToken.ThrowIfCancellationRequested();
            plaintext = AuthenticatedEnvelope.Decrypt(encrypted, keys.AssetKey, CreateContext(asset.AssetId));
            if (plaintext.Length != asset.PlaintextLength || !HashesMatch(plaintext, asset.PlaintextSha256)) throw InvalidAsset();
            cancellationToken.ThrowIfCancellationRequested();
            var result = plaintext;
            plaintext = null;
            return result;
        }
        catch (OperationCanceledException) { throw; }
        catch (UseCaseException) { throw; }
        catch (CryptographicException) { throw InvalidAsset(); }
        catch (InvalidDataException) { throw InvalidAsset(); }
        catch (EndOfStreamException) { throw InvalidAsset(); }
        catch (IOException) { throw InvalidAsset(); }
        catch (UnauthorizedAccessException) { throw InvalidAsset(); }
        finally
        {
            if (encrypted is not null) CryptographicOperations.ZeroMemory(encrypted);
            if (plaintext is not null) CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    private void EnsureDirectory()
    {
        if (!Directory.Exists(directory)) throw new UseCaseException("ASSET_STORAGE_INVALID", "素材の保存先を確認できません。");
        EnsureNotReparsePoint(directory);
    }

    private string GetAssetPath(Guid assetId) => Path.Combine(directory, assetId.ToString("N") + ".dasset");

    private string CreateTemporaryPath() => Path.Combine(directory, ".tmp-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant() + ".dasset");

    private byte[] CreateContext(Guid assetId) => Encoding.UTF8.GetBytes($"Danka.NET/asset/v1/{keys.DatasetId:D}/{keys.KeyId:D}/{assetId:D}");

    private static bool PathExists(string path)
    {
        try { _ = File.GetAttributes(path); return true; }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
    }

    private static void EnsureNotReparsePoint(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new UseCaseException("ASSET_STORAGE_INVALID", "素材の保存先を確認できません。");
    }

    private void ValidateAsset(StoredAsset asset)
    {
        if (asset.AssetId == Guid.Empty || asset.KeyId != keys.KeyId || asset.CryptoProfileId != AuthenticatedEnvelope.Profile ||
            asset.PlaintextLength is < 0 or > MaxPlaintextLength || asset.StoredLength != AuthenticatedEnvelope.EnvelopeLengthForPlaintext((int)asset.PlaintextLength) ||
            !IsSha256(asset.PlaintextSha256) || !IsSha256(asset.CiphertextSha256))
            throw InvalidAsset();
    }

    private static bool IsSha256(string? value) => value is { Length: 64 } && value.All(Uri.IsHexDigit);

    private static bool HashesMatch(byte[] value, string expected) => Convert.ToHexString(SHA256.HashData(value)).Equals(expected, StringComparison.OrdinalIgnoreCase);

    private static void TryDeleteTemporary(string path)
    {
        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static UseCaseException InvalidAsset() => new("ASSET_INVALID", "素材の識別または形式を確認できません。");
}
