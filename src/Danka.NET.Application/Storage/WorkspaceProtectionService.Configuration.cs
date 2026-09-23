using Danka.NET.Application.Common;
using Danka.NET.Application.Security;
using Danka.NET.Domain.Records;

namespace Danka.NET.Application.Storage;

public sealed partial class WorkspaceProtectionService
{
    public ValueTask<ProtectionOverview> GetOverviewAsync(CancellationToken cancellationToken = default) =>
        new WorkspaceExecutor(transactions, session, clock).ReadAsync(Permission.ManageSettings, async (transaction, token) =>
        {
            var configuration = Configuration(await transaction.Protection.GetSettingsAsync(token).ConfigureAwait(false));
            var runs = await transaction.Protection.ListRecentRunsAsync(50, token).ConfigureAwait(false);
            return new ProtectionOverview(configuration, transaction.ContentChangeSequence, runs.Select(Details).ToArray());
        }, cancellationToken);

    public async ValueTask<ProtectionConfiguration> SaveConfigurationAsync(SaveProtectionConfiguration request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        InputValidation.Text(request.Reason, "変更理由", 2048, required: true);
        InputValidation.Text(request.BackupDirectory, "保存先", 2048);
        if (request.ExpectedRevision < 1 || request.BackupIntervalMinutes is < 1 or > 1440 || request.RetainedBackupCount is < 1 or > 1000 ||
            request.AutoLockMinutes is < 1 or > 1440 ||
            (request.BackupDirectory is not null && (string.IsNullOrWhiteSpace(request.BackupDirectory) || !Path.IsPathFullyQualified(request.BackupDirectory))))
            throw new UseCaseException("VALIDATION_FAILED", "保存先、実行間隔、保持件数を確認してください。");
        await archiveGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var lease = session.Capture(Permission.ManageSettings);
            var saved = await new WorkspaceExecutor(transactions, session, clock).ExecuteAsync(request.OperationId, "Protection.Configure.v1", Permission.ManageSettings,
                request, async (operation, frozen, token) =>
                {
                    var settings = await operation.Transaction.Protection.GetSettingsAsync(token).ConfigureAwait(false);
                    if (settings.Revision != frozen.ExpectedRevision) throw new UseCaseException("CONFLICT", "保全設定が変更されています。入力を保持して最新の設定を確認してください。");
                    var before = Configuration(settings);
                    settings.BackupTarget = frozen.BackupDirectory is null ? null : Path.TrimEndingDirectorySeparator(Path.GetFullPath(frozen.BackupDirectory));
                    settings.BackupIntervalMinutes = frozen.BackupIntervalMinutes; settings.RetainedBackupCount = frozen.RetainedBackupCount;
                    settings.AutoLockMinutes = frozen.AutoLockMinutes;
                    settings.Revision = checked(settings.Revision + 1);
                    operation.Audit(nameof(ProtectionSettings), settings.Id, "Configure", frozen.Reason, new { before, after = Configuration(settings) });
                    return Configuration(settings);
                }, cancellationToken, committed => session.SetIdleTimeoutIfCurrent(lease, committed.Revision, committed.AutoLockMinutes)).ConfigureAwait(false);
            if (lease.CancellationToken.IsCancellationRequested) return saved;
            var current = await new WorkspaceExecutor(transactions, session, clock).ReadAsync(Permission.ManageSettings,
                async (transaction, token) => Configuration(await transaction.Protection.GetSettingsAsync(token).ConfigureAwait(false)),
                cancellationToken).ConfigureAwait(false);
            session.SetIdleTimeoutIfCurrent(lease, current.Revision, current.AutoLockMinutes);
            if (current.Revision != saved.Revision)
                throw new UseCaseException("CONFLICT", "保全設定がさらに変更されています。最新の設定を確認してください。");
            return saved;
        }
        finally { archiveGate.Release(); }
    }

    private static ProtectionConfiguration Configuration(ProtectionSettings settings) => new(settings.Id, settings.Revision,
        settings.BackupTarget, settings.BackupIntervalMinutes, settings.RetainedBackupCount, settings.AutoLockMinutes);
}
