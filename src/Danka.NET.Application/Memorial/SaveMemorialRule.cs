using Danka.NET.Application.Ledger;
using Danka.NET.Domain.Memorial;
using Zendiator;
using ZenValidation;

namespace Danka.NET.Application.Memorial;

[Common.UseCaseErrors, ZenValidation.Zendiator.ValidateOrThrow(FailFast = true)]
public sealed record SaveMemorialRule(Guid OperationId, Guid RuleSetId, long ExpectedRevision, LeapDayPolicy LeapDayPolicy,
    IReadOnlyList<int> AnniversaryNumbers, DaySchedulePolicy? DayPolicy = null, int ExpectedDayVersion = 0) : ICommand<LedgerSaveResult>
{
    public override string ToString() => nameof(SaveMemorialRule);
}

[ZenValidator]
internal sealed partial class MemorialRuleValidator : Validator<SaveMemorialRule>
{
    protected override void DefineRules(RuleBuilder<SaveMemorialRule> rules)
    {
        rules.For(r => r.RuleSetId).Must(id => id != Guid.Empty).WithMessage("年忌の設定が見つかりません。");
        rules.For(r => r.ExpectedRevision).GreaterThanOrEqualTo(0).WithMessage("「年忌・忌日の設定」を開き直してください。");
        rules.For(r => r.LeapDayPolicy).IsInEnum().WithMessage("うるう年の命日の扱いを選んでください。");
        rules.For(r => r.AnniversaryNumbers).Must(ValidNumbers).WithMessage("年忌は1から999までの重複しない回忌数を一つ以上選んでください。");
        rules.For(r => r.DayPolicy).Must(policy => policy is null or { IsValid: true }).WithErrorCode("DATE_INVALID")
            .WithMessage("毎年存在するお盆の月日を入力してください。");
    }

    private static bool ValidNumbers(IReadOnlyList<int>? numbers) => numbers is { Count: > 0 and <= 999 }
        && numbers.All(number => number is >= 1 and <= 999) && numbers.Distinct().Count() == numbers.Count;
}
