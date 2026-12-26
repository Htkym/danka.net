using Danka.NET.Application.Common;
using Danka.NET.Application.Export;
using Danka.NET.Application.Ledger;
using Danka.NET.Application.Memorial;
using Danka.NET.Domain.Memorial;
using Danka.NET.Domain.Text;

namespace Danka.NET.UI.WinUI;

internal sealed partial class MemorialWorkspace
{
    private enum Review { All, Check, Unresolved }
    private sealed record CandidateRow(Guid Id, Guid? Item, string Name, string? Dharma, string Families, string Label,
        string Due, string Calculation, string Reasons)
    {
        public string Key => $"{Id:N}-{Item:N}";
        public Review State => Item is null ? Review.Unresolved : Reasons.Length == 0 ? Review.All : Review.Check;
    }

    private Guid selectedRuleId;
    private string year = DateTime.Today.Year.ToString();
    private string candidateSearch = "";
    private Review filter;
    private MemorialCandidateBatch? batch;
    private IReadOnlyList<CandidateRow> candidates = [], visible = [];

    private Element Candidates()
    {
        var confirmed = rules.Where(rule => rule.Snapshot.Status == RuleSetStatus.Confirmed).ToDictionary(r => r.Id);
        if (confirmed.Count == 0)
            return Empty("算定に使える確定済みの規則がありません。",
                Btn("OpenRuleVersions", "年忌規則を開く", () => SelectSection(Section.Rules)));
        var conditions = Toolbar(
            Choice<Guid>("CandidateRule", "確定規則版", (Guid[])[Guid.Empty, .. confirmed.Keys], selectedRuleId,
                id => id == Guid.Empty ? "版を選択" : $"{confirmed[id].NameRaw}　第{confirmed[id].Snapshot.Version}版（{confirmed[id].RuleSetCode}）",
                id => { selectedRuleId = id; ClearResults(); Changed(); }, !Dirty).Width(232),
            Field("CandidateYear", "対象年", year, x => { year = x; ClearResults(); Changed(); }, !Dirty).Width(100),
            Btn("CalculateCandidates", "候補を算定", () => Run(CalculateAsync), !Dirty && selectedRuleId != Guid.Empty, primary: true),
            Allowed(Permission.ExportMemorialCsv) ? Btn("ExportMemorialCsv", "全件をCSVに保存", () => Run(ExportAsync),
                !Dirty && batch is not null && MatchesBatch(batch)) : null);
        if (batch is null)
            return ListArea(conditions, Empty("確定規則版と対象年を指定して候補を算定してください。"));

        var summary = $"第{batch.RuleVersion}版　連番 {batch.InputContentSequence}　候補 {batch.Candidates.Count}件　算定不能 {batch.UnresolvedRecords.Count}件";
        var toolbar = VStack(8, conditions, Toolbar(
            Search("CandidateSearch", candidateSearch, x => { candidateSearch = x; FilterCandidates(); }, "俗名・法名・世帯・年忌"),
            Switcher("CandidateFilter", ["すべて", "要確認", "算定不能"], (int)filter, i => { filter = (Review)i; FilterCandidates(); }),
            Label(summary, 12)));
        if (visible.Count == 0) return ListArea(toolbar, Empty(candidates.Count == 0 ? "指定年の候補はありません。" : "条件に合う行がありません。"));
        return ListArea(toolbar, Table("MemorialCandidatesGrid", visible, row => row.Key, Inspect,
            ("確認", 112, row => CandidateBadge(row)),
            ("俗名", 140, row => row.Name),
            ("法名", 144, row => row.Dharma),
            ("年忌", 112, row => row.Label),
            ("理論日", 120, row => row.Due),
            ("算定根拠", 176, row => row.Calculation),
            ("要確認事項", 280, row => row.Reasons),
            ("関連世帯", 196, row => row.Families)));
    }

    private void FilterCandidates()
    {
        var key = SearchText.Normalize(candidateSearch);
        visible = candidates.Where(row => (filter == Review.All || row.State == filter)
            && (key.Length == 0 || SearchText.Normalize($"{row.Name}\n{row.Dharma}\n{row.Families}\n{row.Label}").Contains(key))).ToArray();
        Changed();
    }

    private Element CandidateBadge(CandidateRow row)
    {
        var text = row.State switch { Review.Unresolved => "算定不能", Review.Check => "要確認", _ => "候補" };
        return Button(Badge(text, row.State != Review.All), () => Inspect(row)).SubtleButton()
            .AutomationId("CandidateStatus" + row.Key).AutomationName($"{text}　{row.Name}の過去帳を開く")
            .ToolTip(row.Reasons.Length > 0 ? row.Reasons : "過去帳を開く");
    }

    private void Inspect(CandidateRow row)
    {
        if (current?.Id != row.Id) Navigate(ct => OpenDeceasedAsync(row.Id, ct));
    }

    private void ClearResults()
    {
        batch = null;
        candidates = visible = [];
        candidateSearch = "";
        filter = Review.All;
    }

    private bool MatchesBatch(MemorialCandidateBatch result) =>
        result.RuleSetId == selectedRuleId && int.TryParse(year, out var value) && result.TargetYear == value
        && rules.Any(rule => rule.Id == result.RuleSetId && rule.Snapshot.Version == result.RuleVersion && rule.Snapshot.Status == RuleSetStatus.Confirmed);

    private async Task CalculateAsync(CancellationToken ct)
    {
        var rule = rules.FirstOrDefault(r => r.Id == selectedRuleId && r.Snapshot.Status == RuleSetStatus.Confirmed)
            ?? throw new UseCaseException("RULE_REQUIRED", "確定済みの年忌規則を選択してください。");
        var target = Integer(year, "対象年");
        if (target < rule.Snapshot.EffectiveFromTargetYear || target > (rule.Snapshot.EffectiveToTargetYear ?? 9999))
            throw new UseCaseException("YEAR_OUT_OF_RANGE", "規則の適用期間内の対象年を入力してください。");

        ClearResults();
        var request = new CalculateMemorialCandidates(target, rule.Id);
        var result = await Send(Permission.Read, (bus, token) => bus.SendAsync(request, token), ct);
        var rows = result.Candidates.Select(c => new CandidateRow(c.DeceasedRecordId, c.RuleItemId, c.SecularName, c.DharmaName,
            string.Join("・", c.Households.Select(h => h.DisplayName)), c.MemorialLabel, c.TheoreticalDate?.ToString("yyyy/MM/dd") ?? "未定",
            $"{c.DeathYear}年 ＋ {c.YearOffset}年", ReviewReasons(c.ReviewReasons))).ToList();
        if (result.UnresolvedRecords.Count != 0)
        {
            var known = (trash || search.Length > 0 ? await ReadDeceasedAsync("", false, ct) : records).ToDictionary(d => d.Id);
            foreach (var unresolved in result.UnresolvedRecords)
            {
                var details = known.GetValueOrDefault(unresolved.DeceasedRecordId);
                rows.Add(new CandidateRow(unresolved.DeceasedRecordId, null, details?.SecularNameRaw ?? "名称不明", details?.DharmaNameRaw,
                    "", "", "未定", details?.DeathDateRaw ?? "", ReviewReasons(unresolved.Reasons)));
            }
        }

        if (section != Section.Candidates || !MatchesBatch(result)) return;
        candidates = visible = rows;
        batch = result;
    }

    private async Task ExportAsync(CancellationToken ct)
    {
        var result = batch;
        if (result is null || !MatchesBatch(result)) throw Recalculate();
        var confirmed = await Runtime.Interaction.ConfirmAsync("個人情報を含むCSVを保存",
            $"絞り込みにかかわらず、候補{result.Candidates.Count}件と算定不能{result.UnresolvedRecords.Count}件の氏名・法名・世帯を暗号化せずに書き出します。保存先を確認してください。", ct);
        EnsureActive(ct);
        if (!confirmed) return;
        var path = await Runtime.Files.ChooseOutputPathAsync($"年忌候補-{result.TargetYear}", ".csv", ct);
        EnsureActive(ct);
        if (path is null) return;
        if (!ReferenceEquals(batch, result) || !MatchesBatch(result) || Dirty) throw Recalculate();
        var request = new ExportMemorialCsv(result.RuleSetId, result.TargetYear, result.InputContentSequence, path, true);
        var saved = await Send(Permission.ExportMemorialCsv, (bus, token) => bus.SendAsync(request, token), ct);
        Status = $"候補{saved.CandidateRows}件と算定不能{saved.UnresolvedRows}件をCSVに保存しました。";
        await Runtime.Files.OfferOutputActionsAsync(path, ct);

        static UseCaseException Recalculate() => new("MEMORIAL_CALCULATION_REQUIRED", "現在の条件でもう一度算定してください。");
    }

    private static string ReviewReasons(IReadOnlyList<string> reasons) => string.Join("・", reasons.Select(reason => reason switch
    {
        "DeathYearUnknown" => "没年不明",
        "DeathDateNotConfirmed" => "没年月日が未確認",
        "DeathDateInvalid" => "没年月日が無効",
        "DeathDateYearOnly" => "月日不明",
        "DeathDateYearMonthOnly" => "日不明",
        "LeapDayAdjustmentRequired" => "閏日の扱いを確認",
        "CalculatedTargetYearOutOfRange" => "対象年の範囲外",
        _ => "要確認"
    }));
}
