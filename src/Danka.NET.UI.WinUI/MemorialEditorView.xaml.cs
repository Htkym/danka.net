using Danka.NET.Application.Memorial;
using Danka.NET.Domain.Memorial;
using Danka.NET.Presentation.Memorial;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Danka.NET.UI.WinUI;

public sealed partial class MemorialEditorView : UserControl
{
    public MemorialEditorView()
    {
        InitializeComponent();
        DataContextChanged += (_, args) => { if (args.NewValue is MemorialEditor) Bindings.Update(); else Bindings.StopTracking(); };
    }

    public MemorialEditor ViewModel => (MemorialEditor)DataContext;
    public static bool IsAvailable(bool busy) => !busy;
    public static bool IsReadOnly(bool editable) => !editable;
    public static double OptionalYear(int? year) => year is { } value ? value : double.NaN;
    public static string RuleSummary(string code, int version, RuleSetStatus status) => $"{code} / 第{version}版 / {StatusText(status)}";
    public static string CandidateName(string secularName, string? dharmaName) => string.IsNullOrWhiteSpace(dharmaName) ? secularName : $"{secularName}（{dharmaName}）";
    public static string Households(IReadOnlyList<RelatedHousehold> households) => households.Count == 0 ? "関連世帯: なし" : $"関連世帯: {string.Join("、", households.Select(household => household.DisplayName))}";
    public static string Reasons(IReadOnlyList<string> reasons) => reasons.Count == 0 ? string.Empty : $"要確認: {string.Join("、", reasons.Select(JapaneseReason))}";
    public static string CandidateDetail(string label, int deathYear, int offset, DateOnly? date, DateResolution resolution) =>
        $"{label} / 没年: {deathYear} / 加算年: {offset} / 理論日: {DateText(date, resolution)}";

    private async void OnRuleSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ViewModel.IsApplyingRules || sender is not ListView list) return;
        try
        {
            if (!await ViewModel.SelectRuleAsync(list.SelectedItem as MemorialRuleDetails))
                list.SelectedItem = ViewModel.SelectedRule;
        }
        catch { list.SelectedItem = ViewModel.SelectedRule; }
    }

    private async void OnRemoveRuleItem(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: MemorialRuleItemEditor item }) return;
        try { await ViewModel.RemoveRuleItemAsync(item); }
        catch { /* The editor keeps the input and exposes a privacy-safe message. */ }
    }

    private void OnInputChanged(object sender, TextChangedEventArgs e) => (DataContext as MemorialEditor)?.RecordActivity();
    private void OnNumberChanged(NumberBox sender, NumberBoxValueChangedEventArgs args) => (DataContext as MemorialEditor)?.RecordActivity();
    private void OnEndYearChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (DataContext is not MemorialEditor editor) return;
        editor.EffectiveToTargetYear = double.IsNaN(args.NewValue) ? null
            : args.NewValue is >= 1 and <= 9999 && Math.Truncate(args.NewValue) == args.NewValue ? (int)args.NewValue : 0;
        editor.RecordActivity();
    }
    private void OnInputSelectionChanged(object sender, SelectionChangedEventArgs e) => (DataContext as MemorialEditor)?.RecordActivity();
    private void OnInputToggled(object sender, RoutedEventArgs e) => (DataContext as MemorialEditor)?.RecordActivity();

    private static string StatusText(RuleSetStatus status) => status switch
    {
        RuleSetStatus.Draft => "下書き",
        RuleSetStatus.Confirmed => "確定済み",
        RuleSetStatus.Retired => "廃止",
        _ => "不明"
    };

    private static string JapaneseReason(string reason) => reason switch
    {
        "DeathYearUnknown" => "没年が不明です",
        "DeathDateNotConfirmed" => "没年月日の確認が必要です",
        "DeathDateInvalid" => "没年月日を確認してください",
        "DeathDateYearOnly" => "没年のみのため具体日が不詳です",
        "DeathDateYearMonthOnly" => "没年月のみのため具体日が不詳です",
        "LeapDayAdjustmentRequired" => "閏日の扱いを確認してください",
        "CalculatedTargetYearOutOfRange" => "算定対象年の範囲外です",
        _ => "確認が必要です"
    };

    private static string DateText(DateOnly? date, DateResolution resolution) => date is { } value ? value.ToString("yyyy年M月d日") : resolution switch
    {
        DateResolution.YearOnly => "不詳（没年のみ）",
        DateResolution.YearMonthOnly => "不詳（没年月のみ）",
        DateResolution.LeapDayNeedsReview => "不詳（閏日の扱いを確認）",
        _ => "不詳"
    };
}
