namespace Danka.NET.Application.Memorial;

public static class MemorialText
{
    public const string ListTitle = "年忌対象者一覧";
    public const string DueDateHeader = "年忌の該当日";
    public const string Unresolved = "計算できない記録";

    public static string ReviewReasons(IReadOnlyList<string> reasons) => string.Join("・", reasons.Select(reason => reason switch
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
