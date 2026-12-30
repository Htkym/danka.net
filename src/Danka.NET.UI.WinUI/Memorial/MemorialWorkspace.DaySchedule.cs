using Danka.NET.Application.Export;
using Danka.NET.Application.Memorial;
using Danka.NET.Domain.Memorial;

namespace Danka.NET.UI.WinUI;

internal sealed partial class MemorialWorkspace
{
    private DayRuleDetails? dayRule;

    private sealed record DayDraft(Guid Key, int PreviousVersion, bool Inclusive, string Month, string Day,
        bool After, string Confirmation) : Draft(Key, 0)
    {
        public static DayDraft From(DayRuleDetails? rule) => new(Guid.NewGuid(), rule?.Version ?? 0,
            rule?.Policy.IncludeDeathDay ?? true, rule?.Policy.ObonMonth.ToString() ?? "",
            rule?.Policy.ObonDay.ToString() ?? "", rule?.Policy.ObonAfterFortyNine ?? true, "");
    }

    private async Task ReadDayRuleAsync(CancellationToken ct) =>
        dayRule = await Send(Permission.Read, (bus, token) => bus.SendAsync(new GetDayRule(), token), ct);

    private static string Describe(DaySchedulePolicy policy) =>
        $"{(policy.IncludeDeathDay ? "当日" : "翌日")}起算・初盆は{(policy.ObonAfterFortyNine ? "四十九日" : "命日")}を過ぎた最初の{policy.ObonMonth}月{policy.ObonDay}日";

    private Element DayRuleEditor(DayDraft days)
    {
        void Edit(Func<DayDraft, DayDraft> change)
        {
            if (!Busy && current is DayDraft active && active.Id == days.Id) Update(change(active));
        }
        return VStack(12,
            dayRule is { } rule ? VStack(4, Label($"第{rule.Version}版　{rule.ConfirmedAtUtc.ToLocalTime():yyyy/MM/dd} 確定", bold: true),
                Label(Describe(rule.Policy)), Label($"確認根拠　{rule.Confirmation}")) : null,
            Choice("DayCountStart", "初七日から百ヶ日の起算日", new[] { true, false }, days.Inclusive,
                inclusive => inclusive ? "命日を1日目とする" : "命日の翌日を1日目とする", value => Edit(d => d with { Inclusive = value })),
            Choice("ObonThreshold", "初盆を迎える時期", new[] { true, false }, days.After,
                after => after ? "四十九日を過ぎてから" : "命日を過ぎてから", value => Edit(d => d with { After = value })),
            Pair(Field("ObonMonth", "初盆の月", days.Month, text => Edit(d => d with { Month = text })),
                Field("ObonDay", "日", days.Day, text => Edit(d => d with { Day = text }))),
            Field("DayRuleConfirmation", "寺院で確認した根拠（必須）", days.Confirmation, text => Edit(d => d with { Confirmation = text })));
    }

    private Element DaySchedule(RegisterDraft draft)
    {
        if (Dirty) return Label("忌日表は保存後の没年月日から算定します。", 12);
        if (dayRule is not { } rule) return Label("「年忌規則」で忌日・初盆の設定を確定すると忌日表を表示できます。", 12);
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
