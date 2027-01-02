using Danka.NET.Application.Common;
using Danka.NET.Application.Memorial;
using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Memorial;
using static Danka.NET.Domain.Memorial.MemorialYearMath;

namespace Danka.NET.UI.WinUI;

internal sealed partial class MemorialWorkspace
{
    private static readonly int[] JodoPreset = Standard.Append(25).Order().ToArray();

    private sealed record RuleDraft(Guid Id, long Revision, LeapDayPolicy Leap, IReadOnlyList<int> Numbers,
        int DayVersion, bool Inclusive, string Month, string Day, bool After, string OtherNumber = "") : Draft(Id, Revision)
    {
        public DaySchedulePolicy Policy => new(Inclusive, NumericInput.TryParse(Month, out var month) ? month : 0,
            NumericInput.TryParse(Day, out var day) ? day : 0, After);

        public bool Matches(RuleDraft other) => this with { Numbers = other.Numbers } == other && Numbers.SequenceEqual(other.Numbers);
    }

    private async Task ReadRulesAsync(CancellationToken ct)
    {
        rules = await Send(Permission.Read, (bus, token) => bus.SendAsync(new GetMemorialRules(), token), ct);
        if (selectedRuleId == Guid.Empty) selectedRuleId = Runtime.Preferences.MemorialRuleId;
        if (!rules.Any(r => r.Id == selectedRuleId))
            selectedRuleId = rules.FirstOrDefault()?.Id ?? Guid.Empty;
        ClearResults();
    }

    private RuleDraft? SelectedRule()
    {
        var rule = rules.FirstOrDefault(r => r.Id == selectedRuleId);
        if (rule is null || dayRule is null) return null;
        var policy = dayRule.Policy;
        var numbers = rule.Snapshot.Items.Where(i => i.IsEnabled && i.YearOffset <= 998)
            .Select(i => AnniversaryNumber(i.YearOffset, i.Label)).Distinct().Order().ToArray();
        return new(rule.Id, rule.Revision, rule.Snapshot.LeapDayPolicy, numbers, dayRule.Version,
            policy.IncludeDeathDay, policy.ObonMonth.ToString(), policy.ObonDay.ToString(), policy.ObonAfterFortyNine);
    }

    private Element? RuleChoice() => rules.Count <= 1 ? null :
        Choice("CandidateRule", "年忌の設定", rules.Select(r => r.Id).ToArray(), selectedRuleId,
            id => rules.First(r => r.Id == id).NameRaw, id =>
            {
                if (id == selectedRuleId) return;
                Navigate(async ct =>
                {
                    await ReadRulesAsync(ct);
                    if (!rules.Any(r => r.Id == id)) return;
                    if (section == Section.Rules) await ReadDayRuleAsync(ct);
                    selectedRuleId = id;
                    if (!Runtime.Preferences.RememberRule(id)) Error = "選んだ年忌の設定を保存できませんでした。";
                    if (section == Section.Rules) SetDraft(SelectedRule());
                });
            }).Width(232);

    private Element Rules()
    {
        if (current is not RuleDraft rule) return Empty("年忌・忌日の設定を読み込めません。台帳を開き直してください。");
        var editable = Allowed(Permission.EditLedger);
        void Edit(Func<RuleDraft, RuleDraft> change)
        {
            if (editable && !Busy && current is RuleDraft active && active.Id == rule.Id) Update(change(active));
        }
        Element Option(int number) => Check($"Anniversary{number}", DefaultLabel(number), rule.Numbers.Contains(number),
            include => Edit(r => r with
            {
                Numbers = include ? r.Numbers.Append(number).Distinct().Order().ToArray() :
                    r.Numbers.Where(value => value != number).ToArray()
            }), editable);
        var canAdd = NumericInput.TryParse(rule.OtherNumber, out var number) && number is >= 1 and <= 999 && !rule.Numbers.Contains(number);
        var yearNow = DateTime.Today.Year;
        var sample = rule.Numbers.LastOrDefault(100);
        var deathYear = TargetDeathYear(yearNow, OffsetFromAnniversaryNumber(sample));
        var body = VStack(16,
            Toolbar(Label("年忌", 20, true), RuleChoice()),
            editable ? Toolbar(
                Btn("StandardRuleItems", "標準", () => Edit(r => r with { Numbers = Standard, OtherNumber = "" })),
                Btn("JodoRuleItems", "浄土真宗（二十五回忌含む）", () => Edit(r => r with { Numbers = JodoPreset, OtherNumber = "" }))) : null,
            Toolbar(JodoPreset.Union(rule.Numbers).Order().Select(Option).ToArray()),
            editable ? Toolbar(
                Field("OtherAnniversary", "回忌数（1～999）", rule.OtherNumber, text => Edit(r => r with { OtherNumber = text }), japanese: false).Width(172),
                Btn("AddRuleItem", "＋ その他の年忌を追加", () => Edit(r => r with
                {
                    Numbers = r.Numbers.Append(number).Order().ToArray(), OtherNumber = ""
                }), canAdd)) : null,
            rule.Numbers.Count == 0 ? Badge("年忌を一つ以上選んでください。", true) :
                Label($"例　{JapaneseDateFormatter.FormatEraYear(yearNow)}の{DefaultLabel(sample)}は{JapaneseDateFormatter.FormatEraYear(deathYear)}没の方です。"),
            Expander("くわしい設定（2月29日命日の扱い）", Toolbar(
                OptionRadio("LeapDay0", "LeapDay", "平年は要確認の印を付ける", rule.Leap == LeapDayPolicy.NeedsReview,
                    () => Edit(r => r with { Leap = LeapDayPolicy.NeedsReview }), editable),
                OptionRadio("LeapDay1", "LeapDay", "2月28日にする", rule.Leap == LeapDayPolicy.February28,
                    () => Edit(r => r with { Leap = LeapDayPolicy.February28 }), editable),
                OptionRadio("LeapDay2", "LeapDay", "3月1日にする", rule.Leap == LeapDayPolicy.March01,
                    () => Edit(r => r with { Leap = LeapDayPolicy.March01 }), editable))).AutomationId("LeapDaySettings"),
            DayRuleEditor(rule, Edit, editable));
        return Grid([GridSize.Star()], [GridSize.Star(), GridSize.Auto],
            FormScroll(body).Padding(8, 8),
            (AutoSaveActive ? AutoSaveBar() : Toolbar(
                Btn("Save", "保存", Save, CanSave, true),
                Btn("CancelEdit", "元に戻す", () => { Discard(); Changed(); }, Dirty)).IsVisible(editable)).Grid(row: 1).Margin(8, 8));
    }

    private static Element OptionRadio(string id, string group, string label, bool selected, Action choose, bool editable) =>
        RadioButton(label, selected, value => { if (value && !selected) choose(); }, group)
            .AutomationId(id).AutomationName(label).IsEnabled(editable).WithKey(id);

    private Func<Guid, CancellationToken, Task<Action>> CaptureRuleSave(RuleDraft snapshot)
    {
        var changedDays = snapshot.Policy != ((RuleDraft)original!).Policy;
        var request = new SaveMemorialRule(Guid.Empty, snapshot.Id, snapshot.Revision, snapshot.Leap,
            snapshot.Numbers, changedDays ? snapshot.Policy : null, snapshot.DayVersion);
        MemorialService.ValidateSave(request);
        return async (id, ct) =>
        {
            var result = await Send(Permission.EditLedger, (bus, token) => bus.SendAsync(request with { OperationId = id }, token), ct);
            return () =>
            {
                if (current is not RuleDraft live || live.Id != snapshot.Id || live.Revision != snapshot.Revision) return;
                var dayVersion = changedDays ? snapshot.DayVersion + 1 : snapshot.DayVersion;
                original = snapshot with { Revision = result.Revision, DayVersion = dayVersion };
                current = snapshot.Matches(live) ? original : live with { Revision = result.Revision, DayVersion = dayVersion };
            };
        };
    }

    private static int Integer(string input, string field) => NumericInput.TryParse(input, out var value) ? value :
        throw new UseCaseException("NUMBER_INVALID", $"{field}には整数を入力してください。");
}
