namespace Danka.NET.Infrastructure.Protection;

/// <summary>Non-secret envelope metadata. WrappedKeyMaterial is recovery-wrapped, never a plaintext key or DPAPI payload.</summary>
internal sealed record ArchiveHeader(int FormatVersion, ArchiveKind Kind, Guid ArchiveId, Guid DatasetId,
    Guid KeyId, string CryptoProfile, byte[] WrappedKeyMaterial)
{
    public override string ToString() => nameof(ArchiveHeader);
}
