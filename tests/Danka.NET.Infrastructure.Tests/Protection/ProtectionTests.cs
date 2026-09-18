using System.Buffers.Binary;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Danka.NET.Infrastructure.Protection;

namespace Danka.NET.Infrastructure.Tests.Protection;

public sealed class ProtectionTests
{
    private static readonly byte[] Context = "fixture-context"u8.ToArray();

    [Theory]
    [InlineData(0)]
    [InlineData(5000)]
    public void RecoveryAndLocalUnwrappingDoNotRequireTheOtherEnvelope(int damagedLength)
    {
        var created = KeyProtection.Create(Guid.NewGuid());
        using var keys = created.Keys;
        var withoutLocal = created.KeyRing with { LocalProtectedPayload = new byte[damagedLength] };
        using var recovered = KeyProtection.UnlockRecovery(withoutLocal, created.RecoveryCode);
        AssertKeysEqual(keys, recovered);
        using var local = KeyProtection.UnlockLocal(created.KeyRing with { RecoveryWrappedPayload = new byte[damagedLength] });
        AssertKeysEqual(keys, local);
        using var rewrapped = KeyProtection.UnlockLocal(KeyProtection.RewrapLocal(withoutLocal, recovered));
        AssertKeysEqual(keys, rewrapped);
    }

    [Fact]
    public void BothUnwrappingPathsBindDatasetAndKeyIdentifiers()
    {
        var created = KeyProtection.Create(Guid.NewGuid());
        using var keys = created.Keys;
        foreach (var changed in new[] { created.KeyRing with { DatasetId = Guid.NewGuid() }, created.KeyRing with { KeyId = Guid.NewGuid() } })
        {
            Assert.ThrowsAny<CryptographicException>(() => KeyProtection.UnlockRecovery(changed, created.RecoveryCode));
            Assert.ThrowsAny<CryptographicException>(() => KeyProtection.UnlockLocal(changed));
        }
    }

    [Fact]
    public void EnvelopeRoundTripsEmptyPayloadAndUsesDifferentNonces()
    {
        var key = RandomNumberGenerator.GetBytes(32);
        try
        {
            var first = AuthenticatedEnvelope.Encrypt([], key, Context);
            var second = AuthenticatedEnvelope.Encrypt([], key, Context);
            Assert.Empty(AuthenticatedEnvelope.Decrypt(first, key, Context));
            Assert.NotEqual(first.AsSpan(8, 12).ToArray(), second.AsSpan(8, 12).ToArray());
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    [Fact]
    public void EnvelopeRejectsWrongKeyContextAndEveryModifiedByte()
    {
        var key = RandomNumberGenerator.GetBytes(32);
        var wrongKey = RandomNumberGenerator.GetBytes(32);
        try
        {
            var envelope = AuthenticatedEnvelope.Encrypt("fixture plaintext"u8, key, Context);
            Assert.ThrowsAny<CryptographicException>(() => AuthenticatedEnvelope.Decrypt(envelope, wrongKey, Context));
            Assert.ThrowsAny<CryptographicException>(() => AuthenticatedEnvelope.Decrypt(envelope, key, "other-context"u8));
            for (var index = 0; index < envelope.Length; index++)
            {
                var modified = envelope.ToArray();
                modified[index] ^= 1;
                Assert.ThrowsAny<Exception>(() => AuthenticatedEnvelope.Decrypt(modified, key, Context));
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(wrongKey);
        }
    }

    [Fact]
    public void EnvelopeRejectsTruncationTrailingDataAndInvalidLengthBeforeAuthentication()
    {
        var key = RandomNumberGenerator.GetBytes(32);
        try
        {
            var envelope = AuthenticatedEnvelope.Encrypt("fixture plaintext"u8, key, Context);
            for (var length = 0; length < envelope.Length; length++)
                Assert.Throws<InvalidDataException>(() => AuthenticatedEnvelope.Decrypt(envelope.AsSpan(0, length), key, Context));
            Assert.Throws<InvalidDataException>(() => AuthenticatedEnvelope.Decrypt([.. envelope, 0], key, Context));
            var invalidLength = envelope.ToArray();
            BinaryPrimitives.WriteUInt64LittleEndian(invalidLength.AsSpan(20, 8), (ulong)AuthenticatedEnvelope.MaxPlaintextLength + 1);
            Assert.Throws<InvalidDataException>(() => AuthenticatedEnvelope.Decrypt(invalidLength, key, Context));
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    [Fact]
    public void EnvelopeEnforcesInputLimits()
    {
        var key = RandomNumberGenerator.GetBytes(32);
        try
        {
            Assert.Throws<ArgumentException>(() => AuthenticatedEnvelope.Encrypt([], key.AsSpan(0, 31), Context));
            Assert.Throws<ArgumentOutOfRangeException>(() => AuthenticatedEnvelope.Encrypt([], key, []));
            Assert.Throws<ArgumentOutOfRangeException>(() => AuthenticatedEnvelope.Encrypt([], key, new byte[4097]));
            Assert.Throws<ArgumentOutOfRangeException>(() => AuthenticatedEnvelope.Encrypt(new byte[AuthenticatedEnvelope.MaxPlaintextLength + 1], key, Context));
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    [Fact]
    public void KeyRingRoundTripsViaCurrentUserDpapiAndRecoverySeparately()
    {
        var created = KeyProtection.Create(Guid.NewGuid());
        using var createdKeys = created.Keys;
        using var local = KeyProtection.UnlockLocal(created.KeyRing);
        using var recovery = KeyProtection.UnlockRecovery(created.KeyRing, created.RecoveryCode);
        var serializedRing = JsonSerializer.Serialize(created.KeyRing);
        var roundTrippedRing = JsonSerializer.Deserialize<WrappedKeyRing>(serializedRing);
        Assert.NotNull(roundTrippedRing);
        using var fromJson = KeyProtection.UnlockLocal(roundTrippedRing);
        AssertKeysEqual(created.Keys, local);
        AssertKeysEqual(created.Keys, recovery);
        AssertKeysEqual(created.Keys, fromJson);
        Assert.False(created.Keys.DatabaseKey.SequenceEqual(created.Keys.AssetKey));
        Assert.False(created.Keys.DatabaseKey.SequenceEqual(created.Keys.BackupKey));
        Assert.False(created.Keys.AssetKey.SequenceEqual(created.Keys.BackupKey));
        Assert.Matches("^[0-9A-F]{4}(-[0-9A-F]{4}){15}$", created.RecoveryCode);
        Assert.Equal(nameof(WrappedKeyRing), created.KeyRing.ToString());
        Assert.Equal(nameof(CreatedKeyRing), created.ToString());
    }

    [Fact]
    public void RecoveryWorksWhenLocalPayloadIsDamagedAndRejectsInvalidCodes()
    {
        var created = KeyProtection.Create(Guid.NewGuid());
        using var createdKeys = created.Keys;
        var damaged = created.KeyRing with { LocalProtectedPayload = [0] };
        using var recovered = KeyProtection.UnlockRecovery(damaged, created.RecoveryCode);
        AssertKeysEqual(created.Keys, recovered);
        Assert.Throws<ArgumentException>(() => KeyProtection.UnlockRecovery(created.KeyRing, "not a recovery code"));
        Assert.Throws<ArgumentException>(() => KeyProtection.UnlockRecovery(created.KeyRing, created.RecoveryCode[..^1] + "G"));
        Assert.ThrowsAny<CryptographicException>(() => KeyProtection.UnlockRecovery(created.KeyRing, ReplaceFinalHexDigit(created.RecoveryCode)));
    }

    [Fact]
    public void RewrapsLocalPayloadAndRejectsMixedIds()
    {
        var created = KeyProtection.Create(Guid.NewGuid());
        using var createdKeys = created.Keys;
        var rewrapped = KeyProtection.RewrapLocal(created.KeyRing, created.Keys);
        using var unlocked = KeyProtection.UnlockLocal(rewrapped);
        AssertKeysEqual(created.Keys, unlocked);
        Assert.Equal(created.KeyRing.RecoveryWrappedPayload, rewrapped.RecoveryWrappedPayload);
        using var other = DatasetKeys.Create(Guid.NewGuid());
        Assert.Throws<ArgumentException>(() => KeyProtection.RewrapLocal(created.KeyRing, other));
        Assert.Throws<InvalidDataException>(() => KeyProtection.UnlockLocal(created.KeyRing with { Version = 2 }));
        Assert.Throws<InvalidDataException>(() => KeyProtection.UnlockLocal(created.KeyRing with { DatasetId = Guid.Empty }));
    }

    [Fact]
    public void DatasetKeysZeroizeAndRejectAccessAfterDispose()
    {
        var keys = DatasetKeys.Create(Guid.NewGuid());
        var databaseKey = GetPrivateKeyBuffer(keys, "_databaseKey");
        keys.Dispose();
        keys.Dispose();
        Assert.All(databaseKey, value => Assert.Equal(0, value));
        Assert.Throws<ObjectDisposedException>(() => _ = keys.DatabaseKey);
        Assert.Throws<ObjectDisposedException>(() => _ = keys.AssetKey);
        Assert.Throws<ObjectDisposedException>(() => _ = keys.BackupKey);
        Assert.Equal(nameof(DatasetKeys), keys.ToString());
    }

    private static void AssertKeysEqual(DatasetKeys expected, DatasetKeys actual)
    {
        Assert.Equal(expected.DatasetId, actual.DatasetId);
        Assert.Equal(expected.KeyId, actual.KeyId);
        Assert.Equal(expected.DatabaseKey.ToArray(), actual.DatabaseKey.ToArray());
        Assert.Equal(expected.AssetKey.ToArray(), actual.AssetKey.ToArray());
        Assert.Equal(expected.BackupKey.ToArray(), actual.BackupKey.ToArray());
    }

    private static string ReplaceFinalHexDigit(string recoveryCode) =>
        recoveryCode[..^1] + (recoveryCode[^1] == '0' ? "1" : "0");

    private static byte[] GetPrivateKeyBuffer(DatasetKeys keys, string fieldName) =>
        (byte[])(typeof(DatasetKeys).GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(keys)
            ?? throw new InvalidOperationException("Missing key buffer."));
}
