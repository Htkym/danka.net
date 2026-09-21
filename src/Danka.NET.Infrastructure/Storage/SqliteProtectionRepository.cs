using Danka.NET.Application.Storage;
using Danka.NET.Domain.Records;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Storage;

internal sealed class SqliteProtectionRepository(DankaDbContext db) : IProtectionRepository
{
    public async ValueTask<ProtectionSettings> GetSettingsAsync(CancellationToken cancellationToken) =>
        await db.Set<ProtectionSettings>().SingleAsync(cancellationToken).ConfigureAwait(false);

    public async ValueTask<MaintenanceRun?> GetRunAsync(Guid id, CancellationToken cancellationToken) =>
        await db.Set<MaintenanceRun>().SingleOrDefaultAsync(run => run.Id == id, cancellationToken).ConfigureAwait(false);

    public async ValueTask<MaintenanceRun?> GetLatestRunAsync(MaintenanceKind kind, MaintenanceStatus? status, bool automaticOnly, CancellationToken cancellationToken) =>
        await db.Set<MaintenanceRun>().Where(run => run.Kind == kind && (status == null || run.Status == status) &&
            (!automaticOnly || run.TriggerKind != MaintenanceTrigger.Manual)).OrderByDescending(run => run.StartedAtUtc).ThenByDescending(run => run.Id)
            .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);

    public async ValueTask<IReadOnlyList<MaintenanceRun>> ListRecentRunsAsync(int limit, CancellationToken cancellationToken)
    {
        if (limit is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(limit));
        return await db.Set<MaintenanceRun>().OrderByDescending(run => run.StartedAtUtc).ThenByDescending(run => run.Id).Take(limit)
            .ToArrayAsync(cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask<IReadOnlyList<MaintenanceRun>> ListRunningRunsAsync(CancellationToken cancellationToken) =>
        await db.Set<MaintenanceRun>().Where(run => run.Status == MaintenanceStatus.Running).ToArrayAsync(cancellationToken).ConfigureAwait(false);

    public async ValueTask<IReadOnlyList<MaintenanceRun>> ListAutomaticBackupsAsync(CancellationToken cancellationToken) =>
        await db.Set<MaintenanceRun>().Where(run => run.Kind == MaintenanceKind.Backup && run.TriggerKind != MaintenanceTrigger.Manual &&
            run.Status == MaintenanceStatus.Succeeded && run.OutputReference != null).OrderByDescending(run => run.StartedAtUtc).ThenByDescending(run => run.Id)
            .ToArrayAsync(cancellationToken).ConfigureAwait(false);

    public void Add(MaintenanceRun run) => db.Add(run);
}
