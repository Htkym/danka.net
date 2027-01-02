using Danka.NET.Application.Export;
using Danka.NET.Application.Ledger;
using Danka.NET.Application.Memorial;
using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Memorial;
using Danka.NET.Domain.Records;

namespace Danka.NET.UI.WinUI;

public static class NamePairText
{
    public static string Format(string name, string? dharmaName) =>
        string.IsNullOrWhiteSpace(dharmaName) ? name : $"{name}　｜　{dharmaName}";

    public static string Format(PersonDetails person) => Format(person.Input.NameRaw,
        person.DharmaNames.SingleOrDefault(name => name.Status == CurrentRecordStatus.Current)?.Input.NameRaw);

    public static string Format(DeceasedInput input) => Format(input.SecularNameRaw, input.DharmaNameRaw);
}

public static class DisplayText
{
    public static string Of(object? value) => value switch
    {
        null => string.Empty,
        KinshipKind.ParentChild => "親子", KinshipKind.Spouse => "配偶者",
        LineageKind.Standard => "通常", LineageKind.Adopted => "養子", LineageKind.FormerSpouse => "前配偶者",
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
        GraveStatus.Unknown => "—", GraveStatus.HasGrave => "あり", GraveStatus.NoGrave => "なし",
        BurialSiteKind.MemorialHall => "位牌堂", BurialSiteKind.Facility => "その他施設",
        BurialSpaceKind.MemorialTabletSlot => "位牌位置",
        MapShapeRole.Structure => "外枠", MapShapeRole.Slot => "区画・位牌位置", MapShapeRole.Annotation => "目印",
        MapShapeStyle.Default => "標準", MapShapeStyle.SiteOutline => "敷地外枠", MapShapeStyle.AreaZone => "区域枠",
        MapShapeStyle.ShelfFrame => "棚・壇枠", MapShapeStyle.Pathway => "通路", MapShapeStyle.Water => "水場",
        MapShapeStyle.Entrance => "入口", MapShapeStyle.Highlight => "強調", MapShapeStyle.Subtle => "淡色",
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
        UserRole.Viewer => "閲覧のみ",
        UserStatus.Active => "有効", UserStatus.Disabled => "無効",
        LookupKind.District => "地区", LookupKind.HouseholdCategory => "世帯区分",
        DharmaNameKind.Unspecified => "未指定", DharmaNameKind.Living => "生前戒名・法名", DharmaNameKind.Jugo => "寿号",
        DharmaNameKind.Gyakushu => "逆修", DharmaNameKind.Posthumous => "没後戒名・法名",
        RuleSetStatus.Draft => "下書き", RuleSetStatus.Confirmed => "確定済み", RuleSetStatus.Retired => "廃止済み",
        LeapDayPolicy.NeedsReview => "要確認", LeapDayPolicy.February28 => "2月28日", LeapDayPolicy.March01 => "3月1日",
        ApprovalStatus.Approved => "承認済み", ApprovalStatus.Revoked => "承認取消",
        MapDocumentStatus.Active => "有効", MapDocumentStatus.Archived => "保管済み",
        MapRevisionStatus.Draft => "下書き", MapRevisionStatus.Published => "公開中", MapRevisionStatus.Superseded => "差替え済み",
        AssetKind.OriginalImage => "元画像", AssetKind.InternalMapImage => "内部用画像",
        AssetKind.VisitorMapImage => "来訪者用画像", AssetKind.TemplateResource => "帳票素材",
        MetadataPolicy.PreservedInternal => "内部用に保持", MetadataPolicy.ReencodedWithoutMetadata => "付加情報を除いて変換",
        CsvImportKind.Household => "世帯", CsvImportKind.Person => "人物", CsvImportKind.Deceased => "過去帳",
        CsvImportKind.BurialSpace => "墓所区画", MemorialCsvKind.Review => "確認一覧", MemorialCsvKind.MailMerge => "宛名差し込み",
        MemorialReview.All => "すべて", MemorialReview.Check => "要確認", MemorialReview.Unresolved => MemorialText.Unresolved,
        MemorialReview.Confirmed => "確認済み", MaintenanceStatus.Running => "実行中", MaintenanceStatus.Succeeded => "成功",
        MaintenanceStatus.Failed => "失敗", MaintenanceStatus.Interrupted => "中断",
        MaintenanceKind.Backup => "バックアップ",
        MaintenanceKind.Restore => "復旧",
        MaintenanceKind.PortableExport => "別のパソコンへの移行用ファイル作成",
        MaintenanceKind.PortableImport => "移行用ファイルからの復旧",
        MaintenanceTrigger.Manual => "手動",
        MaintenanceTrigger.Scheduled => "定期",
        MaintenanceTrigger.Startup => "起動時",
        ActorKind.User => "利用者",
        ActorKind.System => "システム",
        ActorKind.Recovery => "復旧",
        _ => value.ToString() ?? string.Empty
    };

}
