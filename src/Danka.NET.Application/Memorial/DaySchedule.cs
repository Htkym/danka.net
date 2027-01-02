using Danka.NET.Application.Common;
using Danka.NET.Application.Security;
using Danka.NET.Domain.Memorial;
using Danka.NET.Domain.Records;
using Zendiator;

namespace Danka.NET.Application.Memorial;

public sealed record DayRuleDetails(Guid Id, int Version, DaySchedulePolicy Policy, DateTimeOffset ConfirmedAtUtc, string Confirmation)
{
    internal static DayRuleDetails From(DayScheduleRule rule) => new(rule.Id, rule.Version,
        new(rule.IncludeDeathDay, rule.ObonMonth, rule.ObonDay, rule.ObonAfterFortyNine), rule.ConfirmedAtUtc, rule.ConfirmationNoteRaw ?? "");
    public override string ToString() => nameof(DayRuleDetails);
}

public sealed record GetDayRule : IQuery<DayRuleDetails?>;

public sealed record ConfirmDayRule(Guid OperationId, int ExpectedVersion, DaySchedulePolicy Policy, string Confirmation)
    : ICommand<DayRuleDetails>
{
    public override string ToString() => nameof(ConfirmDayRule);
}

[Handler]
public sealed class GetDayRuleHandler(MemorialService service) : IQueryHandler<GetDayRule, DayRuleDetails?>
{
    public ValueTask<DayRuleDetails?> HandleAsync(GetDayRule request, CancellationToken cancellationToken) =>
        service.GetDayRuleAsync(cancellationToken);
}

[Handler]
public sealed class ConfirmDayRuleHandler(MemorialService service) : ICommandHandler<ConfirmDayRule, DayRuleDetails>
{
    public ValueTask<DayRuleDetails> HandleAsync(ConfirmDayRule request, CancellationToken cancellationToken) =>
        service.ConfirmDayRuleAsync(request, cancellationToken);
}

public sealed partial class MemorialService
{
    public ValueTask<DayRuleDetails?> GetDayRuleAsync(CancellationToken cancellationToken = default) =>
        executor.ReadAsync<DayRuleDetails?>(Permission.Read, async (transaction, token) =>
            await transaction.Memorials.LatestDayRuleAsync(token).ConfigureAwait(false) is { } rule ? DayRuleDetails.From(rule) : null,
            cancellationToken);

    public ValueTask<DayRuleDetails> ConfirmDayRuleAsync(ConfirmDayRule request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Policy is not { IsValid: true }) throw new UseCaseException("DATE_INVALID", "毎年存在する初盆の月日を入力してください。");
        InputValidation.Text(request.Confirmation, "忌日の数え方の確認根拠", 2048, required: true);
        return executor.ExecuteAsync<ConfirmDayRule, DayRuleDetails>(request.OperationId, "Memorial.ConfirmDayRule.v1",
            Permission.ConfirmMemorialRules, request, async (operation, input, token) =>
            {
                var repository = operation.Transaction.Memorials;
                var previous = await repository.LatestDayRuleAsync(token).ConfigureAwait(false);
                if ((previous?.Version ?? 0) != input.ExpectedVersion)
                    throw new UseCaseException("CONFLICT", "忌日の設定が更新されています。最新の版を確認してください。");
                var rule = new DayScheduleRule
                {
                    Id = Guid.NewGuid(), Version = checked(input.ExpectedVersion + 1), ConfirmedByUserId = operation.ActorId,
                    ConfirmedAtUtc = operation.Time, ConfirmationNoteRaw = input.Confirmation,
                    IncludeDeathDay = input.Policy.IncludeDeathDay, ObonMonth = input.Policy.ObonMonth,
                    ObonDay = input.Policy.ObonDay, ObonAfterFortyNine = input.Policy.ObonAfterFortyNine
                };
                repository.Add(rule);
                var before = previous is null ? null : DayRuleDetails.From(previous);
                var after = DayRuleDetails.From(rule);
                operation.Audit(nameof(DayScheduleRule), rule.Id, "Confirm", input.Confirmation, new { before, after });
                return after;
            }, cancellationToken);
    }
}
