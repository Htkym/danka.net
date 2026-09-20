using System.Security.Cryptography;
using System.Runtime.Versioning;
using System.Text;

namespace Danka.NET.Infrastructure.Protection;

/// <summary>Creates and unwraps locally protected and recovery-protected dataset keys.</summary>
public static class KeyProtection
{
    private const int SerializedKeysLength = 96;
    private const int MaxLocalProtectedPayloadLength = 4096;

    public static CreatedKeyRing Create(Guid datasetId)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Local key protection requires Windows.");
        using var keys = DatasetKeys.Create(datasetId);
        var recoveryKey = RandomNumberGenerator.GetBytes(32);
        var recoveryCode = FormatRecoveryCode(recoveryKey);
        var context = CreateContext(keys.DatasetId, keys.KeyId);
        var serializedKeys = keys.Serialize();
        try
        {
            var ring = new WrappedKeyRing
            {
                DatasetId = keys.DatasetId,
                KeyId = keys.KeyId,
                RecoveryWrappedPayload = AuthenticatedEnvelope.Encrypt(serializedKeys, recoveryKey, context),
                LocalProtectedPayload = ProtectLocal(serializedKeys, context)
            };
            return new CreatedKeyRing(DatasetKeys.FromSerialized(keys.DatasetId, keys.KeyId, serializedKeys), ring, recoveryCode);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(recoveryKey);
            CryptographicOperations.ZeroMemory(serializedKeys);
        }
    }

    public static DatasetKeys UnlockLocal(WrappedKeyRing ring)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Local key protection requires Windows.");
        ValidateRing(ring);
        ValidateLocalPayload(ring);
        var serializedKeys = ProtectedData.Unprotect(ring.LocalProtectedPayload, CreateContext(ring.DatasetId, ring.KeyId), DataProtectionScope.CurrentUser);
        try { return DatasetKeys.FromSerialized(ring.DatasetId, ring.KeyId, serializedKeys); }
        finally { CryptographicOperations.ZeroMemory(serializedKeys); }
    }

    public static DatasetKeys UnlockRecovery(WrappedKeyRing ring, string recoveryCode)
    {
        ValidateRing(ring);
        ValidateRecoveryPayload(ring);
        ArgumentNullException.ThrowIfNull(recoveryCode);
        Span<byte> recoveryKey = stackalloc byte[32];
        try
        {
            ParseRecoveryCode(recoveryCode, recoveryKey);
            var serializedKeys = AuthenticatedEnvelope.Decrypt(ring.RecoveryWrappedPayload, recoveryKey, CreateContext(ring.DatasetId, ring.KeyId));
            try { return DatasetKeys.FromSerialized(ring.DatasetId, ring.KeyId, serializedKeys); }
            finally { CryptographicOperations.ZeroMemory(serializedKeys); }
        }
        finally { CryptographicOperations.ZeroMemory(recoveryKey); }
    }

    public static WrappedKeyRing RewrapLocal(WrappedKeyRing ring, DatasetKeys keys)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Local key protection requires Windows.");
        ValidateRing(ring);
        ValidateRecoveryPayload(ring);
        ArgumentNullException.ThrowIfNull(keys);
        if (ring.DatasetId != keys.DatasetId || ring.KeyId != keys.KeyId)
            throw new ArgumentException("The key material does not belong to this key ring.", nameof(keys));

        var serializedKeys = keys.Serialize();
        try
        {
            return new WrappedKeyRing
            {
                DatasetId = ring.DatasetId,
                KeyId = ring.KeyId,
                RecoveryWrappedPayload = ring.RecoveryWrappedPayload.ToArray(),
                LocalProtectedPayload = ProtectLocal(serializedKeys, CreateContext(ring.DatasetId, ring.KeyId))
            };
        }
        finally { CryptographicOperations.ZeroMemory(serializedKeys); }
    }

    internal static byte[] WrapPortableKey(Guid datasetId, Guid archiveId, ReadOnlySpan<byte> archiveKey, string recoveryCode)
    {
        if (archiveKey.Length != 32) throw new ArgumentException("A 256-bit archive key is required.", nameof(archiveKey));
        var context = PortableContext(datasetId, archiveId);
        Span<byte> recoveryKey = stackalloc byte[32];
        try
        {
            ParseRecoveryCode(recoveryCode, recoveryKey);
            return AuthenticatedEnvelope.Encrypt(archiveKey, recoveryKey, context);
        }
        finally { CryptographicOperations.ZeroMemory(recoveryKey); }
    }

    internal static byte[] UnwrapPortableKey(Guid datasetId, Guid archiveId, ReadOnlySpan<byte> envelope, string recoveryCode)
    {
        if (envelope.Length != AuthenticatedEnvelope.EnvelopeLengthForPlaintext(32)) throw new InvalidDataException("Invalid archive key envelope.");
        var context = PortableContext(datasetId, archiveId);
        Span<byte> recoveryKey = stackalloc byte[32];
        try
        {
            ParseRecoveryCode(recoveryCode, recoveryKey);
            return AuthenticatedEnvelope.Decrypt(envelope, recoveryKey, context);
        }
        finally { CryptographicOperations.ZeroMemory(recoveryKey); }
    }

    private static byte[] PortableContext(Guid datasetId, Guid archiveId)
    {
        if (datasetId == Guid.Empty || archiveId == Guid.Empty) throw new ArgumentException("Archive identity is required.");
        return Encoding.UTF8.GetBytes($"Danka.NET/archive-key/v1/{datasetId:D}/{archiveId:D}/PortableExport");
    }

    [SupportedOSPlatform("windows")]
    private static byte[] ProtectLocal(byte[] serializedKeys, byte[] context) =>
        ProtectedData.Protect(serializedKeys, context, DataProtectionScope.CurrentUser);

    private static byte[] CreateContext(Guid datasetId, Guid keyId) =>
        Encoding.UTF8.GetBytes($"Danka.NET/keyring/v1/{datasetId:D}/{keyId:D}");

    private static void ValidateRing(WrappedKeyRing? ring)
    {
        ArgumentNullException.ThrowIfNull(ring);
        if (ring.Version != 1 || ring.DatasetId == Guid.Empty || ring.KeyId == Guid.Empty)
            throw new InvalidDataException("Invalid key ring.");
    }

    private static void ValidateRecoveryPayload(WrappedKeyRing ring)
    {
        if (ring.RecoveryWrappedPayload is null || ring.RecoveryWrappedPayload.Length != AuthenticatedEnvelope.EnvelopeLengthForPlaintext(SerializedKeysLength))
            throw new InvalidDataException("Invalid recovery key envelope.");
    }

    private static void ValidateLocalPayload(WrappedKeyRing ring)
    {
        if (ring.LocalProtectedPayload is null || ring.LocalProtectedPayload.Length is < 1 or > MaxLocalProtectedPayloadLength)
            throw new InvalidDataException("Invalid local key envelope.");
    }

    private static string FormatRecoveryCode(ReadOnlySpan<byte> recoveryKey)
    {
        var hex = Convert.ToHexString(recoveryKey);
        return string.Create(hex.Length + 15, hex, static (destination, source) =>
        {
            var sourceIndex = 0;
            for (var index = 0; index < destination.Length; index++)
                destination[index] = (index + 1) % 5 == 0 ? '-' : source[sourceIndex++];
        });
    }

    private static void ParseRecoveryCode(string recoveryCode, Span<byte> recoveryKey)
    {
        ArgumentNullException.ThrowIfNull(recoveryCode);
        var hexDigits = 0;
        var highNibble = 0;
        foreach (var character in recoveryCode)
        {
            if (character is '-' or ' ' or '\t' or '\r' or '\n' or '\v' or '\f') continue;
            var nibble = character switch
            {
                >= '0' and <= '9' => character - '0',
                >= 'A' and <= 'F' => character - 'A' + 10,
                >= 'a' and <= 'f' => character - 'a' + 10,
                _ => throw new ArgumentException("Invalid recovery code.", nameof(recoveryCode))
            };
            if (hexDigits == 64) throw new ArgumentException("Invalid recovery code.", nameof(recoveryCode));
            if ((hexDigits++ & 1) == 0) highNibble = nibble;
            else recoveryKey[(hexDigits - 1) / 2] = (byte)((highNibble << 4) | nibble);
        }
        if (hexDigits != 64) throw new ArgumentException("Invalid recovery code.", nameof(recoveryCode));
    }
}
