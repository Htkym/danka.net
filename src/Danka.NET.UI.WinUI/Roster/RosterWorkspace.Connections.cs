using Danka.NET.Application.Genealogy;
using Danka.NET.Domain.Genealogy;
using Microsoft.UI.Xaml;

namespace Danka.NET.UI.WinUI;

internal sealed partial class RosterWorkspace
{
    private Element Suggestions(FamilyTree shown)
    {
        var head = shown.Members.Single(m => m.IsRepresentative);
        Element Row(FamilyConnection link)
        {
            var id = link.FirstPersonId == head.Id ? link.SecondPersonId : link.FirstPersonId;
            var person = layout.Cards[id].Member;
            return Check($"TreeConfirm_{id:N}", $"{person.RelationshipRaw}　{NamePairText.Format(person.NameRaw, person.DharmaNameRaw)}",
                approved.Contains(link), selected =>
                {
                    if (selected) approved.Add(link);
                    else approved.Remove(link);
                    DetailChanged();
                }).WithKey(id.ToString());
        }
        return Detail("続柄を確認", VStack(12, Label($"代表者　{head.NameRaw}", 16, true),
            Label("この人から見た続柄が正しいものにチェックを入れてください。"),
            VStack(8, suggestions.Select(Row).ToArray()),
            Btn("TreeApplySuggestions", $"選んだ{approved.Count}件をつなぐ", () =>
            {
                var changes = suggestions.Where(approved.Contains).Select(s =>
                    AddLink(s.FirstPersonId, s.SecondPersonId, s.Kind, s.LineageKind)).ToArray();
                Run(ct => SaveLinksAsync(shown, changes, "名簿の続柄を確認して登録", head.Id, ct));
            }, approved.Count > 0, true)), () => { showSuggestions = false; Changed(); });
    }

    private Element ConnectPanel(FamilyTree shown, FamilyMember person, ConnectAs mode, Guid? spouse)
    {
        var relation = mode switch { ConnectAs.Parent => "親", ConnectAs.Spouse => "配偶者", _ => "子ども" };
        var options = shown.Members.Where(m => !m.IsExternal && m.Id != person.Id &&
            !shown.Links.Any(l => (l.Input.FirstPersonId == person.Id || l.Input.SecondPersonId == person.Id)
                && Other(l, person.Id) == m.Id)).OrderBy(m => m.NameRaw).ToArray();

        Task Connect(Guid id, NewRelative? relative, CancellationToken ct)
        {
            if (tree != shown || treeSelection != person.Id || mode != connecting) return Task.CompletedTask;
            var kind = mode == ConnectAs.Spouse ? KinshipKind.Spouse : KinshipKind.ParentChild;
            var lineage = !specialLineage ? LineageKind.Standard :
                mode == ConnectAs.Spouse ? LineageKind.FormerSpouse : LineageKind.Adopted;
            List<KinshipChange> changes = [mode == ConnectAs.Parent ? AddLink(id, person.Id, kind, lineage)
                : AddLink(person.Id, id, kind, lineage)];
            if (mode == ConnectAs.Child && jointChild && spouse.HasValue && !shown.Links.Any(l =>
                    l.Input.Kind == kind && l.Input.LineageKind == lineage &&
                    l.Input.FirstPersonId == spouse.Value && l.Input.SecondPersonId == id))
                changes.Add(AddLink(spouse.Value, id, kind, lineage));
            return SaveLinksAsync(shown, changes, $"{relation}を登録", id, ct, relative);
        }

        Element Candidate(FamilyMember other)
        {
            var text = NamePairText.Format(other.NameRaw, other.DharmaNameRaw);
            return Btn($"TreeCandidate_{other.Id:N}", $"{FamilyCardText.Caption(other)}　{text}",
                () => Run(ct => Connect(other.Id, null, ct))).HAlign(HorizontalAlignment.Stretch).ToolTip(text);
        }

        Element NewPerson(bool deceased) => Btn(deceased ? "TreeNewDeceased" : "TreeNewPerson",
            deceased ? "過去帳の故人を追加" : "存命の家族を追加", () => Run(async ct =>
            {
                var relative = await Runtime.Interaction.NewRelativeAsync(shown.HouseholdId!.Value, relation, deceased, User.UserId, ct);
                EnsureActive(ct);
                if (relative is not null) await Connect(relative.Id, relative, ct);
            }));

        return VStack(12,
            Toolbar(Label($"{person.NameRaw}の{relation}をつなぐ", 16, true),
                Btn("TreeCancelConnect", "戻る", () => { connecting = null; DetailChanged(); }).SubtleButton()),
            Check("TreeLineage", mode == ConnectAs.Spouse ? "前配偶者として記録する" : "養子縁組として記録する",
                specialLineage, value => { specialLineage = value; DetailChanged(); }),
            mode == ConnectAs.Child && spouse.HasValue ? Check("TreeCommonChild",
                $"配偶者（{layout.Cards[spouse.Value].Member.NameRaw}）との共通の子としてつなぐ", jointChild,
                value => { jointChild = value; DetailChanged(); }) : null,
            options.Length == 0 ? null : Label("この世帯の登録メンバーから選ぶ", 16, true),
            VStack(6, options.Select(Candidate).ToArray()),
            Label("名簿・過去帳全体から探す", 16, true),
            EntityLookupPicker("TreeSearch", "氏名・俗名・戒名・法名で検索", LookupKindTarget.Relative,
                hit => Run(ct => Connect(hit.Id, null, ct))),
            shown.HouseholdId is null ? null : VStack(8, Label("新しく追加してつなぐ", 16, true),
                Toolbar(NewPerson(false), NewPerson(true))));
    }

    private static KinshipChange AddLink(Guid first, Guid second, KinshipKind kind, LineageKind lineage) =>
        new(Guid.NewGuid(), 0, new(first, second, kind, lineage));

    private Element ConnectionRow(FamilyTree shown, Guid selected, KinshipLinkDetails link)
    {
        var other = layout.Cards[Other(link, selected)].Member;
        var input = link.Input;
        var relation = input.Kind == KinshipKind.Spouse ? input.LineageKind == LineageKind.FormerSpouse ? "前配偶者" : "配偶者"
            : input.FirstPersonId == selected ? "子" : "親";
        if (input.LineageKind == LineageKind.Adopted) relation += "（養子縁組）";
        var name = NamePairText.Format(other.NameRaw, other.DharmaNameRaw);
        return VStack(4,
            Toolbar(Btn($"TreeGo_{other.Id:N}", $"{relation}　{name}", () => ChooseCard(other.Id)).SubtleButton().ToolTip(name),
                Allowed(Permission.EditLedger) ? Btn($"TreeEdit_{link.Id:N}", "訂正…", () => Run(async ct =>
                {
                    var target = input.LabelTarget(shown.Members.FirstOrDefault(m => m.IsRepresentative)?.Id);
                    var labelFor = target is { } id && !layout.Cards[id].Member.IsExternal ? layout.Cards[id].Member.NameRaw : null;
                    var result = await Runtime.Interaction.EditKinshipAsync(name, input, labelFor, ct);
                    EnsureActive(ct);
                    if (result is not { } edit || edit.Input == input) return;
                    await SaveLinksAsync(shown, (KinshipChange[])[new(link.Id, link.Revision, edit.Input)], edit.Reason, selected, ct);
                })) : null,
                Allowed(Permission.DeleteOrRestore) ? Btn($"TreeRemove_{link.Id:N}", "解除…", () => Run(async ct =>
                {
                    var reason = await Runtime.Interaction.RemoveKinshipAsync(name, ct);
                    EnsureActive(ct);
                    if (reason is not null)
                        await SaveLinksAsync(shown, (KinshipChange[])[new(link.Id, link.Revision, input, true)], reason, selected, ct);
                })) : null),
            input.RelationLabelRaw is { } label ? Label(label) : null,
            input.NoteRaw is { } note ? Label($"寺務用　{note}").Foreground(Theme.SecondaryText) : null);
    }

    private Element? SiblingOrder(FamilyTree shown, Guid selected)
    {
        var parents = shown.Links.Where(l => l.Input.Kind == KinshipKind.ParentChild).ToArray();
        var ids = parents.Where(l => l.Input.SecondPersonId == selected).Select(l => l.Input.FirstPersonId).ToHashSet();
        if (ids.Count == 0) return null;
        var family = parents.Where(l => ids.Contains(l.Input.FirstPersonId)).ToArray();
        var siblings = family.Select(l => l.Input.SecondPersonId)
            .Distinct().OrderBy(id => layout.Cards[id].X).ToArray();
        var position = Array.IndexOf(siblings, selected);
        if (siblings.Length < 2) return null;
        void Move(int delta)
        {
            var order = siblings.ToArray();
            (order[position], order[position + delta]) = (order[position + delta], order[position]);
            var changes = family.Select(l => (Link: l, Index: Array.IndexOf(order, l.Input.SecondPersonId)))
                .Where(p => p.Index >= 0 && p.Link.Input.SortOrder != p.Index)
                .Select(p => new KinshipChange(p.Link.Id, p.Link.Revision, p.Link.Input with { SortOrder = p.Index })).ToArray();
            if (changes.Length > 0) Run(ct => SaveLinksAsync(shown, changes, "きょうだいの順番を変更", selected, ct));
        }
        return Toolbar(Label("きょうだいの順番").VAlign(VerticalAlignment.Center),
            Btn("TreeLeft", "← 左へ", () => Move(-1), position > 0),
            Btn("TreeRight", "右へ →", () => Move(1), position < siblings.Length - 1));
    }

    private async Task SaveLinksAsync(FamilyTree shown, IReadOnlyList<KinshipChange> changes, string reason,
        Guid selected, CancellationToken ct, NewRelative? relative = null)
    {
        if (!ReferenceEquals(tree, shown) || changes.Count == 0) return;
        var query = treeQuery;
        var command = new SaveKinship(Guid.NewGuid(), shown.ContentChangeSequence, changes, reason, relative);
        var permission = changes.Any(c => c.Deleted) ? Permission.DeleteOrRestore : Permission.EditLedger;
        await Send(permission, (bus, t) => bus.SendAsync(command, t), ct);
        EnsureActive(ct);
        if (!ReferenceEquals(shown, tree)) return;
        connecting = null;
        showSuggestions = false;
        if (relative is null && !layout.Cards.ContainsKey(selected)) query = query with { IncludeRelatives = true };
        await LoadTreeAsync(query, selected, ct);
        Status = "家系図を保存しました。";
    }
}
