using Danka.NET.Domain.Dates;

namespace Danka.NET.UI.WinUI;

internal static partial class DankaUI
{
    public static Element HistoricalDateInput(string id, string label, DateInput value, Action<Func<DateInput, DateInput>> change, bool enabled = true) =>
        Component<DateField, DateProps>(new(id, label, value, change, enabled)).WithKey(id);

    private sealed record DateProps(string Id, string Label, DateInput Value, Action<Func<DateInput, DateInput>> Change, bool Enabled);

    private sealed class DateField : Component<DateProps>
    {
        public override Element Render()
        {
            var (expanded, expand) = UseState(false);
            var (id, label, value, change, enabled) = Props;
            var preview = value.Preview;
            Element line = Grid([GridSize.Star(), GridSize.Auto], [GridSize.Auto],
                Field(id, label, value.Raw, text => change(current =>
                    text == current.Raw ? current : DateInput.Parse(text) with { Note = current.Note }), enabled),
                Btn(id + "Details", preview, () => expand(!expanded))
                    .AutomationName($"{label}　{preview}　照合・根拠を編集").ToolTip("照合・根拠を編集")
                    .VAlign(Microsoft.UI.Xaml.VerticalAlignment.Bottom).Margin(8, 0, 0, 0).Grid(column: 1));
            var basis = value.Note.Length == 0 ? "過去帳原記載" : value.Note;
            if (enabled && value.Proposal is { } conversion)
            {
                Element Chip(string text) => ToggleButton(text, basis == text,
                    selected => { if (selected) change(current => current with { Note = text }); })
                    .AutomationName(text).AutomationId(id + "Evidence" + text);
                line = VStack(4, line, Toolbar(Chip("過去帳原記載"), Chip("位牌照合"), Chip("墓誌照合"), Chip("届出確認")),
                    Btn(id + "ConfirmConversion", "西暦換算を確定", () => change(current =>
                        current.Proposal == conversion ? current.ConfirmConversion(basis, DateTimeOffset.UtcNow) : current),
                        !string.IsNullOrWhiteSpace(basis)));
            }
            if (value.ReferenceYear is { } year)
                line = VStack(4, line, Label($"参考西暦年　{year}年（旧暦11〜12月は翌年の可能性あり）", 12));
            if (!expanded) return line;

            void Update(Func<DateInput, DateInput> edit) => change(current => edit(current).Revise());
            return VStack(8, line,
                value.Proposal is { } proposal ? VStack(4,
                    Label("換算を確認するまでは原記載のみ保存します。", 12),
                    Btn(id + "UseProposal", "換算候補を使う", () => change(current => current.Proposal == proposal ? proposal with { Note = current.Note } : current), enabled)) : null,
                Grid([GridSize.Star(), GridSize.Px(8), GridSize.Star()], [GridSize.Auto],
                    Choice(id + "Calendar", "暦", Enum.GetValues<CalendarKind>(), value.Calendar, x => DisplayText.Of(x),
                        x => Update(current => current with { Calendar = x }), enabled),
                    Choice(id + "Precision", "精度", Enum.GetValues<DatePrecision>(), value.Precision, x => DisplayText.Of(x),
                        x => Update(current => current with { Precision = x }), enabled).Grid(column: 2)),
                Grid([GridSize.Star(2), GridSize.Px(8), GridSize.Star(), GridSize.Px(8), GridSize.Star()], [GridSize.Auto],
                    Field(id + "Year", "西暦年", value.Year, x => Update(current => current with { Year = x }), enabled, japanese: false),
                    Field(id + "Month", "月", value.Month, x => Update(current => current with { Month = x }), enabled, japanese: false).Grid(column: 2),
                    Field(id + "Day", "日", value.Day, x => Update(current => current with { Day = x }), enabled, japanese: false).Grid(column: 4)),
                Choice(id + "Basis", "西暦の根拠", Enum.GetValues<GregorianBasis>(), value.Basis, x => DisplayText.Of(x),
                    x => Update(current => current with { Basis = x }), enabled),
                Field(id + "Note", value.Basis == GregorianBasis.HumanConfirmedConversion ? "換算根拠（必須）" : "根拠メモ",
                    value.Note, x => change(current => (current with { Note = x }).Revise() with { Proposal = current.Proposal }), enabled),
                Choice(id + "Verification", "確認状態", Enum.GetValues<VerificationStatus>(), value.Verification, x => DisplayText.Of(x),
                    x => change(current => current with
                    {
                        Verification = x, VerifiedBy = null,
                        VerifiedAt = x == VerificationStatus.Confirmed ? DateTimeOffset.UtcNow : null
                    }), enabled && value.Proposal is null),
                value.VerifiedAt is { } at ? Label($"確認日時　{at.ToLocalTime():yyyy/MM/dd HH:mm}", 12) : null,
                enabled && !value.IsEmpty ? Btn(id + "Clear", "日付を外す", () => change(_ => new())) : null);
        }
    }
}
