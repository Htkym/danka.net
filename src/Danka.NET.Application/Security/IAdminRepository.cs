using Danka.NET.Domain.Records;

namespace Danka.NET.Application.Security;

public interface IAdminRepository
{
    ValueTask<IReadOnlyList<AppUserDetails>> ListUsersAsync(CancellationToken cancellationToken);
    ValueTask<AppUser?> FindUserAsync(Guid id, CancellationToken cancellationToken);
    ValueTask<bool> LoginUsedAsync(string normalizedLogin, Guid exceptUserId, CancellationToken cancellationToken);
    ValueTask<bool> HasOtherActiveAdministratorAsync(Guid exceptUserId, CancellationToken cancellationToken);
    ValueTask<IReadOnlyList<AuditEventDetails>> ListAuditEventsAsync(long? beforeSequence, int limit, CancellationToken cancellationToken);
    void Add(AppUser user);
    void Update(AppUser user);
}
