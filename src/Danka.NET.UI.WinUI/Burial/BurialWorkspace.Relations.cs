using Danka.NET.Application.Burial;
using Danka.NET.Application.Maps;
using Danka.NET.Domain.Dates;
using static Danka.NET.UI.WinUI.BurialForm;
using static Microsoft.UI.Reactor.GridSize;

namespace Danka.NET.UI.WinUI;

internal sealed partial class BurialWorkspace
{
    private Element Relations(BurialSpaceDetails row)
    {
        var usable = row.Input.UsageStatus is not (UsageStatus.Vacant or UsageStatus.UnderMaintenance);
        var edit = CanEdit && usable && !Dirty;
        return VStack(12,
            Label("公開区画図", 16, true),
            targets?.State switch
            {
                PublishedMapTargetState.Found => VStack(4, targets.Targets.Select(t =>
                    Btn("PublishedMap-" + t.DocumentId, t.InternalNameRaw + " を開く", () => OpenPublished(t))
                        .WithKey(t.DocumentId.ToString())).ToArray()),
                PublishedMapTargetState.NoPublishedMap => Badge("この区画を含む公開版がありません"),
                _ => Badge("この区画は図面上の図形と結び付いていません")
            },
            CanEdit && !usable ? Badge(DisplayText.Of(row.Input.UsageStatus) + "の区画です。使用状況を確認してください。", true) : null,
            Label("使用権", 16, true),
            row.Rights.Count == 0 ? Label("使用権の記録がありません。") :
                VStack(8, row.Rights.Select(r => RightRow(r).WithKey(r.Id.ToString())).ToArray()),
            CanEdit ? Btn("NewBurialRight", "使用権を登録", () =>
                Close(() => BeginForm(new Right(Guid.NewGuid(), null, 0, new(row.Id), new()))), edit) : null,
            Label("納骨", 16, true),
            row.Interments.Count == 0 ? Label("納骨の記録がありません。") :
                VStack(8, row.Interments.Select(i => IntermentRow(i).WithKey(i.Id.ToString())).ToArray()),
            CanEdit ? Btn("NewInterment", "納骨を記録", () =>
                Close(() => BeginForm(new Interment(Guid.NewGuid(), null, 0, new(Guid.Empty, row.Id), new()))), edit) : null);
    }

    private Element RightRow(BurialRightDetails right)
    {
        var input = right.Input;
        return RecordRow("Right", right.Id, right.Status, right.EntryKind, right.CorrectionReason,
            VStack(4,
                input.HouseholdId is { } household ? Link("Household", right.Id, "世帯", household, Area.Roster) : null,
                input.HolderPersonId is { } holder ? Link("Holder", right.Id, "使用者", holder, Area.Roster) : null,
                input.ContactPersonId is { } contact ? Link("Contact", right.Id, "連絡先", contact, Area.Roster) : null,
                input.ContactNoteRaw is { } note ? Label(note) : null,
                input.KnownSince is { } date ? Label((right.EntryKind == EntryKind.Succession ? "承継日　" : "判明開始日　") + DateText(date)) : null,
                right.EndedOn is { } end ? Label((right.EntryKind == EntryKind.Relinquished ? "返還日　" : "終了日　") + DateText(end)) : null,
                right.PredecessorId is { } previous && space!.Rights.FirstOrDefault(r => r.Id == previous) is { } prior
                    ? Label("前名義　" + Holder(prior.Input), 12) : null,
                CanEdit && right.Status == CurrentRecordStatus.Current ? Toolbar(
                    Btn("SucceedRight-" + right.Id, "名義を承継…", () => Close(() =>
                        BeginForm(new Right(Guid.NewGuid(), right.Id, right.Revision, new(input.BurialSpaceId), new(), true))), !Dirty),
                    Btn("RelinquishRight-" + right.Id, "返還…", () => Close(() => BeginForm(
                        new Relinquish(Guid.NewGuid(), right.Id, right.Revision, space!.Revision, UsageStatus.UnderMaintenance, new()))), !Dirty)) : null),
            () => new Right(Guid.NewGuid(), right.Id, right.Revision, input, DateInput.From(input.KnownSince)),
            new VoidRight(right.Id, right.Revision));
    }

    private Element IntermentRow(IntermentDetails item) => RecordRow("Interment", item.Id, item.Status,
        item.EntryKind, item.CorrectionReason, VStack(4,
            Link("Deceased", item.Id, "故人", item.Input.DeceasedRecordId, Area.Memorial),
            item.Input.IntermentDate is { } date ? Label("納骨日　" + DateText(date)) : null,
            Label("納骨の種別　" + DisplayText.Of(item.IntermentKind)),
            item.EndedOn is { } end ? Label("改葬日　" + DateText(end)) : null,
            item.Input.NoteRaw is { } note ? Label(note) : null,
            CanEdit && item.Status == CurrentRecordStatus.Current ? Toolbar(
                Btn("SplitInterment-" + item.Id, "分骨…", () => StartTransfer(item, EntryKind.Split), !Dirty),
                Btn("Rebury-" + item.Id, "改葬…", () => StartTransfer(item, EntryKind.Reburial), !Dirty)) : null,
            Btn("IntermentHistory-" + item.Id, historySelection == item.Id ? "履歴を閉じる" : "納骨先の履歴", () => ToggleHistory(item)).SubtleButton(),
            historySelection == item.Id ? HistoryRows() : null),
        () => new Interment(Guid.NewGuid(), item.Id, item.Revision, item.Input, DateInput.From(item.Input.IntermentDate)),
        new CancelInterment(item.Id, item.Revision));

    private static string DateText(HistoricalDate value) => value.RawText ?? DateInput.From(value).Preview;

    private Element Link(string type, Guid record, string label, Guid id, Area target) =>
        Btn($"Burial{type}-{record}", $"{label}　{Name(id)}", () => Close(() => Runtime.Open(target, id))).SubtleButton();

    private Element RecordRow(string type, Guid id, CurrentRecordStatus state, EntryKind entry, string? correction,
        Element data, Func<BurialForm> correct, BurialForm invalidate)
    {
        var current = state == CurrentRecordStatus.Current;
        var label = entry == EntryKind.Baseline ? DisplayText.Of(state) : $"{DisplayText.Of(state)}・{DisplayText.Of(entry)}";
        return Grid([Star(), Auto], [Auto],
            VStack(4, Badge(label, state == CurrentRecordStatus.Voided), data, correction is null ? null : Label("訂正メモ　" + correction, 12)),
            current && CanCorrect ? DropDownButton("…", ContentFlyout(VStack(4,
                Btn($"Correct{type}-{id}", "記載誤りを訂正…", () => Close(() => BeginForm(correct()))),
                Btn($"Void{type}-{id}", "記録を無効にする…", () => Close(() => BeginForm(invalidate))))))
                .AutomationId($"Actions{type}-{id}").AutomationName(type == "Right" ? "使用権の管理" : "納骨記録の管理")
                .IsEnabled(!Dirty).Grid(column: 1) : null);
    }

    private Element RightForm(Right form)
    {
        var input = form.Input;
        void Change(Func<BurialRightInput, BurialRightInput> update) =>
            Edit(form, item => item with { Input = update(item.Input) });
        return VStack(12,
            form.Correction ? Badge("使用権の記載誤りを訂正します。承継には使えません。", true) : null,
            form.Correction ? Field("BurialCorrectionNote", "メモ（任意）", form.Note,
                s => Edit(form, item => item with { Note = OptionalText(s) }), !pending) : null,
            form.Succession ? Label("現在の名義　" + Holder(space!.Rights.Single(r => r.Id == form.PriorId).Input)) : null,
            Label(form.Succession ? "承継先の世帯または使用者を指定してください。" : "世帯または使用者を指定してください。", 12),
            Reference("RightHousehold", "世帯", LookupKindTarget.Household, input.HouseholdId,
                id => Change(i => i with { HouseholdId = id })),
            Reference("RightHolder", "使用者", LookupKindTarget.Person, input.HolderPersonId,
                id => Change(i => i with { HolderPersonId = id }), s => { addHolder = s; Changed(); }, addHolder),
            Reference("RightContact", "連絡先", LookupKindTarget.Person, input.ContactPersonId,
                id => Change(i => i with { ContactPersonId = id }), s => { addContact = s; Changed(); }, addContact),
            Field("RightContactNote", "連絡先の備考", input.ContactNoteRaw,
                s => Change(i => i with { ContactNoteRaw = OptionalText(s) }), !pending),
            HistoricalDateInput("KnownSince", form.Succession ? "承継日（必須）" : "判明開始日", form.Date, change => Edit(form, item => item with { Date = change(item.Date) }), !pending));
    }

    private Element IntermentForm(Interment form) =>
        VStack(12, form.Correction ? Badge("納骨記録の記載誤りを訂正します。移動・分骨には使えません。", true) : null,
            form.Correction ? Field("BurialCorrectionNote", "メモ（任意）", form.Note,
                s => Edit(form, item => item with { Note = OptionalText(s) }), !pending) : null,
            Reference("IntermentDeceased", "故人（必須）", LookupKindTarget.Deceased,
                form.Input.DeceasedRecordId == Guid.Empty ? null : form.Input.DeceasedRecordId,
                id => Edit(form, item => item with { Input = item.Input with { DeceasedRecordId = id ?? Guid.Empty } })),
            HistoricalDateInput("IntermentDate", "納骨日", form.Date, change => Edit(form, item => item with { Date = change(item.Date) }), !pending),
            Field("IntermentNote", "備考", form.Input.NoteRaw, s =>
                Edit(form, item => item with { Input = item.Input with { NoteRaw = OptionalText(s) } }), !pending));

    private Element Reference(string id, string label, LookupKindTarget target, Guid? value, Action<Guid?> set,
        Action<string?>? create = null, string? initial = null)
    {
        void Select(LookupHit hit)
        {
            catalog.Names[hit.Id] = hit.DisplayName;
            set(hit.Id);
            create?.Invoke(null);
        }
        if (initial is not null) return NewPerson(initial, Select, () => create?.Invoke(null));
        if (value is { } selected)
            return Toolbar(SelectedValue(id, label, Name(selected)), Btn(id + "Clear", "外す", () => set(null), !pending)
                .AutomationName(label + "を外す"));
        if (pending || addHolder is not null || addContact is not null) return Label($"{label}　未指定");
        return EntityLookupPicker(id, label, target, Select, create);
    }

    private string Confirmation(BurialForm form) => form switch
    {
        DeleteSpace deletion => $"区画「{space!.Input.CodeRaw}」を{(deletion.Delete ? "削除" : "復元")}します。",
        VoidRight right => $"「{Holder(space!.Rights.Single(r => r.Id == right.Id).Input)}」の使用権を無効にします。承継には使えません。",
        CancelInterment item => $"「{Name(space!.Interments.Single(i => i.Id == item.Id).Input.DeceasedRecordId)}」の納骨記録を無効にします。移動には使えません。",
        Right { Correction: true } => "訂正前の使用権を無効にし、入力内容を新しい記録として保存します。",
        Interment { Correction: true } => "訂正前の納骨記録を無効にし、入力内容を新しい記録として保存します。",
        Right { Succession: true } right => $"「{Holder(space!.Rights.Single(r => r.Id == right.PriorId).Input)}」から「{Holder(right.Input)}」に名義を変更します。前の使用権は履歴に残ります。",
        Relinquish release => $"「{space!.Input.CodeRaw}」の使用権を返還し、区画を「{DisplayText.Of(release.After)}」にします。",
        Transfer { Target: { } target } move => $"「{Name(move.DeceasedId)}」を「{space!.Input.CodeRaw}」から「{target.Name}」へ{DisplayText.Of(move.Kind)}します。" +
            (move.Kind == EntryKind.Split ? "移動元にも納骨記録が残ります。" : "移動元の納骨記録は過去の記録になります。") + UsageChange(target),
        _ => form.Action
    };
}
