using Danka.NET.Application.Export;
using Danka.NET.Application.Memorial;
using Danka.NET.Domain.Memorial;

namespace Danka.NET.UI.WinUI;

internal sealed partial class MemorialWorkspace
{
    private DayRuleDetails? dayRule;

    private async Task ReadDayRuleAsync(CancellationToken ct) =>
        dayRule = await Send(Permission.Read, (bus, token) => bus.SendAsync(new GetDayRule(), token), ct);

    private static string Describe(DaySchedulePolicy policy) =>
        $"{(policy.IncludeDeathDay ? "当日" : "翌日")}起算・初盆は{(policy.ObonAfterFortyNine ? "四十九日" : "命日")}を過ぎた最初の{policy.ObonMonth}月{policy.ObonDay}日";

    private static Element DayRuleEditor(RuleDraft rule, Action<Func<RuleDraft, RuleDraft>> edit, bool editable)
    {
        var day = rule.Policy;
        return VStack(10,
            Label("忌日と初盆", 20, true),
            Label("初七日から百ヶ日の数え方", bold: true),
            Toolbar(
                OptionRadio("DayCountStart0", "DayCountStart", "命日を1日目とする", day.IncludeDeathDay,
                    () => edit(r => r with { Inclusive = true }), editable),
                OptionRadio("DayCountStart1", "DayCountStart", "命日の翌日を1日目とする", !day.IncludeDeathDay,
                    () => edit(r => r with { Inclusive = false }), editable)),
            Label("お盆の基準日", bold: true),
            Toolbar(
                OptionRadio("ObonDate0", "ObonDate", "8月13日", day is { ObonMonth: 8, ObonDay: 13 },
                    () => edit(r => r with { Month = "8", Day = "13" }), editable),
                OptionRadio("ObonDate1", "ObonDate", "7月13日", day is { ObonMonth: 7, ObonDay: 13 },
                    () => edit(r => r with { Month = "7", Day = "13" }), editable),
                Field("ObonMonth", "月", rule.Month, text => edit(r => r with { Month = text }), editable, japanese: false).Width(80),
                Field("ObonDay", "日", rule.Day, text => edit(r => r with { Day = text }), editable, japanese: false).Width(80)),
            day.IsValid ? null : Badge("毎年存在する月日を指定してください。", true),
            Label("初盆を迎える時期", bold: true),
            Toolbar(
                OptionRadio("ObonThreshold0", "ObonThreshold", "四十九日を過ぎてから", day.ObonAfterFortyNine,
                    () => edit(r => r with { After = true }), editable),
                OptionRadio("ObonThreshold1", "ObonThreshold", "命日を過ぎてから", !day.ObonAfterFortyNine,
                    () => edit(r => r with { After = false }), editable)));
    }

    private Element DaySchedule(RegisterDraft draft)
    {
        if (Dirty) return Label("保存すると、没年月日をもとに忌日表を作ります。", 12);
        if (dayRule is not { } rule) return Label("「年忌・忌日の設定」を確認してください。", 12);
        var dates = rule.Policy.Calculate(draft.Details.Input.DeathDate);
        if (dates is null) return Label("忌日表には確認済みの没年月日が必要です。", 12);
        var names = NamePairText.Format(draft.Details.Input);
        return VStack(6, Toolbar(Label("忌日表", 16, true),
                Allowed(Permission.ExportLedgerPdf) ? Btn("DaySchedulePdf", "遺族控えPDF…", () => Run(ct =>
                    ExportReportAsync(new ReportSelection.DaySchedule(draft.Id, draft.Revision, rule.Id), "忌日表",
                        $"「{names}」の命日と忌日表を1ページで出力します。",
                        () => current == draft && dayRule == rule && !Dirty, ct))) : null),
            Label(names, 16, true).AutomationId("DayScheduleNames"),
            Label(Describe(rule.Policy), 12),
            VStack(4, dates.Select(day => Pair(Label(day.Label), Label($"{day.Date:yyyy年M月d日}"))
                .WithKey(day.Label)).ToArray()).AutomationId("DaySchedule"));
    }
}
