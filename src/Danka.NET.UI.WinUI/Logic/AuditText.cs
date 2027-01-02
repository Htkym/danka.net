using System.Text.Json;
using Danka.NET.Application.Export;
using Danka.NET.Application.Memorial;
using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Memorial;
using Danka.NET.Domain.Records;

namespace Danka.NET.UI.WinUI;

internal static class AuditText
{
    public static string Entity(string name) => name switch
    {
        "AppUser" => "利用者", "DatasetMetadata" => "台帳", "BasicLookup" => "地区・区分",
        "KinshipLink" => "家系図の続柄", "TableExportTemplate" => "表のテンプレート",
        "MemorialTabletRecord" => "位牌", "MapShape" => "図形", "MapFacility" => "施設の目印",
        "Household" => "世帯", "Person" => "人物", "PersonHouseholdLink" => "所属世帯",
        "PersonSearchAlias" => "旧姓・別名", "DeceasedRecord" => "過去帳", "DharmaNameRecord" => "戒名・法名",
        "DeceasedHouseholdLink" => "故人の関連世帯", "DeceasedPersonLink" => "故人の関係者",
        "DayScheduleRule" => "忌日の設定", "MemorialRuleSet" => "年忌の設定", "CsvImportBatch" => "CSV 取込",
        "BurialSite" => "墓地・施設", "LocationNode" => "区画の階層", "BurialSpace" => "区画",
        "BurialRight" => "墓所使用権", "IntermentRecord" => "納骨記録", "AssetDescriptor" => "地図素材",
        "MapDocument" => "区画図", "MapRevision" => "区画図の版", "MapVerificationRecord" => "現地照合",
        "VisitorBackgroundApproval" => "来訪者用背景", "ProtectionSettings" => "バックアップと自動ロックの設定",
        "MaintenanceRun" => "バックアップ", _ => name
    };

    public static string Action(string name) => name switch
    {
        "Create" => "登録", "Update" => "更新", "Delete" => "削除", "Restore" => "削除の取消",
        "CreateWorkspace" => "台帳を作成", "UpgradeSchema" => "台帳を最新バージョンへ更新", "RenameTemple" => "寺院名を変更",
        "ChangeRepresentative" => "代表者を変更", "SaveName" => "戒名・法名を保存", "RemoveName" => "戒名・法名を削除",
        "SupersedeName" => "戒名・法名を改訂", "CreateRelation" => "関連を追加", "UpdateRelation" => "関連を変更",
        "RemoveRelation" => "関連を解除", "Reorder" => "並び順を変更", "Swap" => "入れ替え", "Move" => "移動", "Remove" => "取り外し",
        "ChangeUsage" => "使用状況を変更", "RecordBaseline" or "Baseline" => "初期登録",
        "RecordCorrection" or "Correction" => "記載訂正", "VoidForCorrection" => "訂正に伴う無効化",
        "Void" => "無効化", "Succession" => "名義承継", "Relinquished" => "返還", "EndRight" => "使用権を終了",
        "Split" => "分骨", "Reburial" => "改葬", "EndInterment" => "納骨を終了",
        "CreateDraft" => "下書きを作成", "UpdateDraft" => "下書きを更新", "Confirm" => "確定", "Retire" => "廃止",
        "Verify" => "現地照合", "Approve" => "承認", "Revoke" => "承認を取消", "Publish" => "公開",
        "SetPublishedRevision" => "公開版を設定", "Supersede" => "公開版を差し替え",
        "CreateMapImage" => "背景画像を作成", "ImportOriginal" => "元画像を取込",
        "ExportMemorialCsv" => "年忌 CSV を出力", "ExportPdf" => "PDF を出力", "CsvImport" => "CSV から登録",
        "ApproveCsvImport" => "CSV 取込を承認", "UndoCsvImport" => "CSV 取込を取消",
        "Unlock" => "ログイン制限を解除", "ChangeOwnPassword" => "本人がパスワードを変更",
        "AutomaticSignIn" => "自動ログイン", "AuthenticationFailed" => "認証失敗", "CredentialsVerified" => "認証成功",
        "Configure" => "設定変更", "RestoreBackup" => "バックアップから復旧", "ImportPortable" => "移行用ファイルから復旧",
        "Maintenance.Start" => "処理開始", "Maintenance.Complete" => "処理完了", "Maintenance.Failed" => "処理失敗",
        "Maintenance.Interrupted" => "処理中断", "Maintenance.Retention" => "古い控えの整理", _ => name
    };

    public static string ScalarField(string action) => action switch
    {
        "EndRight" or "EndInterment" or "Void" or "VoidForCorrection" or "Revoke" or "Supersede" or "Retire" or "Confirm" => "Status",
        "ChangeUsage" => "UsageStatus", "RenameTemple" => "TempleNameRaw", "Delete" or "Restore" => "IsDeleted",
        "UpgradeSchema" => "DatabaseSchemaVersion", _ => ""
    };

    public static string Value(string entity, string field, JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Null or JsonValueKind.Undefined: return "—";
            case JsonValueKind.True: return "はい";
            case JsonValueKind.False: return "いいえ";
            case JsonValueKind.Array: return $"{value.GetArrayLength():N0}件（原文に詳細）";
        }
        var text = value.ToString();
        string Show<T>() where T : struct, Enum =>
            Enum.TryParse<T>(text, out var item) && Enum.IsDefined(item) ? DisplayText.Of(item) : text;
        return field switch
        {
            "EntryKind" => Show<EntryKind>(), "IntermentKind" => Show<IntermentKind>(), "Role" when entity == "AppUser" => Show<UserRole>(),
            "Role" => Show<MapShapeRole>(), "StylePreset" => Show<MapShapeStyle>(), "GraveStatus" => Show<GraveStatus>(),
            "ErrorCode" => DankaUI.FriendlyMaintenanceError(text),
            "SourceCalendar" => Show<CalendarKind>(), "Precision" => Show<DatePrecision>(), "GregorianBasis" => Show<GregorianBasis>(),
            "VerificationStatus" or "CheckStatus" or "Result" => Show<VerificationStatus>(),
            "UsageStatus" => Show<UsageStatus>(), "RestrictionStatus" => Show<RestrictionStatus>(),
            "LeapDayPolicy" => Show<LeapDayPolicy>(), "TriggerKind" => Show<MaintenanceTrigger>(),
            "MetadataPolicy" => Show<MetadataPolicy>(), "kind" => Show<MemorialCsvKind>(), "status" => Show<MemorialReview>(),
            "LineageKind" => Show<LineageKind>(),
            "Kind" => entity switch
            {
                "DharmaNameRecord" => Show<DharmaNameKind>(), "BurialSite" => Show<BurialSiteKind>(),
                "BurialSpace" => Show<BurialSpaceKind>(), "LocationNode" => Show<LocationKind>(),
                "BasicLookup" => Show<LookupKind>(), "PersonSearchAlias" => Show<AliasKind>(),
                "AssetDescriptor" => Show<AssetKind>(), "MaintenanceRun" => Show<MaintenanceKind>(),
                "KinshipLink" => Show<KinshipKind>(), "CsvImportBatch" => Show<CsvImportKind>(), _ => text
            },
            "Status" => entity switch
            {
                "AppUser" => Show<UserStatus>(), "BurialRight" or "IntermentRecord" or "DharmaNameRecord" => Show<CurrentRecordStatus>(),
                "MemorialRuleSet" => Show<RuleSetStatus>(), "MapRevision" => Show<MapRevisionStatus>(),
                "MapDocument" => Show<MapDocumentStatus>(), "VisitorBackgroundApproval" => Show<ApprovalStatus>(),
                "MaintenanceRun" => Show<MaintenanceStatus>(), _ => text
            },
            "TemplateId" => text switch
            {
                "table-export" => "表作成", "visitor-guide" => "来訪者用案内図", "internal-map" => "内部用区画図", "memorial-list" => MemorialText.ListTitle,
                "death-register" => "過去帳（横書き）", "death-register-vertical" => "過去帳（縦書き）",
                "address-label" => "宛名はがき", "day-schedule" => "忌日表", "family-tree" => "家系図", _ => text
            },
            _ => text
        };
    }

    public static string Field(string name) => name switch
    {
        "" => "記録",
        "DisplayNameRaw" or "DisplayName" => "表示名", "NameRaw" or "Name" => "氏名・名称", "ReadingRaw" => "読み",
        "MaintenanceFeeYen" => "維持費", "GraveStatus" => "墓の有無", "BuddhaCountOverride" => "仏数",
        "LinkedDeceasedCount" => "過去帳の故人数", "RepresentativeReading" => "代表者よみ",
        "InscriptionRaw" => "位牌の表書き", "LocationNodeId" => "場所", "IsLocked" => "固定", "StylePreset" => "図形の色と種類",
        "DescriptionRaw" => "説明", "BuiltInKey" => "組み込み表の種類", "DefinitionJson" => "表の設定",
        "AnniversaryNumbers" => "回忌数", "SecularNameRaw" => "俗名", "SecularReadingRaw" => "俗名の読み", "DharmaNameRaw" => "戒名・法名",
        "DharmaReadingRaw" => "戒名・法名の読み", "HouseholdCode" => "世帯番号", "AddressRaw" => "住所",
        "PhoneRaw" => "電話番号", "PostalCodeRaw" => "郵便番号", "DistrictId" => "地区", "CategoryId" => "区分",
        "FirstPersonId" => "親・配偶者", "SecondPersonId" => "子・配偶者",
        "LineageKind" => "縁組・婚姻区分", "RelationLabelRaw" => "続柄の表記",
        "RepresentativePersonId" => "代表者", "PersonId" => "人物", "HouseholdId" => "世帯", "RelationshipRaw" => "続柄",
        "BirthDate" => "生年月日", "DeathDate" => "没年月日", "RawText" => "原記載", "GregorianYear" => "西暦年",
        "Month" => "月", "Day" => "日", "Precision" => "精度", "VerificationStatus" => "確認状態", "SourceCalendar" => "暦",
        "BasisNoteRaw" => "照合根拠", "GregorianBasis" => "換算方法", "VerifiedAtUtc" => "確認日時", "VerifiedByUserId" => "確認者",
        "RecordedAgeLabel" => "年齢の表記", "RecordedAgeText" => "記載年齢", "NoteRaw" => "備考",
        "Id" => "識別子", "CreatedAtUtc" => "登録日時", "UpdatedAtUtc" => "更新日時", "SecurityVersion" => "認証の版",
        "FailedAttemptCount" => "認証失敗回数", "passwordChanged" => "パスワード変更", "IsDemo" => "試用台帳",
        "DeletedAtUtc" => "削除日時", "DeletedByUserId" => "削除者", "DeleteReason" => "削除メモ",
        "Status" => "状態", "EntryKind" => "記録の種別", "IntermentKind" => "納骨の種別",
        "PredecessorId" => "前の記録", "successorId" => "次の記録", "EndedOn" => "終了日",
        "HolderPersonId" => "使用者", "ContactPersonId" => "連絡先の人物", "ContactNoteRaw" => "連絡先の備考",
        "CorrectsRecordId" or "CorrectionOfId" => "訂正元の記録", "CorrectionReason" => "訂正メモ", "replacementId" => "訂正後の記録",
        "GrantedOn" => "授与日", "ChangeReasonRaw" => "変更メモ", "personId" => "人物",
        "DeceasedRecordId" => "過去帳の記録", "RelatedPersonId" => "関係者", "RoleLabelRaw" => "役割の表記",
        "TextRaw" => "別名", "SearchKey" => "検索用表記", "IdentityKey" => "照合用表記", "PhoneKey" => "検索用電話番号",
        "NumberingScopeNodeId" => "採番する階層", "ParentId" => "上位の階層", "CheckStatus" => "照合状態",
        "CheckReasonRaw" => "照合根拠", "CheckedByUserId" => "照合者", "CheckedAtUtc" => "照合日時",
        "RestrictionNoteRaw" => "制限の備考", "ReasonRaw" => "メモ", "spaceId" => "区画", "ShapeId" => "図形",
        "ContentDigest" => "内容の照合値", "PlacementDigest" => "配置の照合値", "InternalNameRaw" => "内部用の名称",
        "PublishedRevisionId" => "公開版", "BaseRevisionId" => "元の版", "PublicationNoteRaw" => "公開時の備考",
        "CanvasWidth" => "図面の幅", "CanvasHeight" => "図面の高さ", "Shapes" => "図形", "Markers" => "施設記号",
        "InternalBackground" => "内部用背景", "VisitorBackground" => "来訪者用背景", "VisitorBackgroundApprovalId" => "背景の承認",
        "Scale" => "縮尺", "OffsetX" => "横の移動量", "OffsetY" => "縦の移動量", "AssetId" => "素材",
        "shapeDelta" => "変更した図形のみ", "issues" => "公開時の確認事項", "Result" => "照合結果",
        "OriginalFileNameRaw" => "元のファイル名", "MediaType" => "ファイル形式", "MetadataPolicy" => "付加情報の扱い",
        "WidthPx" => "幅（画素）", "HeightPx" => "高さ（画素）", "PlaintextLength" => "元の容量", "StoredLength" => "保存容量",
        "PlaintextSha256" => "元の照合値", "CiphertextSha256" => "暗号化後の照合値", "DerivativeOfAssetId" => "元の素材",
        "StorageObjectId" => "保存名", "CryptoProfileId" => "暗号方式", "KeyId" => "鍵の識別子",
        "RuleSetCode" => "年忌の設定の番号", "RuleSetId" => "年忌の設定", "Items" => "年忌項目",
        "EffectiveFromTargetYear" => "適用開始年", "EffectiveToTargetYear" => "適用終了年", "LeapDayPolicy" => "うるう日の扱い",
        "ConfirmedByUserId" => "確定者", "ConfirmationNoteRaw" => "確定根拠", "TargetYear" => "対象年",
        "kind" => "出力の種類", "status" => "確認状態", "searched" => "検索条件あり", "result" => "出力結果",
        "TemplateId" => "帳票", "CandidateRows" => "年忌の対象件数", "UnresolvedRows" => "計算できない記録の件数",
        "BytesWritten" => "出力バイト数", "InputContentSequence" or "sequence" or "SnapshotContentSequence" or "SnapshotSequence" => "台帳の連番",
        "RowCount" => "行数", "RecordCount" => "登録件数", "EncodingName" => "文字コード", "Digest" => "照合値",
        "ImportBatchId" => "取込単位", "TriggerKind" => "実行契機", "ErrorCode" => "メッセージ",
        "DatabaseSchemaVersion" => "保存形式の版", "previousGenerationId" => "更新前のデータ", "ArchiveId" => "控えの識別子",
        "maintenanceRunId" => "バックアップの記録", "administratorId" => "管理者", "authenticationReset" => "認証情報の再設定",
        "LoginName" => "ログインID", "Role" => "役割", "LockoutUntilUtc" => "ログイン制限の解除日時",
        "Revision" => "更新番号", "CodeRaw" or "Code" => "番号", "LabelRaw" => "名称", "SortOrder" => "表示順",
        "UsageStatus" => "使用状況", "RestrictionStatus" => "制限", "Kind" => "種別", "IsActive" => "有効",
        "IsDeleted" => "削除済み", "IsEnabled" => "使用する", "BurialSpaceId" => "区画", "BurialSiteId" => "施設",
        "IntermentDate" => "納骨日", "KnownSince" => "使用開始日", "TempleNameRaw" => "寺院名",
        "IncludeDeathDay" => "命日を算入", "ObonMonth" => "初盆の月", "ObonDay" => "初盆の日",
        "ObonAfterFortyNine" => "四十九日後の初盆", "Policy" => "忌日の設定", "Version" => "版",
        "ConfirmedAtUtc" => "確定日時", "Confirmation" => "確認根拠",
        "AutoLockMinutes" => "自動ロックまでの分数", "RetainedBackupCount" => "残しておく回数",
        "BackupIntervalMinutes" => "バックアップ間隔（分）", "BackupDirectory" => "バックアップ先", _ => name
    };
}
