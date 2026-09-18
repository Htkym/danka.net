namespace Danka.NET.Infrastructure.Protection;

/// <summary>Contains only the locally and recovery-wrapped dataset key material.</summary>
public sealed record WrappedKeyRing
{
    public int Version { get; init; } = 1;
    public Guid DatasetId { get; init; }
    public Guid KeyId { get; init; }
    public byte[] RecoveryWrappedPayload { get; init; } = [];
    public byte[] LocalProtectedPayload { get; init; } = [];

    public override string ToString() => nameof(WrappedKeyRing);
}
