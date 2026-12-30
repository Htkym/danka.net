using Danka.NET.Application.Common;
using ZenValidation;
using static Danka.NET.Application.Common.InputValidation;

namespace Danka.NET.Application.Security;

[ZenValidator]
internal sealed partial class SaveAppUserValidator : Validator<SaveAppUser>
{
    private const string Invalid = "利用者の入力を確認してください。";

    protected override void DefineRules(RuleBuilder<SaveAppUser> rules)
    {
        rules.For(x => x.OperationId).NotEmpty().WithMessage(Invalid);
        rules.For(x => x.Id).NotEmpty().WithMessage(Invalid);
        rules.For(x => x.ExpectedRevision).GreaterThanOrEqualTo(0).WithMessage(Invalid);
        rules.For(x => x.Role).IsInEnum().WithMessage(Invalid);
        rules.For(x => x.Status).IsInEnum().WithMessage(Invalid);
        rules.For(x => x.LoginName).Cascade(CascadeMode.Stop).NotEmpty().WithMessage(InvalidText)
            .MaxLength(128).WithMessage(InvalidText).Must(InputValidation.IsValidUtf8).WithMessage(InvalidUtf8).WithName("利用者名");
        rules.For(x => x.DisplayName).Cascade(CascadeMode.Stop).NotEmpty().WithMessage(InvalidText)
            .MaxLength(512).WithMessage(InvalidText).Must(InputValidation.IsValidUtf8).WithMessage(InvalidUtf8).WithName("表示名");
        rules.For(x => x.Reason).Cascade(CascadeMode.Stop).NotEmpty().WithMessage(InvalidText)
            .MaxLength(2048).WithMessage(InvalidText).Must(InputValidation.IsValidUtf8).WithMessage(InvalidUtf8).WithName("変更理由");
        rules.For(x => x.Password).NotNull().WithErrorCode("PASSWORD_POLICY")
            .WithMessage("新しい利用者にはパスワードを指定してください。").When(x => x.ExpectedRevision == 0);
    }
}

[ZenValidator]
internal sealed partial class GetAuditEventsValidator : Validator<GetAuditEvents>
{
    private const string Invalid = "監査履歴の読込範囲を確認してください。";

    protected override void DefineRules(RuleBuilder<GetAuditEvents> rules)
    {
        rules.For(x => x.Limit).InclusiveBetween(1, 100).WithMessage(Invalid);
        rules.For(x => x.BeforeSequence).Must(before => before is null or > 0).WithMessage(Invalid);
        rules.For(x => x.Conditions).SetValidator<AuditConditionsValidator>();
    }
}

[ZenValidator]
internal sealed partial class AuditConditionsValidator : Validator<AuditConditions>
{
    protected override void DefineRules(RuleBuilder<AuditConditions> rules)
    {
        rules.For(x => x.From).Must((in AuditConditions filter, DateOnly? from) => from == null || filter.To == null || from <= filter.To)
            .WithErrorCode("DATE_INVALID").WithMessage("開始日は終了日以前の日付を指定してください。");
        rules.For(x => x.Time).MaxLength(64).WithMessage(InvalidText).WithName("日時");
        rules.For(x => x.Time).Must(InputValidation.IsValidUtf8).WithMessage(InvalidUtf8).WithName("日時");
        rules.For(x => x.Entity).MaxLength(256).WithMessage(InvalidText).WithName("対象の種類");
        rules.For(x => x.Entity).Must(InputValidation.IsValidUtf8).WithMessage(InvalidUtf8).WithName("対象の種類");
        rules.For(x => x.Action).MaxLength(256).WithMessage(InvalidText).WithName("操作");
        rules.For(x => x.Action).Must(InputValidation.IsValidUtf8).WithMessage(InvalidUtf8).WithName("操作");
    }
}
