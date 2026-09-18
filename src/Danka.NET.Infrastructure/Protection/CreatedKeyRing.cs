namespace Danka.NET.Infrastructure.Protection;

/// <summary>Returns newly-created key material and its two protected forms.</summary>
public sealed class CreatedKeyRing
{
    public CreatedKeyRing(DatasetKeys keys, WrappedKeyRing keyRing, string recoveryCode)
    {
        Keys = keys ?? throw new ArgumentNullException(nameof(keys));
        KeyRing = keyRing ?? throw new ArgumentNullException(nameof(keyRing));
        RecoveryCode = recoveryCode ?? throw new ArgumentNullException(nameof(recoveryCode));
    }

    public DatasetKeys Keys { get; }
    public WrappedKeyRing KeyRing { get; }
    public string RecoveryCode { get; }

    public override string ToString() => nameof(CreatedKeyRing);
}
