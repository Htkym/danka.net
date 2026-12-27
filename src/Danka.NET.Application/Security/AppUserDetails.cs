using Danka.NET.Domain.Records;

namespace Danka.NET.Application.Security;

public sealed record AppUserDetails(Guid Id, long Revision, string LoginName, string DisplayName,
    UserRole Role, UserStatus Status, long SecurityVersion, DateTimeOffset? LockoutUntilUtc = null);
