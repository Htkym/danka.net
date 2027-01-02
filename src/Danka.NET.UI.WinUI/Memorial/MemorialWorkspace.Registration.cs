using Danka.NET.Application.Ledger;

namespace Danka.NET.UI.WinUI;

internal sealed partial class MemorialWorkspace
{
    private async Task SelectSubjectAsync(RegisterDraft shown, Guid id, CancellationToken ct)
    {
        var subject = await Send(Permission.EditLedger, (bus, token) => bus.SendAsync(new GetDeathSubject(id), token), ct);
        if (current != shown || shown.Revision != 0 || shown.Details.Input.PersonId != Guid.Empty) return;
        people[subject.PersonId] = NamePairText.Format(subject.NameRaw, subject.DharmaNameRaw);
        foreach (var home in subject.Memberships) households[home.HouseholdId] = home.NameRaw;
        ChangeRegister(shown.Id, draft => draft with
        {
            Subject = subject,
            Details = draft.Details with
            {
                BirthDate = subject.BirthDate,
                Input = draft.Details.Input with
                {
                    PersonId = subject.PersonId, SecularNameRaw = subject.NameRaw, SecularReadingRaw = subject.ReadingRaw,
                    DharmaNameRaw = subject.DharmaNameRaw, DharmaReadingRaw = subject.DharmaReadingRaw
                },
                Households = subject.Memberships.Select(home =>
                    new HouseholdRelationInput(Guid.NewGuid(), home.HouseholdId, home.RelationshipRaw)).ToArray()
            }
        });
    }

    private void Transcribe(RegisterDraft shown, string name)
    {
        if (current != shown || shown.Revision != 0 || shown.Details.Input.PersonId != Guid.Empty) return;
        ChangeRegister(shown.Id, draft => draft with
        {
            Details = draft.Details with { Input = draft.Details.Input with { PersonId = Guid.NewGuid(), SecularNameRaw = name } }
        });
    }

    private static Element SelectedSubject(DeathSubject subject)
    {
        var person = NamePairText.Format(subject.NameRaw, subject.DharmaNameRaw);
        var homes = subject.Memberships.Count == 0 ? "所属世帯なし" :
            string.Join("、", subject.Memberships.Select(home => home.IsRepresentative ? $"{home.NameRaw}（代表者）" : home.NameRaw));
        return VStack(4,
            SelectedValue("DeceasedSubject", "本人", person),
            Label($"名簿の所属　{homes}").AutomationId("DeceasedSubjectHouseholds"));
    }

    private Element RegistrationOptions(RegisterDraft draft, bool editable)
    {
        var replacements = draft.Subject?.Memberships.Where(home => home.IsRepresentative).ToArray() ?? [];
        return VStack(12,
            Label("納骨（任意）", 16, true),
            DestinationPicker("DeathBurialSpace", draft.Target, editable, target =>
            {
                if (target is null) ChangeRegister(draft.Id, next => next with { Target = null });
                else Run(async ct =>
                {
                    var space = await Send(Permission.Read, (bus, token) => ReadDestinationAsync(bus, target.Value, token), ct);
                    if (current == draft) ChangeRegister(draft.Id, next => next with { Target = space });
                });
            }),
            draft.Target is not null ? VStack(8,
                HistoricalDateInput("DeathIntermentDate", "納骨日", draft.IntermentDate,
                    edit => ChangeRegister(draft.Id, next => next with { IntermentDate = edit(next.IntermentDate) }), editable),
                Field("DeathIntermentNote", "納骨の備考", draft.IntermentNote,
                    note => ChangeRegister(draft.Id, next => next with { IntermentNote = note }), editable)) :
                draft.HasPlacementInput ? Toolbar(Badge("納骨先を選び直してください", true),
                    Btn("SkipInterment", "納骨の入力を取り消す", () => ChangeRegister(draft.Id,
                        next => next with { IntermentDate = new(), IntermentNote = "" }), editable)) : null,
            replacements.Length == 0 ? null : Label("代表者の交代（必須）", 16, true),
            VStack(8, replacements.Select(home => ChooseSuccessor(draft, home, editable).WithKey(home.HouseholdId.ToString("N"))).ToArray()));
    }

    private Element ChooseSuccessor(RegisterDraft draft, DeathMembership home, bool editable)
    {
        var id = $"DeathSuccessor{home.HouseholdId:N}";
        var selected = draft.Replacements.FirstOrDefault(row => row.HouseholdId == home.HouseholdId);
        if (selected is null)
            return editable ? EntityLookupPicker(id, home.NameRaw + "の新代表者", LookupKindTarget.Person, hit =>
            {
                if (hit.Id == draft.Details.Input.PersonId)
                {
                    Error = "本人を新代表者にはできません。";
                    Changed();
                    return;
                }
                people[hit.Id] = hit.DisplayName;
                ChangeRegister(draft.Id, next => next with
                {
                    Replacements = (RepresentativeChange[])[.. next.Replacements.Where(row => row.HouseholdId != home.HouseholdId),
                        new(home.HouseholdId, home.Revision, hit.Id)]
                });
            }) : Label(home.NameRaw + "　新代表者は未指定");
        return Toolbar(SelectedValue(id, home.NameRaw + "の新代表者", people[selected.PersonId]),
            Btn(id + "Clear", "選び直す", () => ChangeRegister(draft.Id, next => next with
            {
                Replacements = next.Replacements.Where(row => row.HouseholdId != home.HouseholdId).ToArray()
            }), editable));
    }

    private string RegistrationSummary(RegisterDraft draft)
    {
        var lines = new List<string> { $"「{NamePairText.Format(draft.Details.Input)}」の過去帳を登録します。" };
        if (draft.Subject is null) lines.Add("同じ俗名と読みで名簿に人物を登録します。");
        if (draft.Target is { } space)
        {
            lines.Add("納骨先　" + space.Name);
            if (space.Usage == UsageStatus.Vacant) lines.Add(UsageChange(space));
        }
        foreach (var change in draft.Replacements)
            lines.Add($"「{households[change.HouseholdId]}」の新代表者　{people[change.PersonId]}");
        if (draft.Replacements.Count > 0) lines.Add("世帯に未登録の新代表者は家族にも追加します。");
        return string.Join(Environment.NewLine, lines);
    }
}
