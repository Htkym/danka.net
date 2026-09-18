using Danka.NET.Domain.Records;

namespace Danka.NET.Application.Security;

public sealed record UserAccess(Guid UserId, string DisplayName, UserRole Role, UserStatus Status, long SecurityVersion);
