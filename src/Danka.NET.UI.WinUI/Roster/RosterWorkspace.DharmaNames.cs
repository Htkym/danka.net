using Danka.NET.Application.Ledger;
using Danka.NET.Domain.Records;
using static Danka.NET.UI.WinUI.RosterDraft;

namespace Danka.NET.UI.WinUI;

internal sealed partial class RosterWorkspace
{
    private Element NameEditor(Member draft, Element fields, bool editable)
    {
        if (draft.Value.HasDeathRecord)
        {
            var name = draft.CurrentName?.Input;
            return Pair(fields, VStack(6, Label("戒名・法名"),
                Label(name?.NameRaw ?? "未登録", 16, true).AutomationId("LinkedDharmaName"),
                name?.ReadingRaw is { Length: > 0 } reading ? Label(reading) : null,
                draft.Value.Death is { } death
                    ? Btn("LinkedDeath", "過去帳を開く", () => Close(() => Runtime.Open(Area.Memorial, death.Id))) : null));
        }
        if (draft.RemovingName) return Pair(fields, Badge("保存すると生前戒名・法名の登録を取り消します。", true));
        if (draft.LivingName is not { } form)
            return Pair(fields, editable ? Btn("AddLivingName", "生前戒名・法名を登録", () =>
                Edit(draft, person => person with { LivingName = new(new(""), new()) })) : Label("生前戒名・法名　未登録"));
        void Change(Func<LivingNameForm, LivingNameForm> edit) =>
            Edit(draft, person => person.LivingName is { } current ? person with { LivingName = edit(current) } : person);
        void Input(Func<DharmaNameInput, DharmaNameInput> edit) =>
            Change(current => current with { Input = edit(current.Input) });
        var data = form.Input;
        DharmaNameKind[] options = [DharmaNameKind.Living, DharmaNameKind.Jugo, DharmaNameKind.Gyakushu];
        if (!options.Contains(data.Kind)) options = [data.Kind, .. options];
        return VStack(8,
            Pair(fields, VStack(8,
                NameField("LivingName", "生前戒名・法名（必須）", data.NameRaw, text => Input(name => name with { NameRaw = text }),
                    suggest => Input(name => name with { ReadingRaw = suggest(name.ReadingRaw) }), editable),
                Field("LivingNameReading", "戒名・法名の読み", data.ReadingRaw, text => Input(name => name with { ReadingRaw = Optional(text) }), editable))),
            Choice("LivingNameKind", "戒名・法名の区分", options, data.Kind, DharmaKindLabel, kind => Input(name => name with { Kind = kind }), editable),
            HistoricalDateInput("LivingNameGrantedOn", "授与日", form.GrantedOn,
                edit => Change(current => current with { GrantedOn = edit(current.GrantedOn) }), editable),
            Field("LivingNameNote", "授与の備考", data.NoteRaw, text => Input(name => name with { NoteRaw = Optional(text) }), editable),
            !draft.NameValid && data.Kind == DharmaNameKind.Unspecified ? Badge("改訂する場合は区分を選んでください。", true) : null,
            editable && (draft.CurrentName is null || Allowed(Permission.DeleteOrRestore))
                ? Btn("RemoveLivingName", draft.CurrentName is null ? "戒名・法名の追加をやめる" : "登録を取り消す…",
                    () => Edit(draft, person => person with { LivingName = null })).SubtleButton() : null);
    }
}

internal static partial class DankaUI
{
    public static string DharmaKindLabel(DharmaNameKind kind) => kind switch
    {
        DharmaNameKind.Living => "生前戒名・法名",
        DharmaNameKind.Jugo => "寿号",
        DharmaNameKind.Gyakushu => "逆修",
        DharmaNameKind.Posthumous => "没後戒名・法名",
        _ => "区分未記録"
    };

    public static Element? DharmaNameHistory(IReadOnlyList<DharmaNameVersion> names) =>
        names.Count == 0 ? null : Component<DharmaHistory, IReadOnlyList<DharmaNameVersion>>(names);

    private sealed class DharmaHistory : Component<IReadOnlyList<DharmaNameVersion>>
    {
        public override Element Render()
        {
            var (open, setOpen) = UseState(false);
            return VStack(8,
                Btn("DharmaHistoryToggle", open ? "戒名・法名の履歴を閉じる" : $"戒名・法名の履歴・授与記録（{Props.Count}件）", () => setOpen(!open)),
                open ? VStack(12, Props.Select(Row).ToArray()) : null);
        }

        private static Element Row(DharmaNameVersion version, int index)
        {
            var input = version.Input;
            var status = version.Status switch
            {
                CurrentRecordStatus.Current => "現在", CurrentRecordStatus.Historical => "改訂前", _ => "取消済み"
            };
            return VStack(4,
                Label($"{status}　{DharmaKindLabel(input.Kind)}　{version.CreatedAtUtc.ToLocalTime():yyyy/MM/dd HH:mm}", 12),
                Label(input.NameRaw, 15, true).AutomationId($"DharmaVersionName{index}"),
                input.ReadingRaw is { Length: > 0 } reading ? Label(reading) : null,
                input.GrantedOn is { } date ? Label("授与日　" + (date.RawText ?? DateInput.From(date).Preview)) : null,
                input.NoteRaw is { Length: > 0 } note ? Label(note) : null,
                version.ChangeReasonRaw is { Length: > 0 } reason ? Label("変更理由　" + reason, 12) : null).WithKey(version.Id.ToString("N"));
        }
    }
}
