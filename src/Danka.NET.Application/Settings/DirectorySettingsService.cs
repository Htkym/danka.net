using Danka.NET.Application.Common;
using Danka.NET.Application.Security;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Records;

namespace Danka.NET.Application.Settings;

public sealed class DirectorySettingsService(IWorkspaceTransactionFactory transactions, AuthenticationSession session, TimeProvider? timeProvider = null)
{
    private readonly WorkspaceExecutor executor = new(transactions, session, timeProvider ?? TimeProvider.System);

    public static void ValidateName(string name) => InputValidation.Text(name, "名前", 512, required: true);

    public ValueTask<DirectorySettings> GetAsync(CancellationToken cancellationToken = default) =>
        executor.ReadAsync(Permission.Read, async (transaction, token) =>
            new DirectorySettings(transaction.Directory.Metadata.TempleNameRaw, transaction.ContentChangeSequence,
                (await transaction.Directory.ListLookupsAsync(token).ConfigureAwait(false)).Select(Details).ToArray()), cancellationToken);

    public ValueTask<DirectorySettings> SaveTempleNameAsync(SaveTempleName request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateName(request.TempleNameRaw);
        if (request.ExpectedContentSequence < 0) throw Conflict();
        if (request.AutoLockMinutes is < 1 or > 1440)
            throw new UseCaseException("VALIDATION_FAILED", "自動ロックまでの時間は1分から1,440分までの整数で入力してください。");
        var lease = session.Capture(Permission.ManageSettings);
        ProtectionSettings? protection = null;
        return executor.ExecuteAsync(request.OperationId, "Directory.TempleName.v1", Permission.ManageSettings, request,
            async (operation, frozen, token) =>
            {
                if (operation.Transaction.ContentChangeSequence != frozen.ExpectedContentSequence) throw Conflict();
                var repository = operation.Transaction.Directory;
                var before = repository.Metadata.TempleNameRaw;
                if (frozen.AutoLockMinutes is { } minutes)
                {
                    protection = await operation.Transaction.Protection.GetSettingsAsync(token).ConfigureAwait(false);
                    operation.Audit(nameof(ProtectionSettings), protection.Id, "Configure",
                        new { before = new { protection.AutoLockMinutes }, after = new { AutoLockMinutes = minutes } });
                    protection.AutoLockMinutes = minutes;
                }
                if (before != frozen.TempleNameRaw || protection is null)
                {
                    repository.Metadata.TempleNameRaw = frozen.TempleNameRaw;
                    operation.Audit(nameof(DatasetMetadata), repository.Metadata.DatasetId, "RenameTemple",
                        new { before, after = frozen.TempleNameRaw });
                }
                return new DirectorySettings(frozen.TempleNameRaw, operation.ResultContentSequence,
                    (await repository.ListLookupsAsync(token).ConfigureAwait(false)).Select(Details).ToArray());
            }, cancellationToken, _ =>
            {
                if (protection is not null) session.SetIdleTimeoutIfCurrent(lease, protection.Revision, protection.AutoLockMinutes);
            });
    }

    public ValueTask<LookupOption> SaveLookupAsync(SaveHouseholdLookup request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        InputValidation.Text(request.Code, "コード", 64);
        ValidateName(request.LabelRaw);
        if (request.Id == Guid.Empty || request.ExpectedRevision < 0 || !Enum.IsDefined(request.Kind))
            throw new UseCaseException("VALIDATION_FAILED", "地区・区分の入力を確認してください。");
        return executor.ExecuteAsync(request.OperationId, "Directory.Lookup.v1", Permission.ManageSettings, request,
            async (operation, frozen, token) =>
            {
                var repository = operation.Transaction.Directory;
                var existing = await repository.FindLookupAsync(frozen.Id, token).ConfigureAwait(false);
                if (frozen.ExpectedRevision == 0 ? existing is not null : existing is null || existing.Revision != frozen.ExpectedRevision) throw Conflict();
                if (existing is not null && existing.Kind != frozen.Kind)
                    throw new UseCaseException("LOOKUP_KIND_IMMUTABLE", "登録済みの地区・区分の種類は変更できません。");
                var before = existing is null ? null : Details(existing);
                var value = existing ?? new BasicLookup { Id = frozen.Id, Kind = frozen.Kind };
                value.Code = !string.IsNullOrWhiteSpace(frozen.Code) ? frozen.Code :
                    existing?.Code ?? NextCode(frozen.Kind, await repository.ListLookupsAsync(token).ConfigureAwait(false));
                value.LabelRaw = frozen.LabelRaw;
                value.SortOrder = frozen.SortOrder;
                value.IsActive = frozen.IsActive;
                if (existing is null) repository.Add(value); else repository.Update(value);
                var result = Details(value) with { Revision = checked(frozen.ExpectedRevision + 1) };
                operation.Audit(nameof(BasicLookup), value.Id, existing is null ? "Create" : "Update", new { before, after = result });
                return result;
            }, cancellationToken);
    }

    private static string NextCode(LookupKind kind, IReadOnlyList<BasicLookup> lookups)
    {
        var codes = lookups.Where(row => row.Kind == kind).Select(row => row.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var prefix = kind == LookupKind.District ? "D" : "C";
        for (var i = 1; ; i++)
        {
            var code = $"{prefix}-{i:000}";
            if (!codes.Contains(code)) return code;
        }
    }

    public ValueTask<DirectorySettings> MoveLookupAsync(MoveHouseholdLookup request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return executor.ExecuteAsync(request.OperationId, "Directory.MoveLookup.v1", Permission.ManageSettings, request,
            async (operation, frozen, token) =>
            {
                var repository = operation.Transaction.Directory;
                var rows = (await repository.ListLookupsAsync(token).ConfigureAwait(false)).ToArray();
                var index = Array.FindIndex(rows, row => row.Id == frozen.Id);
                var neighbor = index + (frozen.Up ? -1 : 1);
                if (index < 0 || neighbor < 0 || neighbor >= rows.Length ||
                    rows[index].Revision != frozen.ExpectedRevision || rows[neighbor].Id != frozen.NeighborId ||
                    rows[neighbor].Revision != frozen.ExpectedNeighborRevision || rows[index].Kind != rows[neighbor].Kind)
                    throw Conflict();
                (rows[index], rows[neighbor]) = (rows[neighbor], rows[index]);
                var result = rows.Select(Details).ToArray();
                var order = 0;
                for (var i = 0; i < rows.Length; i++)
                {
                    var row = rows[i];
                    if (row.Kind != rows[index].Kind) continue;
                    order++;
                    if (row.SortOrder == order) continue;
                    var before = result[i];
                    row.SortOrder = order;
                    repository.Update(row);
                    var after = Details(row) with { Revision = checked(row.Revision + 1) };
                    operation.Audit(nameof(BasicLookup), row.Id, "Reorder", new { before, after });
                    result[i] = after;
                }
                return new DirectorySettings(repository.Metadata.TempleNameRaw, operation.ResultContentSequence, result);
            }, cancellationToken);
    }

    private static LookupOption Details(BasicLookup value) => new(value.Id, value.Revision, value.Kind, value.Code, value.LabelRaw, value.SortOrder, value.IsActive);
    private static UseCaseException Conflict() => new("CONFLICT", "設定が変更されています。入力を保持して最新の内容を確認してください。");
}
