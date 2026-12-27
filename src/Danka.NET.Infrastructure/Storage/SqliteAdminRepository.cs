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

    public async ValueTask<AuditOptions> AuditOptionsAsync(CancellationToken cancellationToken) =>
        new(await db.Set<AuditEvent>().Select(row => row.EntityType).Distinct().ToArrayAsync(cancellationToken).ConfigureAwait(false),
            await db.Set<AuditEvent>().Select(row => row.Action).Distinct().ToArrayAsync(cancellationToken).ConfigureAwait(false));

    public async ValueTask<IReadOnlyList<AuditEventDetails>> ListAuditEventsAsync(GetAuditEvents request, CancellationToken cancellationToken)
    {
        var filter = request.Conditions ?? new();
        var query = db.Set<AuditEvent>().AsNoTracking();
        if (filter.From.HasValue || filter.To.HasValue || filter.Time.Length > 0)
        {
            var from = (filter.From ?? DateOnly.MinValue).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            var to = (filter.To ?? DateOnly.MaxValue).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            query = db.Set<AuditEvent>().FromSql($"""
                SELECT * FROM AuditEvent
                WHERE date(OccurredAtUtc, 'localtime') BETWEEN {from} AND {to}
                  AND instr(strftime('%Y/%m/%d %H:%M:%S', OccurredAtUtc, 'localtime'), {filter.Time}) > 0
                """).AsNoTracking();
        }
        if (filter.ActorKind is { } kind) query = query.Where(row => row.ActorKind == kind);
        if (filter.ActorUserId is { } actor) query = query.Where(row => row.ActorUserId == actor);
        if (filter.Entity.Length > 0) query = query.Where(row => row.EntityType == filter.Entity);
        if (filter.Action.Length > 0) query = query.Where(row => row.Action == filter.Action);
        if (request.BeforeSequence is { } before) query = query.Where(value => value.Sequence < before);
        var events = await query.OrderByDescending(value => value.Sequence).Take(request.Limit).ToArrayAsync(cancellationToken).ConfigureAwait(false);
        return events.Select(value => new AuditEventDetails(value.Sequence, value.OccurredAtUtc, value.ActorKind,
            value.ActorUserId, value.EntityType, value.EntityId, value.Action, value.Reason,
            PortableTableCodec.RedactAuditJson(value.BeforeAfterJson))).ToArray();
    }

    public void Add(AppUser user) => db.Add(user);
    public void Update(AppUser user) => db.Update(user);
}
