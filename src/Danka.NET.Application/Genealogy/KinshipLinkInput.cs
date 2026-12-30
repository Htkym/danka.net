using Danka.NET.Application.Common;
using Danka.NET.Domain.Genealogy;
using Danka.NET.Domain.Records;
using ZenMapper;
using ZenValidation;
using static Danka.NET.Application.Common.InputValidation;

namespace Danka.NET.Application.Genealogy;

public sealed record KinshipLinkInput(Guid FirstPersonId, Guid SecondPersonId, KinshipKind Kind,
    LineageKind LineageKind = LineageKind.Standard, string? RelationLabelRaw = null, int SortOrder = 0, string? NoteRaw = null)
{
    public Guid? LabelTarget(Guid? head) => FirstPersonId == head ? SecondPersonId : SecondPersonId == head ? FirstPersonId
        : Kind == KinshipKind.ParentChild ? SecondPersonId : null;

    public override string ToString() => nameof(KinshipLinkInput);
}

public sealed record KinshipLinkDetails(Guid Id, long Revision, KinshipLinkInput Input, bool IsDeleted)
{
    public FamilyConnection ToConnection() => new(Id, Input.FirstPersonId, Input.SecondPersonId, Input.Kind, Input.LineageKind, Input.SortOrder);
}

internal sealed class GenealogyMappingProfile : Profile
{
    public GenealogyMappingProfile()
    {
        CreateMap<KinshipLink, KinshipLinkInput>();
        CreateMap<KinshipLink, KinshipLinkDetails>().ForMember(d => d.Input, o => o.MapFrom(s => s));
    }
}

[ZenValidator]
internal sealed partial class KinshipLinkInputValidator : Validator<KinshipLinkInput>
{
    private const string SelectPerson = "つなぐ相手を選んでください。";

    protected override void DefineRules(RuleBuilder<KinshipLinkInput> rules)
    {
        rules.For(x => x.FirstPersonId).NotEmpty().WithMessage(SelectPerson);
        rules.For(x => x.SecondPersonId).NotEmpty().WithMessage(SelectPerson)
            .Must((in KinshipLinkInput link, Guid other) => link.FirstPersonId != other)
            .WithErrorCode("KINSHIP_SELF").WithMessage("同じ人同士はつなげません。別の人を選んでください。");
        rules.For(x => x.LineageKind).Must((in KinshipLinkInput link, LineageKind lineage) => link.Kind switch
        {
            KinshipKind.ParentChild => lineage is LineageKind.Standard or LineageKind.Adopted,
            KinshipKind.Spouse => lineage is LineageKind.Standard or LineageKind.FormerSpouse,
            _ => false
        }).WithMessage("親子と配偶者の区分を確認してください。");
        rules.For(x => x.RelationLabelRaw).MaxLength(128).WithMessage(InvalidText)
            .Must(InputValidation.IsValidUtf8).WithMessage(InvalidUtf8).WithName("続柄");
        rules.For(x => x.NoteRaw).MaxLength(4096).WithMessage(InvalidText)
            .Must(InputValidation.IsValidUtf8).WithMessage(InvalidUtf8).WithName("備考");
    }
}
