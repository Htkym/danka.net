using Danka.NET.Application.Common;
using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Records;
using ZenValidation;
using static Danka.NET.Application.Common.InputValidation;

namespace Danka.NET.Application.Burial;

[ZenValidator]
public sealed partial class BurialSiteInputValidator : Validator<BurialSiteInput>
{
    protected override void DefineRules(RuleBuilder<BurialSiteInput> rules)
    {
        rules.For(x => x.NameRaw).Cascade(CascadeMode.Stop).NotEmpty().WithMessage(InvalidText)
            .MaxLength(512).WithMessage(InvalidText).Must(InputValidation.IsValidUtf8).WithMessage(InvalidUtf8).WithName("施設名");
        rules.For(x => x.NoteRaw).MaxLength(16384).WithMessage(InvalidText)
            .Must(InputValidation.IsValidUtf8).WithMessage(InvalidUtf8).WithName("施設の備考");
        rules.For(x => x.Kind).IsInEnum().WithErrorCode("REFERENCE_INVALID").WithMessage(BurialService.InvalidMessage);
    }
}

[ZenValidator]
public sealed partial class LocationInputValidator : Validator<LocationInput>
{
    protected override void DefineRules(RuleBuilder<LocationInput> rules)
    {
        rules.For(x => x.NameRaw).Cascade(CascadeMode.Stop).NotEmpty().WithMessage(InvalidText)
            .MaxLength(512).WithMessage(InvalidText).Must(InputValidation.IsValidUtf8).WithMessage(InvalidUtf8).WithName("階層名");
        rules.For(x => x.CodeRaw).MaxLength(128).WithMessage(InvalidText)
            .Must(InputValidation.IsValidUtf8).WithMessage(InvalidUtf8).WithName("階層番号");
        rules.For(x => x.Kind).Must(kind => Enum.IsDefined(kind) && kind != LocationKind.Root)
            .WithErrorCode("REFERENCE_INVALID").WithMessage(BurialService.InvalidMessage);
    }
}

[ZenValidator]
public sealed partial class BurialSpaceInputValidator : Validator<BurialSpaceInput>
{
    protected override void DefineRules(RuleBuilder<BurialSpaceInput> rules)
    {
        rules.For(x => x.CodeRaw).Cascade(CascadeMode.Stop).NotEmpty().WithMessage(InvalidText)
            .MaxLength(256).WithMessage(InvalidText).Must(InputValidation.IsValidUtf8).WithMessage(InvalidUtf8).WithName("区画番号");
        rules.For(x => x.NoteRaw).MaxLength(16384).WithMessage(InvalidText)
            .Must(InputValidation.IsValidUtf8).WithMessage(InvalidUtf8).WithName("区画の備考");
        rules.For(x => x.CheckReasonRaw).NotEmpty().WithMessage(InvalidText).WithName("確認根拠")
            .When(x => x.CheckStatus == VerificationStatus.Confirmed);
        rules.For(x => x.CheckReasonRaw).MaxLength(4096).WithMessage(InvalidText)
            .Must(InputValidation.IsValidUtf8).WithMessage(InvalidUtf8).WithName("確認根拠");
        rules.For(x => x.RestrictionNoteRaw).MaxLength(4096).WithMessage(InvalidText)
            .Must(InputValidation.IsValidUtf8).WithMessage(InvalidUtf8).WithName("制限の備考");
        rules.For(x => x.Kind).IsInEnum().WithErrorCode("REFERENCE_INVALID").WithMessage(BurialService.InvalidMessage);
        rules.For(x => x.UsageStatus).IsInEnum().WithErrorCode("REFERENCE_INVALID").WithMessage(BurialService.InvalidMessage);
        rules.For(x => x.CheckStatus).IsInEnum().WithErrorCode("REFERENCE_INVALID").WithMessage(BurialService.InvalidMessage);
        rules.For(x => x.RestrictionStatus).IsInEnum().WithErrorCode("REFERENCE_INVALID").WithMessage(BurialService.InvalidMessage);
    }
}

[ZenValidator]
internal sealed partial class BurialPlacementValidator : Validator<BurialPlacement>
{
    protected override void DefineRules(RuleBuilder<BurialPlacement> rules)
    {
        rules.For(x => x.SpaceId).NotEmpty().WithErrorCode("REFERENCE_INVALID").WithMessage(BurialService.InvalidMessage);
        rules.For(x => x.ExpectedRevision).GreaterThanOrEqualTo(1).WithErrorCode("REFERENCE_INVALID").WithMessage(BurialService.InvalidMessage);
    }
}

[ZenValidator]
internal sealed partial class RegisterBurialSpacesValidator : Validator<RegisterBurialSpaces>
{
    protected override void DefineRules(RuleBuilder<RegisterBurialSpaces> rules)
    {
        rules.For(x => x.FirstSpaceId).NotEmpty().WithErrorCode("REFERENCE_INVALID").WithMessage(BurialService.InvalidMessage);
        rules.For(x => x.SiteId).NotEmpty().WithErrorCode("REFERENCE_INVALID").WithMessage(BurialService.InvalidMessage);
        rules.For(x => x.ScopeId).NotEmpty().WithErrorCode("REFERENCE_INVALID").WithMessage(BurialService.InvalidMessage);
        rules.For(x => x.Series).NotNull().WithErrorCode("REFERENCE_INVALID").WithMessage(BurialService.InvalidMessage);
        rules.For(x => x.Kind).IsInEnum().WithErrorCode("REFERENCE_INVALID").WithMessage(BurialService.InvalidMessage);
        rules.For(x => x.Restriction).IsInEnum().WithErrorCode("REFERENCE_INVALID").WithMessage(BurialService.InvalidMessage);
        rules.For(x => x.LocationEvidence).NotEmpty().WithMessage(InvalidText).WithName("確認根拠").When(x => x.LocationEvidence != null);
        rules.For(x => x.LocationEvidence).MaxLength(4096).WithMessage(InvalidText)
            .Must(InputValidation.IsValidUtf8).WithMessage(InvalidUtf8).WithName("確認根拠");
    }
}

[ZenValidator]
internal sealed partial class BurialSeriesValidator : Validator<BurialSeries>
{
    private const string Invalid = "開始番号は0以上、桁数は1～10、件数は1～1,000の範囲で指定してください。";

    protected override void DefineRules(RuleBuilder<BurialSeries> rules)
    {
        rules.For(x => x.Prefix).NotNull().WithErrorCode("BURIAL_SERIES_INVALID").WithMessage(Invalid);
        rules.For(x => x.First).GreaterThanOrEqualTo(0).WithErrorCode("BURIAL_SERIES_INVALID").WithMessage(Invalid);
        rules.For(x => x.Digits).InclusiveBetween(1, 10).WithErrorCode("BURIAL_SERIES_INVALID").WithMessage(Invalid);
        rules.For(x => x.Count).InclusiveBetween(1, 1000).WithErrorCode("BURIAL_SERIES_INVALID").WithMessage(Invalid)
            .Must((in BurialSeries x, int count) => (long)x.First + count - 1 <= int.MaxValue)
            .WithErrorCode("BURIAL_SERIES_INVALID").WithMessage(Invalid);
        rules.For(x => x.Prefix).Must(value => value is not { Length: > 255 }).WithMessage(InvalidText)
            .Must(InputValidation.IsValidUtf8).WithMessage(InvalidUtf8).WithName("区画番号の接頭辞");
    }
}

[ZenValidator]
internal sealed partial class MemorialTabletInputValidator : Validator<MemorialTabletInput>
{
    protected override void DefineRules(RuleBuilder<MemorialTabletInput> rules)
    {
        rules.For(x => x.BurialSpaceId).NotEmpty().WithErrorCode("REFERENCE_INVALID").WithMessage(BurialService.InvalidMessage);
        rules.For(x => x.InscriptionRaw).NotEmpty().WithMessage("故人・世帯・表書きのいずれかを指定してください。")
            .When(x => x.HouseholdId == null && x.DeceasedRecordId == null);
        rules.For(x => x.InscriptionRaw).MaxLength(256).WithMessage(InvalidText)
            .Must(InputValidation.IsValidUtf8).WithMessage(InvalidUtf8).WithName("位牌の表書き");
        rules.For(x => x.NoteRaw).MaxLength(2048).WithMessage(InvalidText)
            .Must(InputValidation.IsValidUtf8).WithMessage(InvalidUtf8).WithName("位牌の備考");
    }
}
