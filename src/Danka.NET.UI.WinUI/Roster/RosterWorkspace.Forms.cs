using Danka.NET.Application.Ledger;
using Danka.NET.Domain.Text;
using static Danka.NET.UI.WinUI.RosterDraft;

namespace Danka.NET.UI.WinUI;

internal sealed partial class RosterWorkspace
{
    private static string? Optional(string value) => value.Length == 0 ? null : value;

    private Element FamilyForm(Family draft, bool editable)
    {
        var input = draft.Value.Input;
        void Update(Func<HouseholdInput, HouseholdInput> change, bool textOnly = false) =>
            Edit(draft, family => family with { Value = family.Value with { Input = change(family.Value.Input) } }, textOnly);
        var related = relatives;
        var members = related?.People ?? [];
        var selected = members.FirstOrDefault(p => p.Id == input.RepresentativePersonId);
        PersonListRow?[] options = [null, .. members];
        return VStack(12,
            Field("HouseholdName", "世帯名（必須）", input.DisplayNameRaw,
                text => Update(i => i with { DisplayNameRaw = text }, textOnly: true), editable),
            draft.Revision == 0 ? InitialFamily(draft, editable) : null,
            related is not null ? VStack(8, Label("家族と関連記録", 16, true),
                members.Count > 0 ? Choice("Representative", "代表者", options, selected,
                    p => p is null ? "未指定" : NamePairText.Format(p.NameRaw, p.DharmaNameRaw), p => Update(i => i with { RepresentativePersonId = p?.Id }), editable) : null,
                editable ? Btn("AddFamily", "新しい家族を入力", () => Close(() => CreatePerson(draft.Id))) : null,
                editable ? EntityLookupPicker("ExistingFamily", "名簿から家族を追加", LookupKindTarget.Person,
                    hit => Navigate(ct => OpenPersonAsync(hit.Id, draft.Id, ct, true)), text => Close(() => CreatePerson(draft.Id, text))) : null,
                Links(draft.Id, related, false)) : null,
            Grid([GridSize.Star(), GridSize.Px(8), GridSize.Star()], [GridSize.Auto],
                Lookup("District", "地区", LookupKind.District, input.DistrictId, x => Update(i => i with { DistrictId = x }), enabled: editable),
                Lookup("Category", "区分", LookupKind.HouseholdCategory, input.CategoryId, x => Update(i => i with { CategoryId = x }), enabled: editable).Grid(column: 2)),
            Field("HouseholdPhone", "電話番号", input.PhoneRaw, x => Update(i => i with { PhoneRaw = Optional(x) }, textOnly: true), editable, japanese: false),
            Field("HouseholdPostal", "郵便番号", input.PostalCodeRaw, x => Update(i => i with
            {
                PostalCodeRaw = Optional(x), AddressRaw = PostalDirectory.Complete(x, i.AddressRaw)
            }), editable, japanese: false),
            editable ? Addresses("Household", input.PostalCodeRaw, input.AddressRaw, address => Update(i => i with { AddressRaw = address })) : null,
            Field("HouseholdAddress", "住所", input.AddressRaw, x => Update(i => i with { AddressRaw = Optional(x) }), editable),
            Pair(Field("MaintenanceFee", "維持費（円）", draft.MaintenanceFee,
                    text => Edit(draft, h => h with { MaintenanceFee = text }, textOnly: true), editable, japanese: false),
                Choice("GraveStatus", "墓の有無", Enum.GetValues<GraveStatus>(), input.GraveStatus,
                    x => x == GraveStatus.Unknown ? "未設定" : DisplayText.Of(x), x => Update(i => i with { GraveStatus = x }), editable)),
            input.GraveStatus == GraveStatus.Unknown && draft.Value.ActiveBurialRightCount > 0
                ? Toolbar(Label($"墓所台帳に{draft.Value.ActiveBurialRightCount}区画の登録があります。"),
                    editable ? Btn("MarkHasGrave", "墓ありに設定する", () => Update(i => i with { GraveStatus = GraveStatus.HasGrave })) : null) : null,
            Grid([GridSize.Star(), GridSize.Auto], [GridSize.Auto],
                Field("BuddhaCount", "仏数", draft.BuddhaCount, text => Edit(draft, h => h with { BuddhaCount = text }), editable,
                    placeholder: $"自動集計: {draft.Value.LinkedDeceasedCount}（過去帳より）", japanese: false),
                editable && draft.BuddhaCount.Length > 0 ? Btn("ResetBuddhaCount", "自動に戻す",
                    () => Edit(draft, h => h with { BuddhaCount = "" })).Grid(column: 1).VAlign(Microsoft.UI.Xaml.VerticalAlignment.Bottom) : null),
            Label("管理情報", 16, true),
            Grid([GridSize.Star(), GridSize.Auto], [GridSize.Auto],
                Field("HouseholdCode", "世帯番号", input.HouseholdCode, x => Edit(draft, h => h.SetCode(Optional(x), false)), editable, japanese: false),
                editable && draft.Revision == 0 ? Btn("RegenerateHouseholdCode", "別の番号にする",
                    () => Edit(draft, h => h.SetCode(HouseholdCodeGenerator.Generate(), true)))
                    .Grid(column: 1).VAlign(Microsoft.UI.Xaml.VerticalAlignment.Bottom) : null),
            Field("HouseholdNote", "備考", input.NoteRaw, x => Update(i => i with { NoteRaw = Optional(x) }, textOnly: true), editable));
    }

    private static Element? Addresses(string key, string? code, string? currentAddress, Action<string> apply)
    {
        if (!string.IsNullOrWhiteSpace(currentAddress) || PostalDirectory.Find(code) is not { Count: > 0 } addresses) return null;
        return Choice(key + "PostalChoice", "住所候補", new[] { "" }.Concat(addresses).ToArray(), "",
            item => item.Length == 0 ? "町域を選択" : item, item => { if (item.Length > 0) apply(item); });
    }

    private Element InitialFamily(Family draft, bool editable)
    {
        Element Row(InitialFamilyMember member, int index)
        {
            var key = $"InitialMember{index}";
            void Update(Func<InitialFamilyMember, InitialFamilyMember> change, bool textOnly = false) =>
                Edit(draft, family => family with { Initial = family.Initial.Select((row, i) => i == index ? change(row) : row).ToArray() }, textOnly);
            void LivingName(Func<DharmaNameInput, DharmaNameInput> change, bool textOnly = false) =>
                Update(row =>
                {
                    var name = change(row.LivingName ?? new(""));
                    return row with { LivingName = name.NameRaw.Length == 0 && name.ReadingRaw is null ? null : name };
                }, textOnly);
            var fields = NameInputs(key, index == 0 && draft.Initial.Count == 1 ? "氏名" : "氏名（必須）", member.Person.NameRaw,
                text => Update(row => row with { Person = row.Person with { NameRaw = text } }, textOnly: true),
                member.Person.ReadingRaw, apply => Update(row => row with { Person = row.Person with { ReadingRaw = apply(row.Person.ReadingRaw) } }, textOnly: true), editable);
            return VStack(6,
                Toolbar(Label(index == 0 ? "代表者" : $"家族 {index}", 15, true),
                    index > 0 && editable ? Btn(key + "Remove", "行を削除", () => Edit(draft, family => family with
                    {
                        Initial = family.Initial.Where((_, i) => i != index).ToArray()
                    })).SubtleButton() : null),
                Pair(VStack(6, fields.Name, fields.Reading), VStack(6,
                    NameField(key + "LivingName", "生前戒名・法名", member.LivingName?.NameRaw,
                        text => LivingName(name => name with { NameRaw = text }, textOnly: true),
                        suggest => LivingName(name => name with { ReadingRaw = suggest(name.ReadingRaw) }), editable),
                    Field(key + "LivingNameReading", "戒名・法名の読み", member.LivingName?.ReadingRaw,
                        text => LivingName(name => name with { ReadingRaw = Optional(text) }, textOnly: true), editable))),
                Field(key + "Relation", "続柄", member.RelationshipRaw,
                    text => Update(row => row with { RelationshipRaw = Optional(text) }), editable)).WithKey(key);
        }

        return VStack(8, VStack(10, draft.Initial.Select(Row).ToArray()),
            editable ? Btn("AddInitialMember", "家族の行を追加", () => Edit(draft, family => family with
            {
                Initial = (InitialFamilyMember[])[.. family.Initial, Family.Blank]
            })) : null);
    }

    private Element PersonForm(Member draft, bool editable)
    {
        var person = draft.Value;
        var input = person.Input;
        void Update(Func<PersonInput, PersonInput> change, bool textOnly = false) =>
            Edit(draft, member => member with { Value = member.Value with { Input = change(member.Value.Input) } }, textOnly);
        var fields = NameInputs("Person", "氏名（必須）", input.NameRaw,
            text => Update(i => i with { NameRaw = text }, textOnly: draft.Revision == 0),
            input.ReadingRaw, apply => Update(i => i with { ReadingRaw = apply(i.ReadingRaw) }, textOnly: true), editable);
        void AddHousehold(LookupHit hit)
        {
            names[hit.Id] = hit.Name;
            Edit(draft, member => member.Link(hit.Id));
        }
        return VStack(12,
            Label("名前と戒名・法名", 16, true),
            NameEditor(draft, VStack(8, fields.Name, fields.Reading), editable),
            editable && draft.Revision > 0 && !person.HasDeathRecord
                ? Btn("RegisterDeath", "逝去を登録…", () => Close(() => Runtime.OpenDeath(draft.Id))) : null,
            DharmaNameHistory(person.DharmaNames),
            Label("所属世帯", 16, true),
            VStack(8, person.Households.Select(link => LinkForm(draft, link, editable).WithKey(link.Id.ToString())).ToArray()),
            editable ? EntityLookupPicker("PersonHousehold", "世帯を追加", LookupKindTarget.Household, AddHousehold,
                includes: id => person.Households.Any(link => link.HouseholdId == id)) : null,
            HistoricalDateInput("BirthDate", "生年月日", draft.Birth, change => Edit(draft, member => member with { Birth = change(member.Birth) }), editable),
            draft.Birth.AgeOn(person.Death?.DeathDate, DateOnly.FromDateTime(DateTime.Now)) is { } age ?
                Label(age).AutomationId("BirthAge") : null,
            Label("別名・旧姓", 16, true),
            VStack(8, person.Aliases.Select(alias => AliasForm(draft, alias, editable).WithKey(alias.Id.ToString())).ToArray()),
            editable ? Btn("AddAlias", "別名を追加", () => Edit(draft, member => member with
            {
                Value = member.Value with { Aliases = (SearchAliasInput[])[.. member.Value.Aliases, new(Guid.NewGuid(), AliasKind.SearchAlias, "")] }
            })) : null,
            Field("PersonPhone", "電話番号", input.PhoneRaw, x => Update(i => i with { PhoneRaw = Optional(x) }, textOnly: true), editable, japanese: false),
            Field("PersonPostal", "郵便番号", input.PostalCodeRaw, x => Update(i => i with
            {
                PostalCodeRaw = Optional(x), AddressRaw = PostalDirectory.Complete(x, i.AddressRaw)
            }), editable, japanese: false),
            editable ? Addresses("Person", input.PostalCodeRaw, input.AddressRaw, address => Update(i => i with { AddressRaw = address })) : null,
            Field("PersonAddress", "住所", input.AddressRaw, x => Update(i => i with { AddressRaw = Optional(x) }), editable),
            Field("PersonNote", "備考", input.NoteRaw, x => Update(i => i with { NoteRaw = Optional(x) }, textOnly: true), editable));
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
            editable ? Btn(key + "CopyContact", "世帯の住所・電話番号をコピー",
                () => Run(ct => CopyContactAsync(draft, link.HouseholdId, ct))) : null,
            Field(key + "Relationship", "続柄", link.RelationshipRaw, x => Update(item => item with { RelationshipRaw = Optional(x) }), editable),
            Field(key + "Note", "関係の備考", link.NoteRaw, x => Update(item => item with { NoteRaw = Optional(x) }), editable));
    }

    private async Task CopyContactAsync(Member draft, Guid id, CancellationToken ct)
    {
        var source = await Send(Permission.Read, (b, t) => b.SendAsync(new GetHousehold(id), t), ct) ?? throw Missing();
        var input = draft.Value.Input;
        var updated = input with
        {
            AddressRaw = source.Input.AddressRaw ?? input.AddressRaw,
            PostalCodeRaw = source.Input.PostalCodeRaw ?? input.PostalCodeRaw,
            PhoneRaw = source.Input.PhoneRaw ?? input.PhoneRaw
        };
        if (updated == input) { Status = "新しくコピーできる連絡先はありません。"; return; }
        if ((input.AddressRaw != null && input.AddressRaw != updated.AddressRaw ||
             input.PostalCodeRaw != null && input.PostalCodeRaw != updated.PostalCodeRaw ||
             input.PhoneRaw != null && input.PhoneRaw != updated.PhoneRaw) &&
            !await Runtime.Interaction.ConfirmAsync("入力した連絡先を上書きしますか。", source.Input.DisplayNameRaw, ct)) return;
        EnsureActive(ct);
        if (current is Member latest && latest.Selection == draft.Selection && latest.Value.Input == input)
        {
            current = latest with { Value = latest.Value with { Input = updated } };
            NotifyDraftChanged();
        }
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
