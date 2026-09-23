using Danka.NET.Domain.Records;

namespace Danka.NET.Application.Security;

public sealed record UserAccess(Guid UserId, string DisplayName, UserRole Role, UserStatus Status, long SecurityVersion)
{
    public int AutoLockMinutes { get; init; } = 10;
    public long ProtectionSettingsRevision { get; init; }
}
