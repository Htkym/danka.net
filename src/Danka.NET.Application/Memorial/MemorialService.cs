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
        return executor.ExecuteAsync(request.OperationId, "MemorialRule.Save.v2", Permission.EditLedger, request, SaveCoreAsync, cancellationToken);
    }

    public static void ValidateSave(SaveMemorialRule request) =>
        ValidationGuard.EnsureValid(MemorialRuleValidator.ValidateFirst(request));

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
            ?? throw new UseCaseException("RULE_NOT_FOUND", "指定した年忌の設定が見つかりません。");
        var items = await transaction.Memorials.ItemsAsync(row.Id, token).ConfigureAwait(false);
        var input = await transaction.Memorials.ReadInputsAsync(targetYear, items, token).ConfigureAwait(false);
        try { return (MemorialCalculator.Calculate(targetYear, ToSnapshot(row, items), input, transaction.ContentChangeSequence, now), input); }
        catch (DomainValidationException) { throw new UseCaseException("MEMORIAL_CALCULATION_INVALID", "年忌対象者一覧を表示できません。年忌の設定と過去帳を確認してください。"); }
    }

    private static async ValueTask<LedgerSaveResult> SaveCoreAsync(WorkspaceOperation operation, SaveMemorialRule request, CancellationToken token)
    {
        var repository = operation.Transaction.Memorials;
        var existing = await repository.FindAsync(request.RuleSetId, token).ConfigureAwait(false);
        if (request.ExpectedRevision == 0 ? existing is not null :
            existing is null || existing.Revision != request.ExpectedRevision || existing.Status != RuleSetStatus.Confirmed)
            throw Conflict();

        var row = existing ?? new MemorialRuleSet
        {
            Id = request.RuleSetId, RuleSetCode = request.RuleSetId.ToString("N"), Version = 1,
            NameRaw = "年忌の設定", Status = RuleSetStatus.Confirmed
        };
        var items = existing is null ? [] : (await repository.ItemsAsync(row.Id, token).ConfigureAwait(false)).ToList();
        var before = existing is null ? null : ToSnapshot(row, items);
        row.LeapDayPolicy = request.LeapDayPolicy;
        row.EffectiveFromTargetYear = 1;
        row.EffectiveToTargetYear = 9999;
        row.ConfirmedByUserId = operation.ActorId;
        row.ConfirmedAtUtc = operation.Time;
        if (existing is null) repository.Add(row); else repository.Update(row);

        var numbers = request.AnniversaryNumbers.ToHashSet();
        foreach (var item in items)
        {
            var number = MemorialYearMath.AnniversaryNumber(item.YearOffset, item.Label);
            if (number > 999) continue;
            item.IsEnabled = numbers.Remove(number);
            item.SortOrder = number;
        }
        foreach (var number in numbers.Order())
        {
            var item = MemorialYearMath.CreateItem(row.Id, number);
            if (items.Any(other => other.ItemCode == item.ItemCode)) item.ItemCode = item.Id.ToString("N");
            repository.Add(item);
            items.Add(item);
        }

        operation.Audit(nameof(MemorialRuleSet), row.Id, existing is null ? "Create" : "Update",
            new { before, after = ToSnapshot(row, items.OrderBy(i => i.SortOrder).ToArray()) });
        if (request.DayPolicy is { } policy)
            await SaveDayRuleAsync(operation, request.ExpectedDayVersion, policy, token).ConfigureAwait(false);
        return new(row.Id, checked(request.ExpectedRevision + 1), operation.ResultContentSequence);
    }

    private static MemorialRuleDetails ToDetails(MemorialRuleSet row, IReadOnlyList<MemorialRuleItem> items) =>
        new(row.Id, row.Revision, row.RuleSetCode, row.NameRaw, ToSnapshot(row, items), row.ConfirmationNoteRaw);

    internal static MemorialRuleSnapshot ToSnapshot(MemorialRuleSet row, IReadOnlyList<MemorialRuleItem> items) =>
        new(row.Id, row.Version, row.EffectiveFromTargetYear, row.EffectiveToTargetYear, row.Status, row.LeapDayPolicy,
            row.ConfirmedByUserId, row.ConfirmedAtUtc, items.Select(value => new MemorialRuleItemSnapshot(value.Id, value.ItemCode, value.Label, value.YearOffset, value.SortOrder, value.IsEnabled)).ToArray());

    private static UseCaseException Invalid() => new("VALIDATION_FAILED", "年忌の設定の入力を確認してください。");
    private static UseCaseException Conflict() => new("CONFLICT", "保存先の内容が変更されています。入力を保持したまま最新の内容を確認してください。");
}
