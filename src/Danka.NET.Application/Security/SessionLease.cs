namespace Danka.NET.Application.Security;

public sealed record SessionLease(Guid SessionId, UserAccess User, CancellationToken CancellationToken);
