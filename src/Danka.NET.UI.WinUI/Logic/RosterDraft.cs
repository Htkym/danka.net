using Danka.NET.Application.Ledger;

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
        public Member(PersonDetails value) : this(value, DateInput.From(value.Input.BirthDate)) { }

        public Member Link(Guid householdId) => Value.Households.Any(x => x.HouseholdId == householdId) ? this :
            this with { Value = Value with { Households = (HouseholdRelationInput[])[.. Value.Households, new(Guid.NewGuid(), householdId)] } };
    }

    public bool ChangedFrom(RosterDraft? original) => original is null || Id != original.Id || Revision != original.Revision ||
        Deleted != original.Deleted || (this, original) switch
    {
        (Member a, Member b) => a.Value.Input != b.Value.Input || a.Birth != b.Birth ||
            !a.Value.Aliases.SequenceEqual(b.Value.Aliases) || !a.Value.Households.SequenceEqual(b.Value.Households),
        (Family a, Family b) => a.Value.Input != b.Value.Input || !a.Initial.SequenceEqual(b.Initial),
        _ => true
    };
}
