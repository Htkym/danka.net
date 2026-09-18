using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Danka.NET.Infrastructure.Protection;

/// <summary>Encrypts a small payload with an authenticated AES-256-GCM envelope.</summary>
public static class AuthenticatedEnvelope
{
    public const int MaxPlaintextLength = 64 * 1024 * 1024;
    public const string Profile = "aes256gcm-v1";

    private const int HeaderLength = 28;
    private const int NonceLength = 12;
    private const int TagLength = 16;
    private const int MinimumEnvelopeLength = HeaderLength + TagLength;
    private static ReadOnlySpan<byte> Magic => "DNETAE01"u8;

    public static byte[] Encrypt(ReadOnlySpan<byte> plaintext, ReadOnlySpan<byte> key, ReadOnlySpan<byte> context)
    {
        ValidateKeyAndContext(key, context);
        if (plaintext.Length > MaxPlaintextLength) throw new ArgumentOutOfRangeException(nameof(plaintext));

        var envelope = GC.AllocateUninitializedArray<byte>(HeaderLength + plaintext.Length + TagLength);
        Magic.CopyTo(envelope);
        var nonce = envelope.AsSpan(Magic.Length, NonceLength);
        RandomNumberGenerator.Fill(nonce);
        BinaryPrimitives.WriteUInt64LittleEndian(envelope.AsSpan(Magic.Length + NonceLength, sizeof(ulong)), (ulong)plaintext.Length);
        var associatedData = CreateAssociatedData(envelope.AsSpan(0, HeaderLength), context);
        try
        {
            using var cipher = new AesGcm(key, TagLength);
            cipher.Encrypt(nonce, plaintext, envelope.AsSpan(HeaderLength, plaintext.Length), envelope.AsSpan(HeaderLength + plaintext.Length, TagLength), associatedData);
            return envelope;
        }
        catch
        {
            CryptographicOperations.ZeroMemory(envelope);
            throw;
        }
    }

    public static byte[] Decrypt(ReadOnlySpan<byte> envelope, ReadOnlySpan<byte> key, ReadOnlySpan<byte> context)
    {
        ValidateKeyAndContext(key, context);
        var plaintextLength = ValidateEnvelope(envelope);
        var plaintext = GC.AllocateUninitializedArray<byte>(plaintextLength);
        var associatedData = CreateAssociatedData(envelope.Slice(0, HeaderLength), context);
        try
        {
            using var cipher = new AesGcm(key, TagLength);
            cipher.Decrypt(
                envelope.Slice(Magic.Length, NonceLength),
                envelope.Slice(HeaderLength, plaintextLength),
                envelope.Slice(HeaderLength + plaintextLength, TagLength),
                plaintext,
                associatedData);
            return plaintext;
        }
        catch
        {
            CryptographicOperations.ZeroMemory(plaintext);
            throw;
        }
    }

    internal static int EnvelopeLengthForPlaintext(int plaintextLength) => HeaderLength + plaintextLength + TagLength;

    private static void ValidateKeyAndContext(ReadOnlySpan<byte> key, ReadOnlySpan<byte> context)
    {
        if (key.Length != 32) throw new ArgumentException("A 256-bit key is required.", nameof(key));
        if (context.Length is < 1 or > 4096) throw new ArgumentOutOfRangeException(nameof(context));
    }

    private static int ValidateEnvelope(ReadOnlySpan<byte> envelope)
    {
        if (envelope.Length < MinimumEnvelopeLength || !envelope.Slice(0, Magic.Length).SequenceEqual(Magic))
            throw new InvalidDataException("Invalid authenticated envelope.");

        var plaintextLength = BinaryPrimitives.ReadUInt64LittleEndian(envelope.Slice(Magic.Length + NonceLength, sizeof(ulong)));
        if (plaintextLength > MaxPlaintextLength || envelope.Length != HeaderLength + (int)plaintextLength + TagLength)
            throw new InvalidDataException("Invalid authenticated envelope.");

        return (int)plaintextLength;
    }

    private static byte[] CreateAssociatedData(ReadOnlySpan<byte> header, ReadOnlySpan<byte> context)
    {
        var associatedData = GC.AllocateUninitializedArray<byte>(header.Length + context.Length);
        header.CopyTo(associatedData);
        context.CopyTo(associatedData.AsSpan(header.Length));
        return associatedData;
    }
}
