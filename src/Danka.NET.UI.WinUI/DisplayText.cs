using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Records;

namespace Danka.NET.UI.WinUI;

public static class DisplayText
{
    public static string Of(object? value) => value switch
    {
        null => string.Empty,
        AliasKind.FormerSurname => "旧姓",
        AliasKind.SearchAlias => "検索用の別名",
        CalendarKind.Gregorian => "西暦",
        CalendarKind.JapaneseEra => "和暦",
        CalendarKind.Lunisolar => "旧暦",
        CalendarKind.Other => "その他の暦",
        CalendarKind.Unknown => "不明",
        DatePrecision.Unknown => "不明",
        DatePrecision.Year => "年まで",
        DatePrecision.YearMonth => "年月まで",
        DatePrecision.FullDate => "年月日まで",
        GregorianBasis.None => "根拠なし",
        GregorianBasis.ExplicitGregorian => "原資料が西暦",
        GregorianBasis.HumanConfirmedConversion => "換算を人が確認",
        VerificationStatus.Unverified => "未確認",
        VerificationStatus.Confirmed => "確認済み",
        VerificationStatus.NeedsReview => "要確認",
        BurialSiteKind.Cemetery => "墓地",
        BurialSiteKind.Columbarium => "納骨堂",
        BurialSiteKind.Combined => "墓地・納骨堂",
        BurialSpaceKind.GravePlot => "墓所区画",
        BurialSpaceKind.ColumbariumSlot => "納骨壇",
        BurialSpaceKind.CollectiveSpace => "合葬区画",
        LocationKind.Root => "最上位",
        LocationKind.Area => "区域",
        LocationKind.Building => "建物",
        LocationKind.Floor => "階",
        LocationKind.Room => "部屋",
        LocationKind.Shelf => "棚",
        LocationKind.Tier => "段",
        UsageStatus.Unknown => "不明",
        UsageStatus.Vacant => "空き",
        UsageStatus.InUse => "使用中",
        UsageStatus.UnderMaintenance => "整備中",
        EntryKind.Baseline => "初期登録",
        EntryKind.Succession => "承継",
        EntryKind.Relinquished => "返還",
        EntryKind.Correction => "記載訂正",
        EntryKind.Split => "分骨",
        EntryKind.Reburial => "改葬",
        IntermentKind.Main => "本骨",
        IntermentKind.Split => "分骨",
        IntermentKind.Collective => "合祀",
        RestrictionStatus.None => "制限なし",
        RestrictionStatus.Restricted => "制限あり",
        RestrictionStatus.Unknown => "不明",
        CurrentRecordStatus.Current => "現在",
        CurrentRecordStatus.Voided => "無効",
        CurrentRecordStatus.Historical => "過去の記録",
        UserRole.Administrator => "管理者",
        UserRole.Editor => "入力担当",
        UserRole.Viewer => "閲覧者",
        ActorKind.User => "利用者",
        ActorKind.System => "システム",
        ActorKind.Recovery => "復旧",
        _ => value.ToString() ?? string.Empty
    };

}
