using Danka.NET.Application.Common;
using Danka.NET.Application.Ledger;
using Danka.NET.Application.Security;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Common;
using Danka.NET.Domain.Memorial;
using Danka.NET.Domain.Records;

namespace Danka.NET.Application.Memorial;

public sealed partial class MemorialService
{
    private readonly WorkspaceExecutor executor;
    private readonly TimeProvider clock;

    public MemorialService(IWorkspaceTransactionFactory transactions, AuthenticationSession session, TimeProvider? timeProvider = null)
    {
        clock = timeProvider ?? TimeProvider.System;
        executor = new(transactions, session, clock);
    }

    public ValueTask<LedgerSaveResult> SaveAsync(SaveMemorialRule request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateSave(request);
        return executor.ExecuteAsync(request.OperationId, "MemorialRule.Save.v1", Permission.ConfirmMemorialRules, request, SaveCoreAsync, cancellationToken);
    }

    public ValueTask<LedgerSaveResult> SetStatusAsync(SetMemorialRuleStatus request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        InputValidation.Text(request.Reason, "確認・引退理由", 2048, required: true);
        if (request.RuleSetId == Guid.Empty || request.ExpectedRevision < 1 || request.Status is not (RuleSetStatus.Confirmed or RuleSetStatus.Retired))
            throw Invalid();
        return executor.ExecuteAsync(request.OperationId, "MemorialRule.SetStatus.v1", Permission.ConfirmMemorialRules, request, SetStatusCoreAsync, cancellationToken);
    }

    public ValueTask<IReadOnlyList<MemorialRuleDetails>> ListAsync(CancellationToken cancellationToken = default) =>
        executor.ReadAsync<IReadOnlyList<MemorialRuleDetails>>(Permission.Read, async (transaction, token) =>
        {
            var rows = await transaction.Memorials.ListAsync(token).ConfigureAwait(false);
            var details = new List<MemorialRuleDetails>(rows.Count);
            foreach (var row in rows)
                details.Add(ToDetails(row, await transaction.Memorials.ItemsAsync(row.Id, token).ConfigureAwait(false)));
            return details;
        }, cancellationToken);

    public ValueTask<MemorialCandidateBatch> CalculateAsync(int targetYear, Guid ruleSetId, CancellationToken cancellationToken = default) =>
        executor.ReadAsync(Permission.Read, async (transaction, token) =>
            (await CalculateCoreAsync(transaction, targetYear, ruleSetId, clock.GetUtcNow(), token).ConfigureAwait(false)).Batch, cancellationToken);

    public ValueTask<MemorialSheet> PrepareAsync(int targetYear, Guid ruleSetId, CancellationToken cancellationToken = default) =>
        executor.ReadAsync(Permission.Read, (transaction, token) =>
            MemorialSheet.ReadAsync(transaction, targetYear, ruleSetId, clock.GetUtcNow(), token), cancellationToken);

    internal static async ValueTask<(MemorialCandidateBatch Batch, IReadOnlyList<MemorialInput> Inputs)> CalculateCoreAsync(
        IReadOnlyWorkspaceTransaction transaction, int targetYear, Guid ruleSetId, DateTimeOffset now, CancellationToken token)
    {
        if (ruleSetId == Guid.Empty) throw Invalid();
        var row = await transaction.Memorials.FindAsync(ruleSetId, token).ConfigureAwait(false)
            ?? throw new UseCaseException("RULE_NOT_FOUND", "指定した年忌規則が見つかりません。");
        var items = await transaction.Memorials.ItemsAsync(row.Id, token).ConfigureAwait(false);
        var input = await transaction.Memorials.ReadInputsAsync(targetYear, items, token).ConfigureAwait(false);
        try { return (MemorialCalculator.Calculate(targetYear, ToSnapshot(row, items), input, transaction.ContentChangeSequence, now), input); }
        catch (DomainValidationException) { throw new UseCaseException("MEMORIAL_CALCULATION_INVALID", "年忌候補を計算できません。規則と過去帳を確認してください。"); }
    }

    private static async ValueTask<LedgerSaveResult> SaveCoreAsync(WorkspaceOperation operation, SaveMemorialRule request, CancellationToken token)
    {
        if (request.RuleSetId == Guid.Empty || request.ExpectedRevision < 0) throw Invalid();
        var repository = operation.Transaction.Memorials;
        var existing = await repository.FindAsync(request.RuleSetId, token).ConfigureAwait(false);
        if (request.ExpectedRevision == 0 ? existing is not null : existing is null || existing.Revision != request.ExpectedRevision) throw Conflict();
        if (existing is not null && existing.Status != RuleSetStatus.Draft)
            throw new UseCaseException("RULE_FINALIZED", "確認済みまたは引退済みの規則は変更できません。新しい規則版を作成してください。");

        var allRules = await repository.ListAsync(token).ConfigureAwait(false);
        if (existing is null && allRules.Any(value => value.RuleSetCode == request.RuleSetCode && value.Version == request.Version))
            throw new UseCaseException("RULE_VERSION_DUPLICATE", "同じ規則コードと版はすでに登録されています。");
        if (existing is not null && (existing.RuleSetCode != request.RuleSetCode || existing.Version != request.Version))
            throw new UseCaseException("RULE_IDENTITY_IMMUTABLE", "下書きの規則コードと版は変更できません。");

        IReadOnlyList<MemorialRuleItem> oldItems = existing is null ? [] : await repository.ItemsAsync(existing.Id, token).ConfigureAwait(false);
        var oldById = oldItems.ToDictionary(value => value.Id);
        var before = existing is null ? null : ToDetails(existing, oldItems);
        var row = existing ?? new MemorialRuleSet { Id = request.RuleSetId, Status = RuleSetStatus.Draft };
        row.RuleSetCode = request.RuleSetCode;
        row.Version = request.Version;
        row.NameRaw = request.NameRaw;
        row.EffectiveFromTargetYear = request.EffectiveFromTargetYear;
        row.EffectiveToTargetYear = request.EffectiveToTargetYear;
        row.LeapDayPolicy = request.LeapDayPolicy;
        row.Status = RuleSetStatus.Draft;
        row.ConfirmedByUserId = null;
        row.ConfirmedAtUtc = null;
        row.ConfirmationNoteRaw = null;
        if (existing is null) repository.Add(row); else repository.Update(row);

        foreach (var input in request.Items)
        {
            if (oldById.Remove(input.Id, out var item))
            {
                item.ItemCode = input.ItemCode;
                item.Label = input.Label;
                item.YearOffset = input.YearOffset;
                item.SortOrder = input.SortOrder;
                item.IsEnabled = input.IsEnabled;
            }
            else
                repository.Add(new MemorialRuleItem { Id = input.Id, RuleSetId = row.Id, ItemCode = input.ItemCode, Label = input.Label, YearOffset = input.YearOffset, SortOrder = input.SortOrder, IsEnabled = input.IsEnabled });
        }
        foreach (var item in oldById.Values) repository.Remove(item);

        operation.Audit(nameof(MemorialRuleSet), row.Id, existing is null ? "CreateDraft" : "UpdateDraft", request.Reason,
            new { before, after = new { request.RuleSetCode, request.Version, request.NameRaw, request.EffectiveFromTargetYear, request.EffectiveToTargetYear, request.LeapDayPolicy, request.Items } });
        return new(row.Id, checked(request.ExpectedRevision + 1), operation.ResultContentSequence);
    }

    private static async ValueTask<LedgerSaveResult> SetStatusCoreAsync(WorkspaceOperation operation, SetMemorialRuleStatus request, CancellationToken token)
    {
        var row = await operation.Transaction.Memorials.FindAsync(request.RuleSetId, token).ConfigureAwait(false);
        if (row is null || row.Revision != request.ExpectedRevision) throw Conflict();
        if (request.Status == RuleSetStatus.Confirmed)
        {
            if (row.Status != RuleSetStatus.Draft) throw Finalized();
            var items = await operation.Transaction.Memorials.ItemsAsync(row.Id, token).ConfigureAwait(false);
            if (!items.Any(value => value.IsEnabled)) throw new UseCaseException("RULE_ITEMS_REQUIRED", "確定する規則には有効な年忌項目が必要です。");
            row.Status = RuleSetStatus.Confirmed;
            row.ConfirmedByUserId = operation.ActorId;
            row.ConfirmedAtUtc = operation.Time;
            row.ConfirmationNoteRaw = request.Reason;
            operation.Transaction.Memorials.Update(row);
            operation.Audit(nameof(MemorialRuleSet), row.Id, "Confirm", request.Reason, new { before = RuleSetStatus.Draft, after = RuleSetStatus.Confirmed });
        }
        else
        {
            if (row.Status != RuleSetStatus.Confirmed) throw Finalized();
            row.Status = RuleSetStatus.Retired;
            operation.Transaction.Memorials.Update(row);
            operation.Audit(nameof(MemorialRuleSet), row.Id, "Retire", request.Reason, new { before = RuleSetStatus.Confirmed, after = RuleSetStatus.Retired });
        }
        return new(row.Id, checked(request.ExpectedRevision + 1), operation.ResultContentSequence);
    }

    private static void ValidateSave(SaveMemorialRule request)
    {
        if (request.RuleSetId == Guid.Empty || request.ExpectedRevision < 0 || request.Items is null || !Enum.IsDefined(request.LeapDayPolicy)) throw Invalid();
        InputValidation.Text(request.RuleSetCode, "規則コード", 128, required: true);
        InputValidation.Text(request.NameRaw, "規則名", 512, required: true);
        InputValidation.Text(request.Reason, "変更理由", 2048, required: request.ExpectedRevision != 0);
        var ids = new HashSet<Guid>();
        var codes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in request.Items)
        {
            if (item is null || item.Id == Guid.Empty || !ids.Add(item.Id) || !codes.Add(item.ItemCode) || item.YearOffset is < 1 or > 9998) throw Invalid();
            InputValidation.Text(item.ItemCode, "規則項目コード", 128, required: true);
            InputValidation.Text(item.Label, "規則項目名", 512, required: true);
        }
        var issues = new MemorialRuleSnapshot(request.RuleSetId, request.Version, request.EffectiveFromTargetYear, request.EffectiveToTargetYear,
            RuleSetStatus.Draft, request.LeapDayPolicy, null, null, request.Items).Validate();
        if (issues.Count != 0) throw Invalid();
    }

    private static MemorialRuleDetails ToDetails(MemorialRuleSet row, IReadOnlyList<MemorialRuleItem> items) =>
        new(row.Id, row.Revision, row.RuleSetCode, row.NameRaw, ToSnapshot(row, items), row.ConfirmationNoteRaw);

    internal static MemorialRuleSnapshot ToSnapshot(MemorialRuleSet row, IReadOnlyList<MemorialRuleItem> items) =>
        new(row.Id, row.Version, row.EffectiveFromTargetYear, row.EffectiveToTargetYear, row.Status, row.LeapDayPolicy,
            row.ConfirmedByUserId, row.ConfirmedAtUtc, items.Select(value => new MemorialRuleItemSnapshot(value.Id, value.ItemCode, value.Label, value.YearOffset, value.SortOrder, value.IsEnabled)).ToArray());

    private static UseCaseException Invalid() => new("VALIDATION_FAILED", "年忌規則の入力を確認してください。");
    private static UseCaseException Conflict() => new("CONFLICT", "保存先の内容が変更されています。入力を保持したまま最新の内容を確認してください。");
    private static UseCaseException Finalized() => new("RULE_FINALIZED", "確認済みまたは引退済みの規則は変更できません。新しい規則版を作成してください。");
}
