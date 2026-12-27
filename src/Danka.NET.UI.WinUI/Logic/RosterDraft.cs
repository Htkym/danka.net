using Danka.NET.Application.Ledger;
using Danka.NET.Domain.Records;

namespace Danka.NET.UI.WinUI;

internal abstract record RosterDraft(Guid Id, long Revision, bool Deleted)
{
    public sealed record Family(HouseholdDetails Value) : RosterDraft(Value.Id, Value.Revision, Value.IsDeleted)
    {
        public static InitialFamilyMember Blank { get; } = new(new(""));
        public IReadOnlyList<InitialFamilyMember> Initial { get; init; } = Value.Revision == 0 ? (InitialFamilyMember[])[Blank] : [];
        public bool RegisterTogether => Initial.Count > 1 || Initial.Count == 1 && Initial[0] != Blank;
    }
    public sealed record Member(PersonDetails Value, DateInput Birth) : RosterDraft(Value.Id, Value.Revision, Value.IsDeleted)
    {
        public LivingNameForm? LivingName { get; init; } = LivingNameForm.From(Value);
        public DharmaNameVersion? CurrentName => Value.DharmaNames.SingleOrDefault(name => name.Status == CurrentRecordStatus.Current);
        public bool RemovingName => !Value.HasDeathRecord && LivingName is null && CurrentName is not null;
        public bool NameValid => LivingName is null || LivingName == LivingNameForm.From(Value) ||
            !string.IsNullOrWhiteSpace(LivingName.Input.NameRaw) && LivingName.Input.Kind is DharmaNameKind.Living or DharmaNameKind.Jugo or DharmaNameKind.Gyakushu;

        public Member(PersonDetails value) : this(value, DateInput.From(value.Input.BirthDate)) { }

        public LivingNameChange? NameChange(Guid actor) =>
            Value.HasDeathRecord || LivingName == LivingNameForm.From(Value) ? null :
            new(CurrentName?.Id, LivingName is null ? null : LivingName.Input with { GrantedOn = LivingName.GrantedOn.ToDate(actor) });

        public Member Link(Guid householdId) => Value.Households.Any(x => x.HouseholdId == householdId) ? this :
            this with { Value = Value with { Households = (HouseholdRelationInput[])[.. Value.Households, new(Guid.NewGuid(), householdId)] } };
    }

    public sealed record LivingNameForm(DharmaNameInput Input, DateInput GrantedOn)
    {
        public static LivingNameForm? From(PersonDetails value)
        {
            if (value.HasDeathRecord || value.DharmaNames.SingleOrDefault(name => name.Status == CurrentRecordStatus.Current) is not { } current) return null;
            return new(current.Input, DateInput.From(current.Input.GrantedOn));
        }
    }

    public bool ChangedFrom(RosterDraft? original) => original is null || Id != original.Id || Revision != original.Revision ||
        Deleted != original.Deleted || (this, original) switch
    {
        (Member a, Member b) => a.Value.Input != b.Value.Input || a.Birth != b.Birth || a.LivingName != b.LivingName ||
            !a.Value.Aliases.SequenceEqual(b.Value.Aliases) || !a.Value.Households.SequenceEqual(b.Value.Households),
        (Family a, Family b) => a.Value.Input != b.Value.Input || !a.Initial.SequenceEqual(b.Initial),
        _ => true
    };
}
