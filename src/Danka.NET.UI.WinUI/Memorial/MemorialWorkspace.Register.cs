using Danka.NET.Application.Common;
using Danka.NET.Application.Ledger;

namespace Danka.NET.UI.WinUI;

internal sealed partial class MemorialWorkspace
{
    private sealed record RegisterDraft(DeceasedDetails Details, DateInput Death) : Draft(Details.Id, Details.Revision)
    {
        public bool RecordNameHistory { get; init; }
        public bool RemoveName { get; init; }
        public bool ManualNameChange => RecordNameHistory || RemoveName;
        public DeathSubject? Subject { get; init; }
        public IReadOnlyList<RepresentativeChange> Replacements { get; init; } = [];
        public BurialTarget? Target { get; init; }
        public DateInput IntermentDate { get; init; } = new();
        public string IntermentNote { get; init; } = "";
        public bool HasPlacementInput => !IntermentDate.IsEmpty || IntermentNote.Length > 0;
        public bool Ready => Revision > 0 || (Details.Input.PersonId != Guid.Empty && (!HasPlacementInput || Target is not null) &&
            Target?.Usage != UsageStatus.UnderMaintenance && !Death.IsEmpty && !string.IsNullOrWhiteSpace(Details.Input.SecularNameRaw) &&
            (Subject?.Memberships.Count(home => home.IsRepresentative) ?? 0) == Replacements.Count);

        public bool Matches(RegisterDraft other) => Id == other.Id && RecordNameHistory == other.RecordNameHistory
            && RemoveName == other.RemoveName && Death == other.Death && Details.Input == other.Details.Input
            && Subject == other.Subject && Replacements.SequenceEqual(other.Replacements) && Target == other.Target
            && IntermentDate == other.IntermentDate && IntermentNote == other.IntermentNote
            && Details.Households.SequenceEqual(other.Details.Households) && Details.RelatedPeople.SequenceEqual(other.Details.RelatedPeople);
    }

    private IReadOnlyList<DeceasedListRow> records = [];
    private Dictionary<Guid, string> people = [], households = [];
    private string search = "";
    private bool trash;
    private string? initialPersonName;
    private Guid? lastRelated;

    private static readonly TableColumnDef<DeceasedListRow>[] DeceasedColumns =
    [
        new("SecularName", "俗名", 148, d => d.SecularNameRaw),
        new("DharmaName", "戒名・法名", 168, d => d.DharmaNameRaw),
        new("DeathYear", "没年", 80, d => d.DeathYear),
        new("DeathDate", "没年月日・原記載", 168, d => d.DeathDateRaw),
        new("Verification", "確認", 108, d => DisplayText.Of(d.VerificationStatus)),
        new("RecordedAge", "年齢の原記載", 124, d => $"{d.RecordedAgeLabel}{d.RecordedAgeText}"),
        new("SecularReading", "読み", 140, d => d.SecularReadingRaw),
        new("DharmaReading", "戒名・法名の読み", 160, d => d.DharmaReadingRaw),
        new("HouseholdCount", "世帯数", 88, d => d.HouseholdCount),
        new("Households", "世帯名", 180, d => d.Households, false),
        new("BirthDate", "生年月日", 156, d => d.BirthDateRaw, false),
        new("Note", "備考", 200, d => d.NoteRaw?.ReplaceLineEndings(" "), false)
    ];

    private Element Register()
    {
        var toolbar = Toolbar(
            Search("DeceasedSearch", search, value => Run(async ct =>
            {
                records = await ReadDeceasedAsync(value, trash, ct);
                search = value;
            }), "俗名・戒名（法名）・読み・別名"),
            Allowed(Permission.DeleteOrRestore)
                ? Switcher("DeceasedFilter", ["登録中", "ごみ箱"], trash ? 1 : 0, i => Navigate(async ct =>
                {
                    var next = i == 1;
                    records = await ReadDeceasedAsync(search, next, ct);
                    trash = next;
                    SetDraft(null);
                })) : null,
            ColumnSettings("Deceased", "DeceasedGrid", DeceasedColumns),
            Allowed(Permission.EditLedger) && !trash ? Btn("NewDeceased", "故人を追加", ChooseSubject, primary: true) : null,
            RegisterPdfButton(false), RegisterPdfButton(true));
        if (records.Count == 0)
            return ListArea(toolbar, Empty(search.Length != 0 ? "該当する過去帳がありません" : trash
                ? "ごみ箱は空です" : "名簿から人物を選んで、最初の故人を登録できます。"));
        return ListArea(toolbar, RecordTable("DeceasedGrid", records, d => d.Id.ToString("N"), row =>
        {
            if (current?.Id == row.Id) return;
            Navigate(ct => OpenDeceasedAsync(row.Id, ct, row.IsDeleted));
        }, null, TableLayoutResolver.Resolve(DeceasedColumns, Runtime.Preferences.Table("DeceasedGrid"))));
    }

    private async Task<IReadOnlyList<DeceasedListRow>> ReadDeceasedAsync(string filter, bool deleted, CancellationToken ct) =>
        await Send(deleted ? Permission.DeleteOrRestore : Permission.Read,
            (bus, token) => bus.SendAsync(new GetDeceasedList(filter, Deleted: deleted), token), ct);

    private async Task OpenDeceasedAsync(Guid id, CancellationToken ct, bool deleted = false)
    {
        var selection = current;
        await ReadDayRuleAsync(ct);
        var details = await Send(deleted ? Permission.DeleteOrRestore : Permission.Read, (bus, token) => bus.SendAsync(new GetDeceased(id, deleted), token), ct)
            ?? throw new UseCaseException("RECORD_NOT_FOUND", "該当する故人が見つかりません。");
        var names = new Dictionary<Guid, string>();
        var families = new Dictionary<Guid, string>();
        foreach (var person in details.RelatedPeople.Select(x => x.RelatedPersonId).Append(details.Input.PersonId).Distinct())
            names[person] = await Send(Permission.Read, (bus, token) => bus.SendAsync(new GetPerson(person), token), ct) is { } found
                ? NamePairText.Format(found) : "登録のない人物";
        foreach (var family in details.Households)
            families[family.HouseholdId] = (await Send(Permission.Read, (bus, token) => bus.SendAsync(new GetHousehold(family.HouseholdId), token), ct))
                ?.Input.DisplayNameRaw ?? "登録のない世帯";
        if (current != selection) throw new UseCaseException("SELECTION_CHANGED", "選択中の記録を確認してください。");
        people = names;
        households = families;
        SetDraft(new RegisterDraft(details, DateInput.From(details.Input.DeathDate)));
    }

    private bool CanSaveName(RegisterDraft draft)
    {
        if (original is not RegisterDraft { Revision: > 0 } saved || string.IsNullOrWhiteSpace(saved.Details.Input.DharmaNameRaw)) return true;
        if (draft.RemoveName) return Allowed(Permission.DeleteOrRestore);
        var name = draft.Details.Input.DharmaNameRaw;
        return !string.IsNullOrWhiteSpace(name) && (!draft.RecordNameHistory || name != saved.Details.Input.DharmaNameRaw);
    }

    private bool CanEditRegister(RegisterDraft draft) => initialPersonName is null && Allowed(Permission.EditLedger) &&
        !draft.Details.IsDeleted && pending == Pending.Edit;

    private Element RegisterEditor(RegisterDraft draft)
    {
        var details = draft.Details;
        var input = details.Input;
        bool editable = CanEditRegister(draft);
        bool canRemove = Allowed(Permission.DeleteOrRestore);
        void Input(Func<DeceasedInput, DeceasedInput> update) =>
            ChangeRegister(draft.Id, d => d with { Details = d.Details with { Input = update(d.Details.Input) } });

        return VStack(12,
            draft.Revision > 0 && !details.IsDeleted ? Btn("DeceasedFamilyTree", "家系図を開く",
                () => Close(() => Runtime.OpenFamilyTree(input.PersonId))) : null,
            draft.Subject is { } selected ? SelectedSubject(selected) :
                draft.Revision == 0 ? Badge("俗名と読みを名簿にも登録します") :
                Label($"名簿　{people.GetValueOrDefault(input.PersonId)}", 16, true),
            draft.Revision == 0 && editable ? Btn("ReselectDeceased", "本人を選び直す", ChooseSubject).SubtleButton() : null,
            Pair(VStack(8,
                NameField("SecularName", "俗名（必須）", input.SecularNameRaw, x => Input(i => i with { SecularNameRaw = x }),
                    suggest => Input(i => i with { SecularReadingRaw = suggest(i.SecularReadingRaw) }), editable),
                Field("SecularReading", "俗名の読み", input.SecularReadingRaw, x => Input(i => i with { SecularReadingRaw = OptionalText(x) }), editable)),
                VStack(8,
                NameField("DharmaName", "戒名・法名", input.DharmaNameRaw, x => Input(i => i with { DharmaNameRaw = OptionalText(x) }),
                    suggest => Input(i => i with { DharmaReadingRaw = suggest(i.DharmaReadingRaw) }), editable && !draft.RemoveName),
                Field("DharmaReading", "戒名・法名の読み", input.DharmaReadingRaw, x => Input(i => i with { DharmaReadingRaw = OptionalText(x) }), editable && !draft.RemoveName))),
            draft.RecordNameHistory ? Badge("前の戒名・法名を履歴に残します。改訂後の名前を入力してください。")
                : editable && !Dirty && !AutoSaving && draft.Revision > 0 && !string.IsNullOrWhiteSpace(input.DharmaNameRaw)
                    ? Btn("ReviseDharmaName", "新しい戒名として改訂（履歴を残す）", () =>
                    {
                        if (!Dirty && !AutoSaving) ChangeRegister(draft.Id, d => d with { RecordNameHistory = true });
                    }) : null,
            draft.RemoveName ? Badge("戒名・法名を取り消します。", true)
                : editable && canRemove && !draft.RecordNameHistory && !AutoSaving &&
                    original is RegisterDraft { Revision: > 0, Details.Input.DharmaNameRaw.Length: > 0 } &&
                    (!Dirty || string.IsNullOrWhiteSpace(input.DharmaNameRaw))
                    ? Btn("RemoveDeceasedName", "戒名・法名を取り消す…", () =>
                    {
                        if (!AutoSaving) ChangeRegister(draft.Id, d => d with
                        {
                            RemoveName = true,
                            Details = d.Details with { Input = d.Details.Input with { DharmaNameRaw = null, DharmaReadingRaw = null } }
                        });
                    }) : null,
            DharmaNameHistory(details.DharmaNames),
            HistoricalDateInput("DeathDate", "没年月日（必須）", draft.Death,
                change => ChangeRegister(draft.Id, d => d with { Death = change(d.Death) }), editable),
            Pair(Field("AgeLabel", "年齢の種別", input.RecordedAgeLabel, x => Input(i => i with { RecordedAgeLabel = OptionalText(x) }), editable),
                 Field("AgeRaw", "年齢の原記載", input.RecordedAgeText, x => Input(i => i with { RecordedAgeText = OptionalText(x) }), editable)),
            Label(draft.Death.ReferenceAge(details.BirthDate, draft.Revision == 0 ? null : input.DeathDate)),
            draft.Revision > 0 && !details.IsDeleted ? DaySchedule(draft) : null,
            Field("DeceasedNote", "備考", input.NoteRaw, x => Input(i => i with { NoteRaw = OptionalText(x) }), editable),
            Label("世帯", 16, true),
            editable ? EntityLookupPicker("DeceasedHousehold", "世帯を追加", LookupKindTarget.Household, hit => AddHousehold(draft.Id, hit),
                includes: id => details.Households.Any(link => link.HouseholdId == id)) : null,
            VStack(8, details.Households.Select(row => HouseholdRow(draft.Id, row, editable, canRemove).WithKey(row.Id.ToString())).ToArray()),
            Label("関係者", 16, true),
            editable ? Btn("DeceasedRelated", "名簿から関係者を追加", () => Run(ct => ChooseRelatedAsync(draft.Id, ct))) : null,
            editable && lastRelated is { } added && details.RelatedPeople.Any(link => link.RelatedPersonId == added)
                ? SelectedValue("DeceasedRelated", "追加済み", people[added]) : null,
            initialPersonName is not null ? InlinePerson(draft.Id) : null,
            VStack(8, details.RelatedPeople.Select(row => RelatedRow(draft.Id, row, editable, canRemove).WithKey(row.Id.ToString())).ToArray()),
            draft.Revision == 0 ? RegistrationOptions(draft, editable) : null,
            canRemove && draft.Revision > 0 && !Dirty ? Btn("DeceasedTrashAction", details.IsDeleted ? "復元…" : "ごみ箱に移す…",
                () => Prepare(details.IsDeleted ? Pending.Restore : Pending.Delete)) : null);
    }

    private Element InlinePerson(Guid id) => NewPerson(initialPersonName!, hit =>
    {
        initialPersonName = null;
        AddRelatedPerson(id, hit);
    }, () => initialPersonName = null);

    private void ChangeRegister(Guid id, Func<RegisterDraft, RegisterDraft> change)
    {
        if (current is RegisterDraft d && d.Id == id && CanEditRegister(d))
            Update(change(d));
    }

    private void AddRelatedPerson(Guid id, LookupHit hit)
    {
        ChangeRegister(id, d =>
        {
            var details = d.Details;
            var input = details.Input;
            if (details.RelatedPeople.Any(x => x.RelatedPersonId == hit.Id) || input.PersonId == hit.Id)
            {
                Error = "本人や登録済みの関係者は選択できません。";
                return d;
            }
            people[hit.Id] = hit.DisplayName;
            lastRelated = hit.Id;
            return d with { Details = details with { RelatedPeople = (RelatedPersonInput[])[.. details.RelatedPeople, new(Guid.NewGuid(), hit.Id)] } };
        });
    }

    private void AddHousehold(Guid id, LookupHit hit)
    {
        ChangeRegister(id, d =>
        {
            if (d.Details.Households.Any(row => row.HouseholdId == hit.Id))
            {
                Error = "この世帯は登録済みです。";
                return d;
            }
            households[hit.Id] = hit.Name;
            return d with { Details = d.Details with { Households = (HouseholdRelationInput[])[.. d.Details.Households, new(Guid.NewGuid(), hit.Id)] } };
        });
    }

    private Element HouseholdRow(Guid id, HouseholdRelationInput link, bool editable, bool canRemove)
    {
        var key = $"DeceasedFamily{link.Id:N}";
        void Edit(Func<HouseholdRelationInput, HouseholdRelationInput>? change) => ChangeRegister(id, d => d with
        {
            Details = d.Details with
            {
                Households = d.Details.Households.Where(row => row.Id != link.Id || change is not null)
                    .Select(row => row.Id == link.Id ? change!(row) : row).ToArray()
            }
        });
        var inherited = current is RegisterDraft { Subject: { } subject } && subject.Memberships.Any(home => home.HouseholdId == link.HouseholdId);
        var saved = original is RegisterDraft baseline && baseline.Details.Households.Any(row => row.Id == link.Id);
        return VStack(4,
            Toolbar(Btn(key + "Open", households[link.HouseholdId], () => Close(() => Runtime.Open(Area.Roster, link.HouseholdId))).SubtleButton(),
                inherited ? Badge("名簿から引継ぎ") : editable && (!saved || canRemove) ? Btn(key + "Remove", saved ? "解除" : "取り消す", () => Edit(null)) : null),
            Pair(Field(key + "Relation", "続柄", link.RelationshipRaw, x => Edit(row => row with { RelationshipRaw = OptionalText(x) }), editable),
                 Field(key + "Note", "関係の備考", link.NoteRaw, x => Edit(row => row with { NoteRaw = OptionalText(x) }), editable)));
    }

    private Element RelatedRow(Guid id, RelatedPersonInput link, bool editable, bool canRemove)
    {
        var key = $"DeceasedPerson{link.Id:N}";
        void Edit(Func<RelatedPersonInput, RelatedPersonInput>? change) => ChangeRegister(id, d => d with
        {
            Details = d.Details with
            {
                RelatedPeople = d.Details.RelatedPeople.Where(row => row.Id != link.Id || change is not null)
                    .Select(row => row.Id == link.Id ? change!(row) : row).ToArray()
            }
        });
        var saved = original is RegisterDraft baseline && baseline.Details.RelatedPeople.Any(row => row.Id == link.Id);
        return VStack(4,
            Toolbar(Btn(key + "Open", people[link.RelatedPersonId], () => Close(() => Runtime.Open(Area.Roster, link.RelatedPersonId))).SubtleButton(),
                editable && (!saved || canRemove) ? Btn(key + "Remove", saved ? "解除" : "取り消す", () => Edit(null)) : null),
            Pair(Field(key + "Relation", "続柄", link.RelationshipRaw, x => Edit(row => row with { RelationshipRaw = OptionalText(x) }), editable),
                 Field(key + "Role", "役割", link.RoleLabelRaw, x => Edit(row => row with { RoleLabelRaw = OptionalText(x) }), editable)),
            Field(key + "Note", "関係の備考", link.NoteRaw, x => Edit(row => row with { NoteRaw = OptionalText(x) }), editable));
    }

    private Task<LedgerSaveResult> SaveDeceasedAsync(RegisterDraft draft, Pending action, Guid operation, CancellationToken ct)
    {
        if (action is Pending.Delete or Pending.Restore)
        {
            var change = new SetDeceasedDeleted(operation, draft.Id, draft.Revision, action == Pending.Delete);
            return Send(Permission.DeleteOrRestore, (bus, token) => bus.SendAsync(change, token), ct);
        }

        var request = DeceasedCommand(draft, operation);
        if (draft.Revision == 0)
        {
            var register = new RegisterDeath(request, draft.Subject?.Revision ?? 0, draft.Replacements,
                draft.Target?.Placement(draft.IntermentDate, User.UserId, draft.IntermentNote));
            return Send(Permission.EditLedger, (bus, token) => bus.SendAsync(register, token), ct);
        }
        return Send(Permission.EditLedger, (bus, token) => bus.SendAsync(request, token), ct);
    }

    private SaveDeceased DeceasedCommand(RegisterDraft draft, Guid operation)
    {
        var details = draft.Details;
        if (details.Input.PersonId == Guid.Empty)
            throw new UseCaseException("REFERENCE_INVALID", "名簿から故人本人を選択してください。");
        if (details.RelatedPeople.Any(p => p.RelatedPersonId == details.Input.PersonId))
            throw new UseCaseException("REFERENCE_INVALID", "故人本人を関係者として追加することはできません。");
        var deathDate = draft.Death.ToDate(User.UserId)
            ?? throw new UseCaseException("DATE_REQUIRED", "没年月日の原記載か判明している日付を入力してください。");
        return new SaveDeceased(operation, draft.Id, draft.Revision,
            details.Input with { DeathDate = deathDate }, draft.RecordNameHistory)
        {
            Households = details.Households, RelatedPeople = details.RelatedPeople
        };
    }

    private void ApplyRegisterSave(RegisterDraft saved, DeceasedInput input, long revision)
    {
        if (current is not RegisterDraft latest || latest.Id != saved.Id || latest.Revision != saved.Revision) return;
        var history = saved.Details.DharmaNames.Select(name =>
            name.Status != CurrentRecordStatus.Current ? name :
            input.DharmaNameRaw is not { } changed ? name with { Status = CurrentRecordStatus.Voided } :
            name with { Input = name.Input with { NameRaw = changed, ReadingRaw = input.DharmaReadingRaw } }).ToArray();
        RegisterDraft Rebase(RegisterDraft draft) => draft with
        {
            Revision = revision,
            Details = draft.Details with
            {
                Revision = revision, DharmaNames = history,
                Input = draft.Details.Input with { DeathDate = input.DeathDate }
            }
        };
        original = Rebase(saved);
        current = latest.Matches(saved) ? original : Rebase(latest);
        records = records.Select(row => row.Id != saved.Id ? row : row with
        {
            Revision = revision, SecularNameRaw = input.SecularNameRaw, SecularReadingRaw = input.SecularReadingRaw,
            DharmaNameRaw = input.DharmaNameRaw, DharmaReadingRaw = input.DharmaReadingRaw,
            DeathYear = input.DeathDate.GregorianYear, DeathDateRaw = input.DeathDate.RawText,
            VerificationStatus = input.DeathDate.VerificationStatus, RecordedAgeLabel = input.RecordedAgeLabel,
            RecordedAgeText = input.RecordedAgeText, HouseholdCount = saved.Details.Households.Count,
            Households = string.Join("・", saved.Details.Households.Select(link => households[link.HouseholdId])),
            NoteRaw = input.NoteRaw
        }).ToArray();
        ClearResults();
    }
}
