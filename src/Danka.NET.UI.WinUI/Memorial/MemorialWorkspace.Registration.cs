using Danka.NET.Application.Common;
using Danka.NET.Application.Ledger;

namespace Danka.NET.UI.WinUI;

internal sealed partial class MemorialWorkspace
{
    private async Task<PersonChoice?> ChoosePersonAsync(string title, PersonPurpose purpose, CancellationToken ct,
        HashSet<Guid>? excluded = null, Guid? household = null)
    {
        var rows = await Send(Permission.Read, (bus, token) => bus.SendAsync(new GetPersonList(), token), ct);
        var members = household is null ? null : (await Send(Permission.Read,
            (bus, token) => bus.SendAsync(new GetPersonList(HouseholdId: household), token), ct)).Select(row => row.Id).ToHashSet();
        EnsureActive(ct);
        var roster = new PersonRoster(rows, purpose, excluded, members);
        var result = await AwaitDecisionAsync(PickPersonAsync(Runtime.Interaction, title, roster, ct));
        EnsureActive(ct);
        return result;
    }

    private void ChooseSubject()
    {
        if (current is RegisterDraft { Revision: 0 } && initialPersonName is null) Run(ChooseSubjectAsync);
        else Navigate(ChooseSubjectAsync);
    }

    private async Task ChooseSubjectAsync(CancellationToken ct)
    {
        var shown = current;
        var choice = await ChoosePersonAsync("名簿から本人を選ぶ", PersonPurpose.Subject, ct);
        if (choice is null || current != shown) return;
        if (shown is RegisterDraft { Revision: 0 } draft)
        {
            if (choice.Person?.Id == draft.Details.Input.PersonId) return;
            var entered = draft != original || draft.Subject is null && draft.Details.Input.SecularNameRaw.Length > 0;
            if (entered && !await Runtime.Interaction.ConfirmAsync("本人を変更しますか。",
                "入力中の没年月日や戒名、関係者などは破棄されます。", ct)) return;
            EnsureActive(ct);
            if (current != shown) return;
        }
        if (choice.Person is not { } person) StartDeceased(null, choice.NewName);
        else if (!person.IsDeceased) await SelectSubjectAsync(person.Id, ct);
        else await OpenRegisteredAsync(person.Id, ct);
    }

    private async Task OpenRegisteredAsync(Guid personId, CancellationToken ct)
    {
        var shown = current;
        var person = await Send(Permission.Read, (bus, token) => bus.SendAsync(new GetPerson(personId), token), ct);
        if (current != shown) return;
        if (person?.Death is { } death) await OpenDeceasedAsync(death.Id, ct);
        else if (person?.HasDeathRecord == true && Allowed(Permission.DeleteOrRestore))
        {
            var deleted = await ReadDeceasedAsync("", true, ct);
            if (current != shown) return;
            var record = deleted.SingleOrDefault(row => row.PersonId == personId)
                ?? throw new UseCaseException("RECORD_NOT_FOUND", "過去帳を開けません。もう一度検索してください。");
            await OpenDeceasedAsync(record.Id, ct, deleted: true);
            records = deleted;
            trash = true;
            search = "";
        }
        else Error = "この方の過去帳を開けません。管理者に確認してください。";
    }

    private async Task SelectSubjectAsync(Guid id, CancellationToken ct)
    {
        var shown = current;
        var subject = await Send(Permission.EditLedger, (bus, token) => bus.SendAsync(new GetDeathSubject(id), token), ct);
        EnsureActive(ct);
        if (current == shown) StartDeceased(subject, subject.NameRaw);
    }

    private void StartDeceased(DeathSubject? subject, string name)
    {
        people.Clear();
        households.Clear();
        if (subject is not null)
        {
            people[subject.PersonId] = NamePairText.Format(subject.NameRaw, subject.DharmaNameRaw);
            foreach (var home in subject.Memberships) households[home.HouseholdId] = home.NameRaw;
        }
        var input = new DeceasedInput(subject?.PersonId ?? Guid.NewGuid(), name, new(), SecularReadingRaw: subject?.ReadingRaw,
            DharmaNameRaw: subject?.DharmaNameRaw, DharmaReadingRaw: subject?.DharmaReadingRaw);
        var links = subject?.Memberships.Select(home =>
            new HouseholdRelationInput(Guid.NewGuid(), home.HouseholdId, home.RelationshipRaw)).ToArray() ?? [];
        SetDraft(new RegisterDraft(new(Guid.NewGuid(), 0, input, links, [], subject?.BirthDate, false), new()) { Subject = subject });
    }

    private async Task ChooseRelatedAsync(Guid id, CancellationToken ct)
    {
        if (current is not RegisterDraft draft || draft.Id != id || !CanEditRegister(draft)) return;
        var excluded = draft.Details.RelatedPeople.Select(link => link.RelatedPersonId).Append(draft.Details.Input.PersonId);
        var choice = await ChoosePersonAsync("関係者を選ぶ", PersonPurpose.Related, ct, excluded.ToHashSet());
        if (choice is null || !Active || current is not RegisterDraft live || live.Id != id ||
            live.Details.Input.PersonId != draft.Details.Input.PersonId || !CanEditRegister(live)) return;
        if (choice.Person is { } row) AddRelatedPerson(id, new(row.Id, row.NameRaw, row.Households, DharmaName: row.DharmaNameRaw));
        else initialPersonName = choice.NewName;
    }

    private static Element SelectedSubject(DeathSubject subject)
    {
        var person = NamePairText.Format(subject.NameRaw, subject.DharmaNameRaw);
        var homes = subject.Memberships.Count == 0 ? "所属世帯なし" :
            string.Join("、", subject.Memberships.Select(home => home.IsRepresentative ? $"{home.NameRaw}（代表者）" : home.NameRaw));
        return VStack(4,
            SelectedValue("DeceasedSubject", "本人", person),
            subject.BirthDate?.RawText is { Length: > 0 } birth ? Label($"生年月日　{birth}") : null,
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
        void Choose() => Run(async ct =>
        {
            var choice = await ChoosePersonAsync(home.NameRaw + "の新代表者を選ぶ", PersonPurpose.Successor, ct,
                [draft.Details.Input.PersonId], home.HouseholdId);
            if (current != draft || choice?.Person is not { } row) return;
            people[row.Id] = NamePairText.Format(row.NameRaw, row.DharmaNameRaw);
            ChangeRegister(draft.Id, next => next with
            {
                Replacements = (RepresentativeChange[])[.. next.Replacements.Where(link => link.HouseholdId != home.HouseholdId),
                    new(home.HouseholdId, home.Revision, row.Id)]
            });
        });
        if (selected is null)
            return editable ? Btn(id, home.NameRaw + "の新代表者を選ぶ", Choose) : Label(home.NameRaw + "　新代表者は未指定");
        return Toolbar(SelectedValue(id, home.NameRaw + "の新代表者", people[selected.PersonId]),
            Btn(id + "Change", "選び直す", Choose, editable));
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
