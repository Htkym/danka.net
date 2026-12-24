using Danka.NET.Application.Ledger;
using static Danka.NET.UI.WinUI.RosterDraft;

namespace Danka.NET.UI.WinUI;

internal sealed partial class RosterWorkspace
{
    private static string? Optional(string value) => value.Length == 0 ? null : value;

    private Element FamilyForm(Family draft, bool editable)
    {
        var input = draft.Value.Input;
        void Update(HouseholdInput value) => Edit(new Family(draft.Value with { Input = value }));
        var related = relatives;
        var members = related?.People ?? [];
        var selected = members.FirstOrDefault(p => p.Id == input.RepresentativePersonId);
        PersonDetails?[] options = [null, .. members];
        return VStack(12,
            Field("HouseholdName", "世帯名（必須）", input.DisplayNameRaw, x => Update(input with { DisplayNameRaw = x }), editable),
            Field("HouseholdReading", "読み", input.ReadingRaw, x => Update(input with { ReadingRaw = Optional(x) }), editable),
            related is not null ? VStack(8, Label("家族と関連記録", 16, true),
                members.Count > 0 ? Choice("Representative", "代表者", options, selected,
                    p => p?.Input.NameRaw ?? "未指定", p => Update(input with { RepresentativePersonId = p?.Id }), editable) : null,
                editable ? Btn("AddFamily", "家族を追加", () => Close(() => CreatePerson(draft.Id))) : null,
                editable ? EntityLookupPicker("ExistingFamily", "名簿から家族を追加", LookupKindTarget.Person,
                    hit => Navigate(ct => OpenPersonAsync(hit.Id, draft.Id, ct, true)), text => Close(() => CreatePerson(draft.Id, text))) : null,
                Links(draft.Id, related, false)) : null,
            Grid([GridSize.Star(), GridSize.Px(8), GridSize.Star()], [GridSize.Auto],
                Lookup("District", "地区", LookupKind.District, input.DistrictId, x => Update(input with { DistrictId = x }), enabled: editable),
                Lookup("Category", "区分", LookupKind.HouseholdCategory, input.CategoryId, x => Update(input with { CategoryId = x }), enabled: editable).Grid(column: 2)),
            Field("HouseholdPhone", "電話番号", input.PhoneRaw, x => Update(input with { PhoneRaw = Optional(x) }), editable),
            Field("HouseholdPostal", "郵便番号", input.PostalCodeRaw, x => Update(input with { PostalCodeRaw = Optional(x) }), editable),
            Field("HouseholdAddress", "住所", input.AddressRaw, x => Update(input with { AddressRaw = Optional(x) }), editable),
            Field("HouseholdNote", "備考", input.NoteRaw, x => Update(input with { NoteRaw = Optional(x) }), editable),
            draft.Value.DeleteReason is { } why ? Label($"削除理由　{why}") : null);
    }

    private Element PersonForm(Member draft, bool editable)
    {
        var person = draft.Value;
        var input = person.Input;
        void Update(PersonInput value) => Edit(draft with { Value = person with { Input = value } });
        void AddHousehold(LookupHit hit)
        {
            names[hit.Id] = hit.Name;
            Edit(draft.Link(hit.Id));
        }
        return VStack(12,
            Field("PersonName", "氏名（必須）", input.NameRaw, x => Update(input with { NameRaw = x }), editable),
            Field("PersonReading", "読み", input.ReadingRaw, x => Update(input with { ReadingRaw = Optional(x) }), editable),
            Label("所属世帯", 16, true),
            VStack(8, person.Households.Select(link => LinkForm(draft, link, editable).WithKey(link.Id.ToString())).ToArray()),
            editable ? EntityLookupPicker("PersonHousehold", "世帯を追加", LookupKindTarget.Household, AddHousehold) : null,
            HistoricalDateInput("BirthDate", "生年月日", draft.Birth, date => Edit(draft with { Birth = date }), editable),
            Label("別名・旧姓", 16, true),
            VStack(8, person.Aliases.Select(alias => AliasForm(draft, alias, editable).WithKey(alias.Id.ToString())).ToArray()),
            editable ? Btn("AddAlias", "別名を追加", () => Edit(draft with
            {
                Value = person with { Aliases = [.. person.Aliases, new(Guid.NewGuid(), AliasKind.SearchAlias, "")] }
            })) : null,
            Field("PersonPhone", "電話番号", input.PhoneRaw, x => Update(input with { PhoneRaw = Optional(x) }), editable),
            Field("PersonPostal", "郵便番号", input.PostalCodeRaw, x => Update(input with { PostalCodeRaw = Optional(x) }), editable),
            Field("PersonAddress", "住所", input.AddressRaw, x => Update(input with { AddressRaw = Optional(x) }), editable),
            Field("PersonNote", "備考", input.NoteRaw, x => Update(input with { NoteRaw = Optional(x) }), editable));
    }

    private Element LinkForm(Member draft, HouseholdRelationInput link, bool editable)
    {
        var key = "Membership" + link.Id.ToString("N");
        void Update(HouseholdRelationInput? value) => Edit(draft with
        {
            Value = draft.Value with { Households = draft.Value.Households.Select(h => h.Id == link.Id ? value : h).OfType<HouseholdRelationInput>().ToArray() }
        });
        var canRemove = editable && (Allowed(Permission.DeleteOrRestore) || baseline is Member b && b.Value.Households.All(h => h.Id != link.Id));
        return VStack(4, Toolbar(
            Btn(key, names.GetValueOrDefault(link.HouseholdId, "登録済みの世帯"), () => Navigate(ct => FamilyByIdAsync(link.HouseholdId, ct))).SubtleButton(),
            canRemove ? Btn(key + "Remove", "関係を解除", () => Update(null)) : null),
            Field(key + "Relationship", "続柄", link.RelationshipRaw, x => Update(link with { RelationshipRaw = Optional(x) }), editable),
            Field(key + "Note", "関係の備考", link.NoteRaw, x => Update(link with { NoteRaw = Optional(x) }), editable));
    }

    private Element AliasForm(Member draft, SearchAliasInput alias, bool editable)
    {
        var key = "Alias" + alias.Id.ToString("N");
        void Update(SearchAliasInput? value) => Edit(draft with
        {
            Value = draft.Value with { Aliases = draft.Value.Aliases.Select(a => a.Id == alias.Id ? value : a).OfType<SearchAliasInput>().ToArray() }
        });
        var canRemove = editable && (Allowed(Permission.DeleteOrRestore) || baseline is Member b && b.Value.Aliases.All(a => a.Id != alias.Id));
        return VStack(4, Toolbar(
            Choice(key + "Kind", "種類", Enum.GetValues<AliasKind>(), alias.Kind, k => DisplayText.Of(k),
                k => Update(alias with { Kind = k }), editable),
            canRemove ? Btn(key + "Remove", "別名を外す", () => Update(null)) : null),
            Field(key + "Name", "別名（必須）", alias.TextRaw, x => Update(alias with { TextRaw = x }), editable),
            Field(key + "Reading", "別名の読み", alias.ReadingRaw, x => Update(alias with { ReadingRaw = Optional(x) }), editable));
    }
}
