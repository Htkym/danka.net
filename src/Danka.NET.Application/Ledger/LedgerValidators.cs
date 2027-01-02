using Danka.NET.Application.Common;
using Danka.NET.Domain.Records;
using ZenValidation;
using static Danka.NET.Application.Common.InputValidation;

namespace Danka.NET.Application.Ledger;

[ZenValidator]
internal sealed partial class HouseholdInputValidator : Validator<HouseholdInput>
{
    protected override void DefineRules(RuleBuilder<HouseholdInput> rules)
    {
        rules.For(x => x.HouseholdCode).MaxLength(128).WithMessage(InvalidText)
            .Must(InputValidation.IsValidUtf8).WithMessage(InvalidUtf8).WithName("世帯番号");
        rules.For(x => x.HouseholdCode).Must(code => code == null || !code.Any(char.IsControl))
            .WithMessage("世帯番号に改行や制御文字は使用できません。");
        rules.For(x => x.DisplayNameRaw).Cascade(CascadeMode.Stop).NotEmpty().WithMessage(InvalidText)
            .MaxLength(512).WithMessage(InvalidText).Must(InputValidation.IsValidUtf8).WithMessage(InvalidUtf8).WithName("世帯名");
        rules.For(x => x.MaintenanceFeeYen).Must(fee => fee is null or >= 0 and <= 99_999_999)
            .WithMessage("維持費は0〜99,999,999円の範囲で入力してください。");
        rules.For(x => x.GraveStatus).Must(status => Enum.IsDefined(status)).WithMessage("墓の有無を選んでください。");
        rules.For(x => x.BuddhaCountOverride).Must(count => count is null or >= 0 and <= 9999)
            .WithMessage("仏数は0〜9999の範囲で入力してください。");
        rules.For(x => x.PostalCodeRaw).MaxLength(64).WithMessage(InvalidText)
            .Must(InputValidation.IsValidUtf8).WithMessage(InvalidUtf8).WithName("郵便番号");
        rules.For(x => x.AddressRaw).MaxLength(2048).WithMessage(InvalidText)
            .Must(InputValidation.IsValidUtf8).WithMessage(InvalidUtf8).WithName("住所");
        rules.For(x => x.PhoneRaw).MaxLength(128).WithMessage(InvalidText)
            .Must(InputValidation.IsValidUtf8).WithMessage(InvalidUtf8).WithName("電話番号");
        rules.For(x => x.NoteRaw).MaxLength(16384).WithMessage(InvalidText)
            .Must(InputValidation.IsValidUtf8).WithMessage(InvalidUtf8).WithName("備考");
    }
}

[ZenValidator]
internal sealed partial class PersonInputValidator : Validator<PersonInput>
{
    protected override void DefineRules(RuleBuilder<PersonInput> rules)
    {
        rules.For(x => x.NameRaw).Cascade(CascadeMode.Stop).NotEmpty().WithMessage(InvalidText)
            .MaxLength(512).WithMessage(InvalidText).Must(InputValidation.IsValidUtf8).WithMessage(InvalidUtf8).WithName("氏名");
        rules.For(x => x.ReadingRaw).MaxLength(512).WithMessage(InvalidText)
            .Must(InputValidation.IsValidUtf8).WithMessage(InvalidUtf8).WithName("読み");
        rules.For(x => x.PostalCodeRaw).MaxLength(64).WithMessage(InvalidText)
            .Must(InputValidation.IsValidUtf8).WithMessage(InvalidUtf8).WithName("郵便番号");
        rules.For(x => x.AddressRaw).MaxLength(2048).WithMessage(InvalidText)
            .Must(InputValidation.IsValidUtf8).WithMessage(InvalidUtf8).WithName("住所");
        rules.For(x => x.PhoneRaw).MaxLength(128).WithMessage(InvalidText)
            .Must(InputValidation.IsValidUtf8).WithMessage(InvalidUtf8).WithName("電話番号");
        rules.For(x => x.NoteRaw).MaxLength(16384).WithMessage(InvalidText)
            .Must(InputValidation.IsValidUtf8).WithMessage(InvalidUtf8).WithName("備考");
    }
}

[ZenValidator]
internal sealed partial class DeceasedInputValidator : Validator<DeceasedInput>
{
    protected override void DefineRules(RuleBuilder<DeceasedInput> rules)
    {
        rules.For(x => x.SecularNameRaw).Cascade(CascadeMode.Stop).NotEmpty().WithMessage(InvalidText)
            .MaxLength(512).WithMessage(InvalidText).Must(InputValidation.IsValidUtf8).WithMessage(InvalidUtf8).WithName("俗名");
        rules.For(x => x.SecularReadingRaw).MaxLength(512).WithMessage(InvalidText)
            .Must(InputValidation.IsValidUtf8).WithMessage(InvalidUtf8).WithName("俗名の読み");
        rules.For(x => x.RecordedAgeLabel).MaxLength(128).WithMessage(InvalidText)
            .Must(InputValidation.IsValidUtf8).WithMessage(InvalidUtf8).WithName("年齢の種別");
        rules.For(x => x.RecordedAgeText).MaxLength(512).WithMessage(InvalidText)
            .Must(InputValidation.IsValidUtf8).WithMessage(InvalidUtf8).WithName("年齢の原記載");
        rules.For(x => x.NoteRaw).MaxLength(16384).WithMessage(InvalidText)
            .Must(InputValidation.IsValidUtf8).WithMessage(InvalidUtf8).WithName("備考");
        rules.For(x => x.DharmaNameRaw).MaxLength(4096).WithMessage(InvalidText)
            .Must(InputValidation.IsValidUtf8).WithMessage(InvalidUtf8).WithName("戒名・法名");
        rules.For(x => x.DharmaReadingRaw).MaxLength(4096).WithMessage(InvalidText)
            .Must(InputValidation.IsValidUtf8).WithMessage(InvalidUtf8).WithName("戒名・法名の読み");
        rules.For(x => x.DharmaNameRaw).NotEmpty().WithMessage(InvalidText).WithName("戒名・法名")
            .When(x => !string.IsNullOrEmpty(x.DharmaNameRaw) || !string.IsNullOrEmpty(x.DharmaReadingRaw));
        rules.For(x => x.DeathDate).NotNull().WithErrorCode("REFERENCE_INVALID").WithMessage(LedgerRelations.InvalidMessage);
    }
}

[ZenValidator]
internal sealed partial class DharmaNameInputValidator : Validator<DharmaNameInput>
{
    protected override void DefineRules(RuleBuilder<DharmaNameInput> rules)
    {
        rules.For(x => x.Kind).Must(kind => kind is DharmaNameKind.Living or DharmaNameKind.Jugo or DharmaNameKind.Gyakushu)
            .WithErrorCode("REFERENCE_INVALID").WithMessage(LedgerRelations.InvalidMessage);
        rules.For(x => x.NameRaw).Cascade(CascadeMode.Stop).NotEmpty().WithMessage(InvalidText)
            .MaxLength(4096).WithMessage(InvalidText).Must(InputValidation.IsValidUtf8).WithMessage(InvalidUtf8).WithName("生前戒名・法名");
        rules.For(x => x.ReadingRaw).MaxLength(4096).WithMessage(InvalidText)
            .Must(InputValidation.IsValidUtf8).WithMessage(InvalidUtf8).WithName("生前戒名・法名の読み");
        rules.For(x => x.NoteRaw).MaxLength(16384).WithMessage(InvalidText)
            .Must(InputValidation.IsValidUtf8).WithMessage(InvalidUtf8).WithName("授与の備考");
    }
}
