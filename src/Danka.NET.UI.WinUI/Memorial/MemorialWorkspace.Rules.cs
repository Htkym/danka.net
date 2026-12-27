using Danka.NET.Application.Common;
using Danka.NET.Application.Memorial;
using Danka.NET.Domain.Memorial;

namespace Danka.NET.UI.WinUI;

internal sealed partial class MemorialWorkspace
{
    private sealed record RuleItem(Guid Id, string Code, string Label, string Offset, string Order, bool Enabled);

    private sealed record RuleDraft(Guid Id, long Revision, string Code, string Version, string Name,
        string FromYear, string ToYear, LeapDayPolicy Leap, RuleSetStatus Status, string? Confirmation,
        IReadOnlyList<RuleItem> Items, bool NewVersion = false) : Draft(Id, Revision)
    {
        public static RuleDraft From(MemorialRuleDetails rule) => new(rule.Id, rule.Revision, rule.RuleSetCode,
            rule.Snapshot.Version.ToString(), rule.NameRaw, rule.Snapshot.EffectiveFromTargetYear.ToString(),
            rule.Snapshot.EffectiveToTargetYear?.ToString() ?? "", rule.Snapshot.LeapDayPolicy, rule.Snapshot.Status,
            rule.ConfirmationNoteRaw, rule.Snapshot.Items.Select(item => new RuleItem(item.Id, item.ItemCode, item.Label,
                item.YearOffset.ToString(), item.SortOrder.ToString(), item.IsEnabled)).ToArray());

        public bool Matches(RuleDraft other) => this with { Items = other.Items } == other && Items.SequenceEqual(other.Items);
    }

    private Element Rules()
    {
        var canManage = Allowed(Permission.ConfirmMemorialRules);
        var toolbar = Toolbar(Label($"{rules.Count} 版"),
            canManage ? Btn("EditDayRule", "忌日・初盆の設定…", () => Close(() => SetDraft(DayDraft.From(dayRule)))) : null,
            dayRule is { } rule ? Label(Describe(rule.Policy), 12) : Badge("忌日未設定", true),
            canManage ? Btn("NewMemorialRule", "新規規則", () => Close(() => SetDraft(new RuleDraft(
                Guid.NewGuid(), 0, "", "1", "", "", "", LeapDayPolicy.NeedsReview, RuleSetStatus.Draft, null, []))), primary: true) : null);
        if (rules.Count == 0)
            return ListArea(toolbar, Empty(canManage ? "年忌規則を作り、年忌ごとの加算年を登録してください。" : "年忌規則はまだ登録されていません。"));
        return ListArea(toolbar, Table("MemorialRulesGrid", rules, r => r.Id.ToString("N"), row =>
        {
            if (current?.Id == row.Id) return;
            Close(() => SetDraft(RuleDraft.From(row)));
        },
            ("規則名", 184, r => r.NameRaw),
            ("版", 72, r => r.Snapshot.Version),
            ("状態", 110, r => RuleStatus(r.Snapshot.Status)),
            ("適用開始年", 120, r => r.Snapshot.EffectiveFromTargetYear),
            ("適用終了年", 120, r => r.Snapshot.EffectiveToTargetYear),
            ("閏日の扱い", 140, r => LeapLabel(r.Snapshot.LeapDayPolicy)),
            ("規則コード", 140, r => r.RuleSetCode),
            ("確定日時", 164, r => r.Snapshot.ConfirmedAtUtc?.ToLocalTime().ToString("yyyy/MM/dd HH:mm"))));
    }

    private static string RuleStatus(RuleSetStatus status) => status switch
    {
        RuleSetStatus.Confirmed => "確定済み",
        RuleSetStatus.Retired => "廃止済み",
        _ => "下書き"
    };

    private static string LeapLabel(LeapDayPolicy policy) => policy switch
    {
        LeapDayPolicy.February28 => "2月28日",
        LeapDayPolicy.March01 => "3月1日",
        _ => "要確認"
    };

    private void ReplaceRules(IReadOnlyList<MemorialRuleDetails> updated)
    {
        rules = updated;
        if (selectedRuleId == Guid.Empty) selectedRuleId = Runtime.Preferences.MemorialRuleId;
        if (!rules.Any(r => r.Id == selectedRuleId && r.Snapshot.Status == RuleSetStatus.Confirmed))
            selectedRuleId = Guid.Empty;
        ClearResults();
    }

    private void CreateVersion(RuleDraft source)
    {
        if (Dirty || current != source) return;
        var latest = rules.Where(r => r.RuleSetCode == source.Code).Max(r => r.Snapshot.Version);
        if (latest == int.MaxValue)
        {
            Error = "この規則コードは版番号の上限に達しています。別のコードで作成してください。";
            Changed();
            return;
        }
        SetDraft(source with
        {
            Id = Guid.NewGuid(), Revision = 0, Version = (latest + 1).ToString(), Status = RuleSetStatus.Draft,
            NewVersion = true, Confirmation = null, Items = source.Items.Select(i => i with { Id = Guid.NewGuid() }).ToArray()
        });
        original = null;
        Changed();
    }

    private Element RuleEditor(RuleDraft rule)
    {
        var admin = Allowed(Permission.ConfirmMemorialRules);
        var editable = admin && rule.Status == RuleSetStatus.Draft && pending == Pending.Edit;
        var existing = rule.Revision != 0;
        void Edit(Func<RuleDraft, RuleDraft> update)
        {
            if (editable && current is RuleDraft r && r.Id == rule.Id) Update(update(r));
        }

        return VStack(12,
            Toolbar(Badge(RuleStatus(rule.Status), rule.Status == RuleSetStatus.Retired),
                admin && existing && !Dirty && rule.Status == RuleSetStatus.Draft
                    ? Btn("ConfirmRule", "確定…", () => Prepare(Pending.Confirm), rule.Items.Any(x => x.Enabled)) : null,
                admin && existing && !Dirty && rule.Status == RuleSetStatus.Confirmed
                    ? Btn("RetireRule", "廃止…", () => Prepare(Pending.Retire)) : null,
                admin && existing && !Dirty ? Btn("NewRuleVersion", "新版を作成", () => CreateVersion(rule)) : null),
            rule.Confirmation is { } note ? Label($"確定理由　{note}") : null,
            Pair(Field("RuleCode", "規則コード", rule.Code, x => Edit(r => r with { Code = x }), editable && !existing && !rule.NewVersion),
                 Field("RuleVersion", "版", rule.Version, x => Edit(r => r with { Version = x }), editable && !existing)),
            Field("RuleName", "規則名", rule.Name, x => Edit(r => r with { Name = x }), editable),
            Pair(Field("EffectiveFrom", "適用開始年", rule.FromYear, x => Edit(r => r with { FromYear = x }), editable),
                 Field("EffectiveTo", "適用終了年（任意）", rule.ToYear, x => Edit(r => r with { ToYear = x }), editable)),
            Choice("LeapDayPolicy", "平年の2月29日の扱い", Enum.GetValues<LeapDayPolicy>(), rule.Leap, LeapLabel,
                x => Edit(r => r with { Leap = x }), editable),
            Label("年忌項目", 16, true),
            editable ? Btn("StandardRuleItems", "標準年忌項目を一括挿入（一周忌〜五十回忌）",
                () => Edit(InsertStandardItems), rule.Items.Count == 0) : null,
            VStack(12, rule.Items.Select((row, index) => RuleRow(row, index, editable, Edit).WithKey(row.Id.ToString())).ToArray()),
            editable ? Btn("AddRuleItem", "年忌項目を追加", () => Edit(r => r with
            {
                Items = (RuleItem[])[.. r.Items, new(Guid.NewGuid(), "", "", "", (r.Items.Count + 1).ToString(), true)]
            })) : null,
            editable && !rule.Items.Any(x => x.Enabled) ? Label("規則の確定には有効な年忌項目が必要です。", 12) : null);
    }

    private static RuleDraft InsertStandardItems(RuleDraft rule)
    {
        if (rule.Items.Count != 0) return rule;
        (int Offset, string Label)[] items =
        [
            (1, "一周忌"), (2, "三回忌"), (6, "七回忌"), (12, "十三回忌"), (16, "十七回忌"),
            (22, "二十三回忌"), (26, "二十七回忌"), (32, "三十三回忌"), (36, "三十七回忌"), (49, "五十回忌")
        ];
        return rule with
        {
            Items = items.Select((item, i) => new RuleItem(Guid.NewGuid(), $"Y{item.Offset}", item.Label,
                item.Offset.ToString(), (i + 1).ToString(), true)).ToArray()
        };
    }

    private static Element RuleRow(RuleItem row, int index, bool editable, Action<Func<RuleDraft, RuleDraft>> edit)
    {
        var key = $"RuleItem{row.Id:N}";
        void Edit(Func<RuleItem, RuleItem> change) =>
            edit(r => r with { Items = r.Items.Select(item => item.Id == row.Id ? change(item) : item).ToArray() });
        return VStack(8,
            Toolbar(Label($"項目 {index + 1}", bold: true),
                Check(key + "Enabled", "有効", row.Enabled, x => Edit(i => i with { Enabled = x }), editable),
                editable ? Btn(key + "Remove", "項目を外す", () => edit(r => r with
                {
                    Items = r.Items.Where(i => i.Id != row.Id).ToArray()
                })) : null),
            Pair(Field(key + "Code", "項目コード", row.Code, x => Edit(i => i with { Code = x }), editable),
                 Field(key + "Name", "年忌名", row.Label, x => Edit(i => i with { Label = x }), editable)),
            Pair(Field(key + "Offset", "没年への加算年", row.Offset, x => Edit(i => i with { Offset = x }), editable),
                 Field(key + "Order", "表示順", row.Order, x => Edit(i => i with { Order = x }), editable)));
    }

    private async Task SaveRuleAsync(RuleDraft rule, Pending action, string why, Guid operation, CancellationToken ct)
    {
        if (action is Pending.Confirm or Pending.Retire)
        {
            var status = action == Pending.Confirm ? RuleSetStatus.Confirmed : RuleSetStatus.Retired;
            var request = new SetMemorialRuleStatus(operation, rule.Id, rule.Revision, status, why);
            await Send(Permission.ConfirmMemorialRules, (bus, token) => bus.SendAsync(request, token), ct);
            return;
        }

        var items = rule.Items.Select(row => new MemorialRuleItemSnapshot(row.Id, row.Code, row.Label,
            Integer(row.Offset, "加算年"), Integer(row.Order, "表示順"), row.Enabled)).ToArray();
        var save = new SaveMemorialRule(operation, rule.Id, rule.Revision, rule.Code, Integer(rule.Version, "版"),
            rule.Name, Integer(rule.FromYear, "適用開始年"), rule.ToYear.Length == 0 ? null : Integer(rule.ToYear, "適用終了年"),
            rule.Leap, items, OptionalText(why));
        await Send(Permission.ConfirmMemorialRules, (bus, token) => bus.SendAsync(save, token), ct);
    }

    private static int Integer(string input, string field) => NumericInput.TryParse(input, out var value) ? value :
        throw new UseCaseException("NUMBER_INVALID", $"{field}には整数を入力してください。");
}
