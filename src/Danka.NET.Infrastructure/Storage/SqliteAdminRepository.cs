using Danka.NET.Application.Security;
using Danka.NET.Domain.Records;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Storage;

internal sealed class SqliteAdminRepository(DankaDbContext db) : IAdminRepository
{
    public async ValueTask<IReadOnlyList<AppUserDetails>> ListUsersAsync(CancellationToken cancellationToken) =>
        await db.Set<AppUser>().AsNoTracking().OrderBy(value => value.NormalizedLoginName)
            .Select(value => new AppUserDetails(value.Id, value.Revision, value.LoginName, value.DisplayNameRaw,
                value.Role, value.Status, value.SecurityVersion, value.LockoutUntilUtc))
            .ToArrayAsync(cancellationToken).ConfigureAwait(false);

    public ValueTask<AppUser?> FindUserAsync(Guid id, CancellationToken cancellationToken) =>
        new(db.Set<AppUser>().SingleOrDefaultAsync(value => value.Id == id, cancellationToken));

    public ValueTask<bool> LoginUsedAsync(string normalizedLogin, Guid exceptUserId, CancellationToken cancellationToken) =>
        new(db.Set<AppUser>().AnyAsync(value => value.NormalizedLoginName == normalizedLogin && value.Id != exceptUserId, cancellationToken));

    public ValueTask<bool> HasOtherActiveAdministratorAsync(Guid exceptUserId, CancellationToken cancellationToken) =>
        new(db.Set<AppUser>().AnyAsync(value => value.Id != exceptUserId &&
            value.Role == UserRole.Administrator && value.Status == UserStatus.Active, cancellationToken));

    public async ValueTask<IReadOnlyList<AuditEventDetails>> ListAuditEventsAsync(long? beforeSequence, int limit, CancellationToken cancellationToken)
    {
        var query = db.Set<AuditEvent>().AsNoTracking().AsQueryable();
        if (beforeSequence is { } before) query = query.Where(value => value.Sequence < before);
        var events = await query.OrderByDescending(value => value.Sequence).Take(limit).ToArrayAsync(cancellationToken).ConfigureAwait(false);
        return events.Select(value => new AuditEventDetails(value.Sequence, value.OccurredAtUtc, value.ActorKind,
            value.ActorUserId, value.EntityType, value.EntityId, value.Action, value.Reason,
            PortableTableCodec.RedactAuditJson(value.BeforeAfterJson))).ToArray();
    }

    public void Add(AppUser user) => db.Add(user);
    public void Update(AppUser user) => db.Update(user);
}
