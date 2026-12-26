using Danka.NET.Application.Ledger;
using static Danka.NET.UI.WinUI.RosterDraft;

namespace Danka.NET.UI.WinUI;

internal sealed partial class RosterWorkspace
{
    private static string? Optional(string value) => value.Length == 0 ? null : value;

    private Element FamilyForm(Family draft, bool editable)
    {
        var input = draft.Value.Input;
        void Update(Func<HouseholdInput, HouseholdInput> change) =>
            Edit(draft, family => family with { Value = family.Value with { Input = change(family.Value.Input) } });
        var related = relatives;
        var members = related?.People ?? [];
        var selected = members.FirstOrDefault(p => p.Id == input.RepresentativePersonId);
        PersonListRow?[] options = [null, .. members];
        return VStack(12,
            Field("HouseholdName", "世帯名（必須）", input.DisplayNameRaw, x => Update(i => i with { DisplayNameRaw = x }), editable),
            Field("HouseholdReading", "読み", input.ReadingRaw, x => Update(i => i with { ReadingRaw = Optional(x) }), editable),
            related is not null ? VStack(8, Label("家族と関連記録", 16, true),
                members.Count > 0 ? Choice("Representative", "代表者", options, selected,
                    p => p?.NameRaw ?? "未指定", p => Update(i => i with { RepresentativePersonId = p?.Id }), editable) : null,
                editable ? Btn("AddFamily", "家族を追加", () => Close(() => CreatePerson(draft.Id))) : null,
                editable ? EntityLookupPicker("ExistingFamily", "名簿から家族を追加", LookupKindTarget.Person,
                    hit => Navigate(ct => OpenPersonAsync(hit.Id, draft.Id, ct, true)), text => Close(() => CreatePerson(draft.Id, text))) : null,
                Links(draft.Id, related, false)) : null,
            Grid([GridSize.Star(), GridSize.Px(8), GridSize.Star()], [GridSize.Auto],
                Lookup("District", "地区", LookupKind.District, input.DistrictId, x => Update(i => i with { DistrictId = x }), enabled: editable),
                Lookup("Category", "区分", LookupKind.HouseholdCategory, input.CategoryId, x => Update(i => i with { CategoryId = x }), enabled: editable).Grid(column: 2)),
            Field("HouseholdPhone", "電話番号", input.PhoneRaw, x => Update(i => i with { PhoneRaw = Optional(x) }), editable),
            Field("HouseholdPostal", "郵便番号", input.PostalCodeRaw, x => Update(i => i with { PostalCodeRaw = Optional(x) }), editable),
            Field("HouseholdAddress", "住所", input.AddressRaw, x => Update(i => i with { AddressRaw = Optional(x) }), editable),
            Field("HouseholdNote", "備考", input.NoteRaw, x => Update(i => i with { NoteRaw = Optional(x) }), editable),
            draft.Value.DeleteReason is { } why ? Label($"削除理由　{why}") : null);
    }

    private Element PersonForm(Member draft, bool editable)
    {
        var person = draft.Value;
        var input = person.Input;
        void Update(Func<PersonInput, PersonInput> change) =>
            Edit(draft, member => member with { Value = member.Value with { Input = change(member.Value.Input) } });
        void AddHousehold(LookupHit hit)
        {
            names[hit.Id] = hit.Name;
            Edit(draft, member => member.Link(hit.Id));
        }
        return VStack(12,
            Field("PersonName", "氏名（必須）", input.NameRaw, x => Update(i => i with { NameRaw = x }), editable),
            Field("PersonReading", "読み", input.ReadingRaw, x => Update(i => i with { ReadingRaw = Optional(x) }), editable),
            editable && draft.Revision > 0 ? Btn("RegisterDeath", "逝去を登録…", () => Close(() => Runtime.OpenDeath(draft.Id))) : null,
            Label("所属世帯", 16, true),
            VStack(8, person.Households.Select(link => LinkForm(draft, link, editable).WithKey(link.Id.ToString())).ToArray()),
            editable ? EntityLookupPicker("PersonHousehold", "世帯を追加", LookupKindTarget.Household, AddHousehold) : null,
            HistoricalDateInput("BirthDate", "生年月日", draft.Birth, change => Edit(draft, member => member with { Birth = change(member.Birth) }), editable),
            Label("別名・旧姓", 16, true),
            VStack(8, person.Aliases.Select(alias => AliasForm(draft, alias, editable).WithKey(alias.Id.ToString())).ToArray()),
            editable ? Btn("AddAlias", "別名を追加", () => Edit(draft, member => member with
            {
                Value = member.Value with { Aliases = (SearchAliasInput[])[.. member.Value.Aliases, new(Guid.NewGuid(), AliasKind.SearchAlias, "")] }
            })) : null,
            Field("PersonPhone", "電話番号", input.PhoneRaw, x => Update(i => i with { PhoneRaw = Optional(x) }), editable),
            Field("PersonPostal", "郵便番号", input.PostalCodeRaw, x => Update(i => i with { PostalCodeRaw = Optional(x) }), editable),
            Field("PersonAddress", "住所", input.AddressRaw, x => Update(i => i with { AddressRaw = Optional(x) }), editable),
            Field("PersonNote", "備考", input.NoteRaw, x => Update(i => i with { NoteRaw = Optional(x) }), editable));
    }

    private Element LinkForm(Member draft, HouseholdRelationInput link, bool editable)
    {
        var key = "Membership" + link.Id.ToString("N");
        void Update(Func<HouseholdRelationInput, HouseholdRelationInput>? change) => Edit(draft, member => member with
        {
            Value = member.Value with
            {
                Households = member.Value.Households.Select(h => h.Id == link.Id ? change?.Invoke(h) : h)
                    .OfType<HouseholdRelationInput>().ToArray()
            }
        });
        var canRemove = editable && (Allowed(Permission.DeleteOrRestore) || baseline is Member b && b.Value.Households.All(h => h.Id != link.Id));
        return VStack(4, Toolbar(
            Btn(key, names.GetValueOrDefault(link.HouseholdId, "登録済みの世帯"), () => Navigate(ct => FamilyByIdAsync(link.HouseholdId, ct))).SubtleButton(),
            canRemove ? Btn(key + "Remove", "関係を解除", () => Update(null)) : null),
            Field(key + "Relationship", "続柄", link.RelationshipRaw, x => Update(item => item with { RelationshipRaw = Optional(x) }), editable),
            Field(key + "Note", "関係の備考", link.NoteRaw, x => Update(item => item with { NoteRaw = Optional(x) }), editable));
    }

    private Element AliasForm(Member draft, SearchAliasInput alias, bool editable)
    {
        var key = "Alias" + alias.Id.ToString("N");
        void Update(Func<SearchAliasInput, SearchAliasInput>? change) => Edit(draft, member => member with
        {
            Value = member.Value with
            {
                Aliases = member.Value.Aliases.Select(a => a.Id == alias.Id ? change?.Invoke(a) : a)
                    .OfType<SearchAliasInput>().ToArray()
            }
        });
        var canRemove = editable && (Allowed(Permission.DeleteOrRestore) || baseline is Member b && b.Value.Aliases.All(a => a.Id != alias.Id));
        return VStack(4, Toolbar(
            Choice(key + "Kind", "種類", Enum.GetValues<AliasKind>(), alias.Kind, k => DisplayText.Of(k),
                k => Update(item => item with { Kind = k }), editable),
            canRemove ? Btn(key + "Remove", "別名を外す", () => Update(null)) : null),
            Field(key + "Name", "別名（必須）", alias.TextRaw, x => Update(item => item with { TextRaw = x }), editable),
            Field(key + "Reading", "別名の読み", alias.ReadingRaw, x => Update(item => item with { ReadingRaw = Optional(x) }), editable));
    }
}
