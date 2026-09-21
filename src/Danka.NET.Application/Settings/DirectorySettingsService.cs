using Danka.NET.Application.Common;
using Danka.NET.Application.Security;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Records;

namespace Danka.NET.Application.Settings;

public sealed class DirectorySettingsService(IWorkspaceTransactionFactory transactions, AuthenticationSession session, TimeProvider? timeProvider = null)
{
    private readonly WorkspaceExecutor executor = new(transactions, session, timeProvider ?? TimeProvider.System);

    public ValueTask<DirectorySettings> GetAsync(CancellationToken cancellationToken = default) =>
        executor.ReadAsync(Permission.Read, async (transaction, token) =>
            new DirectorySettings(transaction.Directory.Metadata.TempleNameRaw, transaction.ContentChangeSequence,
                (await transaction.Directory.ListLookupsAsync(token).ConfigureAwait(false)).Select(Details).ToArray()), cancellationToken);

    public ValueTask<DirectorySettings> SaveTempleNameAsync(SaveTempleName request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        InputValidation.Text(request.TempleNameRaw, "寺院名", 512, required: true);
        InputValidation.Text(request.Reason, "変更理由", 2048, required: true);
        if (request.ExpectedContentSequence < 0) throw Conflict();
        return executor.ExecuteAsync(request.OperationId, "Directory.TempleName.v1", Permission.ManageSettings, request,
            async (operation, frozen, token) =>
            {
                if (operation.Transaction.ContentChangeSequence != frozen.ExpectedContentSequence) throw Conflict();
                var repository = operation.Transaction.Directory;
                var before = repository.Metadata.TempleNameRaw;
                repository.Metadata.TempleNameRaw = frozen.TempleNameRaw;
                operation.Audit(nameof(DatasetMetadata), repository.Metadata.DatasetId, "RenameTemple", frozen.Reason,
                    new { before, after = frozen.TempleNameRaw });
                return new DirectorySettings(frozen.TempleNameRaw, operation.ResultContentSequence,
                    (await repository.ListLookupsAsync(token).ConfigureAwait(false)).Select(Details).ToArray());
            }, cancellationToken);
    }

    public ValueTask<LookupOption> SaveLookupAsync(SaveHouseholdLookup request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        InputValidation.Text(request.Code, "コード", 64, required: true);
        InputValidation.Text(request.LabelRaw, "名称", 512, required: true);
        InputValidation.Text(request.Reason, "変更理由", 2048, required: true);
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
                value.Code = frozen.Code; value.LabelRaw = frozen.LabelRaw; value.SortOrder = frozen.SortOrder; value.IsActive = frozen.IsActive;
                if (existing is null) repository.Add(value); else repository.Update(value);
                var result = Details(value) with { Revision = checked(frozen.ExpectedRevision + 1) };
                operation.Audit(nameof(BasicLookup), value.Id, existing is null ? "Create" : "Update", frozen.Reason, new { before, after = result });
                return result;
            }, cancellationToken);
    }

    private static LookupOption Details(BasicLookup value) => new(value.Id, value.Revision, value.Kind, value.Code, value.LabelRaw, value.SortOrder, value.IsActive);
    private static UseCaseException Conflict() => new("CONFLICT", "設定が変更されています。入力を保持して最新の内容を確認してください。");
}
