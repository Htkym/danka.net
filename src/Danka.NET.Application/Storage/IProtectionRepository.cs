using Danka.NET.Domain.Records;

namespace Danka.NET.Application.Storage;

public interface IProtectionRepository
{
    ValueTask<ProtectionSettings> GetSettingsAsync(CancellationToken cancellationToken);
    ValueTask<MaintenanceRun?> GetRunAsync(Guid id, CancellationToken cancellationToken);
    ValueTask<MaintenanceRun?> GetLatestRunAsync(MaintenanceKind kind, MaintenanceStatus? status, bool automaticOnly, CancellationToken cancellationToken);
    ValueTask<IReadOnlyList<MaintenanceRun>> ListRecentRunsAsync(int limit, CancellationToken cancellationToken);
    ValueTask<IReadOnlyList<MaintenanceRun>> ListRunningRunsAsync(CancellationToken cancellationToken);
    ValueTask<IReadOnlyList<MaintenanceRun>> ListAutomaticBackupsAsync(CancellationToken cancellationToken);
    void Add(MaintenanceRun run);
}
