# Danka.NET 受入ケースの追跡

旧版の正本は `concept/v0.1/DankaNET_v0.1_Test_Spec.md` の84ケースです。各ケースは資料の全期待結果を満たした時だけ完了にする。部分的な単体成功は総合成功にしない。実見本・別PC・利用者確認は自動fixtureと別に記録する。

現行の画面、検証コマンド、開発側の確認範囲は [Reactor 統合仕様](REACTOR-INTEGRATION.md) を参照してください。下記の日付付き試験は各時点の記録です。

主要画面の利用者による通し操作には[V0.3-OPERATION-CHECK.md](V0.3-OPERATION-CHECK.md)を使う。手順書の結果欄は未記入で、利用者受入済みとは扱わない。

## v0.2〜v0.3 で追加・変更した検査

[2026年12月27日の検証記録](verification/2026-12-27.md)に、旧版からの移行、実機での通し操作、帳票、状態モデルと更新時の確認結果をまとめました。

下表は変更した振る舞いと検査の対応です。自動試験は実機・見本の確認を兼ねません。自動試験の追加分のうち、`Acceptance` 属性があるものは識別子を併記しました。

| 項目 | 自動検査と確認点 | 実機・担当者が確認すること |
|---|---|---|
| 保存形式と復旧 | `WorkspaceUpgradeTests`、`WorkspaceRestoreTests`、`PortableTableCodecTests` で旧形式からの更新、破損時の中止、原記載、地図の版と旧世代の扱いを確認 | 更新前の控えを別の場所へ復旧し、双方の件数と記載を確認 |
| 並行読取・性能 | [WorkspaceLifetime](../tests/properties/WorkspaceLifetime.spock)、`WorkspaceExecutorTests`、`LocalWorkspaceManagerTests`、[暗号化台帳の交互比較](PERFORMANCE.md) | 長文の確定、500行のスクロールと1,000図形の操作 |
| 名簿と日付 | `HouseholdServiceTests`、`DateInputTests`、`PostalDirectoryTests`、`ImeReadingTests`、`LivingNameTests` で一括登録、異体字、住所と旧暦の精度、生前法名を確認 | `Ctrl+K`、読み、授与簿、実際の字形と照合 |
| T-AUTH-09 | `AdminSecurityServiceTests` で本人のパスワード変更、セッションの維持と古い権限の失効を確認 | 入力担当・閲覧者がそれぞれ変更し、新しいパスワードで再ログイン |
| T-AUTH-10 | 同テストで失敗回数、ロックアウトと管理者の解除を確認。自動ロック予告の境界と監査の期間・操作者も検査 | 端末の時刻、ロック予告、解除した利用者、変更前後と回復コードの照合 |
| 取込と持出し | `CsvImportTests`、`MemorialAddressTests` で全行検査、再送、ロールバック、取消と差し込み対象を確認 | 移行元の列・文字コード・外字、絞り込み結果、保存先、出力監査 |
| 使用権・納骨 | [BurialLifecycle](../tests/properties/BurialLifecycle.spock)、`BurialServiceTests`、`DeathRegistrationTests` で承継・返還、分骨・移動と誤記訂正を区別 | 逝去、納骨、代表者変更、移動前後の記録を相互に確認 |
| 区画図 | `MapServiceTests`、`MapGeometryTests`、`VisitorGuideServiceTests` で回転・多角形、施設、公開条件を確認 | PDF 下絵、300区画の登録、格子配置、範囲選択、一括照合、全体図と拡大図 |
| T-MEM-10 | `DayScheduleTests` と `ReportPdfServiceTests` で当日・翌日起算、初盆、規則と故人の変更、1ページの忌日表を確認 | 寺院が確認した起算日と月日、遺族控えの印字 |
| 帳票と配布 | `ReportPdfServiceTests` と `GuidePdfRendererTests` などで用紙、文字、対象、失効時の出力中止を検査 | 寺院の紙見本、宛名と敬称、印刷、内部用資料の扱い、旧版からの更新と版数 |

## v0.1 の受入記録

2026-09-19のユーザー変更: 別PCの実機試験は不要。元環境のDPAPIに依存しない隔離環境へのexport/importと、件数・原文・関連・全地図版・素材・監査の一致を確認する。T-P0-04/T-SAFE/T-UATの別PC条件はこの試験へ置き換える。寺院見本担当は未定。PDFはMIT/Apache 2.0/自作に限定する。

部分証拠: Domain15b7153の21試験と、artifacts/fleet-mvp/sqlite-probe-final-2.txtの暗号化DB基礎3試験が成功。T-P0-04/T-ARC-02/T-SAFE-01/04などの一部を検証しているが、統合条件は未達のため行全体を完了扱いにしない。

2026-09-23の追加証拠は、管理者画面と自動ロック、世帯関連一覧、区画検索から公開図とその逆移動、地図の照合分類に限る。対象試験とビルドの成功を記録し、84ケースの総合判定、寺院見本、利用者受入へ読み替えない。nativeでは架空保存先でログインし、管理画面と空の地図画面の起動まで確認した。性能条件は別に確認する。

| ケース | 指定の検証方法 | 実装/自動検証 | 実機/見本/受入 | 証拠 |
|---|---|---|---|---|
| T-P0-01 | 文書照合 | 未実施 | 未実施 | 未登録 |
| T-P0-02 | 業務確認 | 未実施 | 未実施 | 未登録 |
| T-P0-03 | Windows試作＋目視 | 未実施 | 未実施 | 未登録 |
| T-P0-04 | Windows試作＋復旧 | 部分検証済み・統合待ち | 未実施 | testsのAcceptance属性、MVP-PLANの実行記録 |
| T-P0-05 | 着手判断 | 未実施 | 未実施 | 未登録 |
| T-ARC-01 | 構造＋ビルド | 未実施 | 未実施 | 未登録 |
| T-ARC-02 | DB統合 | 部分検証済み・統合待ち | 未実施 | testsのAcceptance属性、MVP-PLANの実行記録 |
| T-ARC-03 | DB統合＋障害注入 | 部分検証済み・統合待ち | 未実施 | testsのAcceptance属性、MVP-PLANの実行記録 |
| T-ARC-04 | UI＋DB統合 | 部分検証済み・統合待ち | 未実施 | testsのAcceptance属性、MVP-PLANの実行記録 |
| T-AUTH-01 | Application＋UI | 部分検証済み・統合待ち | 未実施 | testsのAcceptance属性、MVP-PLANの実行記録 |
| T-AUTH-02 | Application＋UI | 部分検証済み・統合待ち | 未実施 | testsのAcceptance属性、MVP-PLANの実行記録 |
| T-AUTH-03 | 認証統合 | 最後の有効管理者の停止防止、利用者登録・再送、自己パスワード変更後の再ログインを限定検証。誤認証・秘密漏えいを含む全条件は未判定 | native管理画面は未実施 | docs/verification/admin-autolock-20260923、当時の管理者権限と画面状態のテスト |
| T-AUTH-04 | UI手動 | 保存済み自動ロック時間の反映、仮想時刻による期限、同一利用者の管理入力保持を限定検証 | 自動／手動ロック後の画面操作は未実施 | docs/verification/admin-autolock-20260923、当時のセッションと画面状態のテスト |
| T-AUTH-05 | UI＋Application | 管理画面の別利用者切替で破棄確認と非秘密入力の隔離を限定検証 | native切替と他画面を含む全入力の確認は未実施 | docs/verification/admin-autolock-20260923、当時の画面状態のテスト |
| T-AUTH-06 | Application＋出力統合 | 部分検証済み・統合待ち | 未実施 | testsのAcceptance属性、MVP-PLANの実行記録 |
| T-AUTH-07 | 保護構成確認 | 未実施 | 未実施 | 未登録 |
| T-AUTH-08 | 自動保存統合 | System実行、閲覧者権限分離、保存済み連番を限定検証。未保存入力の全画面確認は未実施 | 架空保存先でログイン前/lock中の自動保存を確認 | docs/verification/maintenance-20260922 |
| T-LED-01 | Domain＋DB＋UI | 世帯・人物の保存と関連一覧から人物を直接開く操作を限定検証。登録から全関連再読込までの総合判定は未実施 | 世帯作成・保存のnative操作は確認済み。新しい関連一覧は未操作 | docs/verification/mvp-ledger-ui-20260920、docs/verification/household-cross-20260923 |
| T-LED-02 | 検索統合 | 部分検証済み・統合待ち | 未実施 | testsのAcceptance属性、MVP-PLANの実行記録 |
| T-LED-03 | 文字往復＋目視 | 部分検証済み・統合待ち | 未実施 | testsのAcceptance属性、MVP-PLANの実行記録 |
| T-LED-04 | Domain＋DB | 部分検証済み・画面統合待ち | 未実施 | docs/verification/mvp-ledger-ui-20260920、対応サービス試験 |
| T-LED-05 | DB＋UI | 人物・故人の関連保存と、世帯から故人の直接関係を使う移動を限定検証。複数世帯・個別関係者の全条件は未判定 | 新しい世帯関連画面のnative操作は未実施 | docs/verification/mvp-ledger-ui-20260920、docs/verification/household-cross-20260923 |
| T-LED-06 | Domain＋DB | 部分検証済み・統合待ち | 未実施 | testsのAcceptance属性、MVP-PLANの実行記録 |
| T-LED-07 | Domain | 部分検証済み・統合待ち | 未実施 | testsのAcceptance属性、MVP-PLANの実行記録 |
| T-LED-08 | Domain＋UI | 部分検証済み・統合待ち | 未実施 | testsのAcceptance属性、MVP-PLANの実行記録 |
| T-LED-09 | Domain＋UI | 部分検証済み・統合待ち | 未実施 | testsのAcceptance属性、MVP-PLANの実行記録 |
| T-LED-10 | Application＋DB | 部分検証済み・統合待ち | 未実施 | testsのAcceptance属性、MVP-PLANの実行記録 |
| T-MEM-01 | Domain＋Application | 部分検証済み・統合待ち | 未実施 | testsのAcceptance属性、MVP-PLANの実行記録 |
| T-MEM-02 | Domain | 部分検証済み・統合待ち | 未実施 | testsのAcceptance属性、MVP-PLANの実行記録 |
| T-MEM-03 | Domain＋Query | 部分検証済み・統合待ち | 未実施 | testsのAcceptance属性、MVP-PLANの実行記録 |
| T-MEM-04 | Domain＋UI | 部分検証済み・統合待ち | 未実施 | testsのAcceptance属性、MVP-PLANの実行記録 |
| T-MEM-05 | Domain＋UI | 部分検証済み・統合待ち | 未実施 | testsのAcceptance属性、MVP-PLANの実行記録 |
| T-MEM-06 | Domainパラメーター | 部分検証済み・統合待ち | 未実施 | testsのAcceptance属性、MVP-PLANの実行記録 |
| T-MEM-07 | Domain＋DB | 部分検証済み・統合待ち | 未実施 | testsのAcceptance属性、MVP-PLANの実行記録 |
| T-MEM-08 | Application＋出力 | 部分検証済み・統合待ち | 未実施 | testsのAcceptance属性、MVP-PLANの実行記録 |
| T-MEM-09 | CSV統合＋手動 | 未実施 | 未実施 | 未登録 |
| T-BUR-01 | DB＋UI | 部分検証済み・統合待ち | 未実施 | testsのAcceptance属性、MVP-PLANの実行記録 |
| T-BUR-02 | Domain＋DB＋UI | 部分検証済み・画面統合待ち | 未実施 | docs/verification/mvp-ledger-ui-20260920、対応サービス試験 |
| T-BUR-03 | Application＋UI | 部分検証済み・画面統合待ち | 未実施 | docs/verification/mvp-ledger-ui-20260920、対応サービス試験 |
| T-BUR-04 | Domain＋UI | 部分検証済み・画面統合待ち | 未実施 | docs/verification/mvp-ledger-ui-20260920、対応サービス試験 |
| T-BUR-05 | Application＋DB | 部分検証済み・画面統合待ち | 未実施 | docs/verification/mvp-ledger-ui-20260920、対応サービス試験 |
| T-BUR-06 | Application＋DB | 部分検証済み・画面統合待ち | 未実施 | docs/verification/mvp-ledger-ui-20260920、対応サービス試験 |
| T-BUR-07 | DB fixture＋Application | 部分検証済み・画面統合待ち | 未実施 | docs/verification/mvp-ledger-ui-20260920、対応サービス試験 |
| T-BUR-08 | 検索統合＋UI | 複数の現在公開図候補の選択、差替え済み候補の拒否、未登録／未公開の区別、指定図形の強調を限定検証。全検索語・墓所／納骨堂の通し条件は未判定 | nativeの検索から公開図への操作は未実施 | docs/verification/map-search-20260923、BurialSearchOpensChosenPublishedShapeAndCancelKeepsCurrentDraft |
| T-MAP-01 | Domain＋UI＋保存 | 未実施 | 未実施 | 未登録 |
| T-MAP-02 | 座標単体＋Windows | 部分検証済み・統合待ち | 未実施 | testsのAcceptance属性、MVP-PLANの実行記録 |
| T-MAP-03 | Domain＋UI | 部分検証済み・統合待ち | 未実施 | testsのAcceptance属性、MVP-PLANの実行記録 |
| T-MAP-04 | 編集単体＋DB | 部分検証済み・統合待ち | 未実施 | testsのAcceptance属性、MVP-PLANの実行記録 |
| T-MAP-05 | 編集単体＋UI | 部分検証済み・統合待ち | 未実施 | testsのAcceptance属性、MVP-PLANの実行記録 |
| T-MAP-06 | DB＋UI | 部分検証済み・統合待ち | 未実施 | testsのAcceptance属性、MVP-PLANの実行記録 |
| T-MAP-07 | DB＋Application | 部分検証済み・統合待ち | 未実施 | testsのAcceptance属性、MVP-PLANの実行記録 |
| T-MAP-08 | Query＋UI | 未紐付け・図形なし・所在未確認・素材不正の診断がある。図形の有無と所在確認状態を限定1件で検証。指定状態の混在と公開拒否の一括試験は未実施 | 空の地図画面はnative起動済み。診断一覧と寺院地図の照合は未実施 | docs/verification/map-cross-20260923、DiagnosticsDistinguishUnconfirmedLocationFromMissingShape |
| T-MAP-09 | Domain＋Application | 部分検証済み・統合待ち | 未実施 | testsのAcceptance属性、MVP-PLANの実行記録 |
| T-MAP-10 | DB＋UI | 未実施 | 未実施 | 未登録 |
| T-MAP-11 | DB＋障害注入 | 未実施 | 未実施 | 未登録 |
| T-MAP-12 | Application＋業務確認 | 部分検証済み・統合待ち | 未実施 | testsのAcceptance属性、MVP-PLANの実行記録 |
| T-MAP-13 | UI＋性能測定 | 図形から台帳区画への逆移動、未保存取消・破棄、公開図形の選択を限定1件で検証。合意件数での条件付き性能測定は未実施 | 空の地図画面で逆移動ボタンの表示と無効状態をnative確認。実データでの操作録画は未実施 | docs/verification/map-cross-20260923、BurialSearchOpensChosenPublishedShapeAndCancelKeepsCurrentDraft |
| T-PDF-01 | Application＋出力 | 部分検証済み・統合待ち | 未実施 | testsのAcceptance属性、MVP-PLANの実行記録 |
| T-PDF-02 | 出力構造＋画像確認 | 未実施 | 未実施 | 未登録 |
| T-PDF-03 | Application＋画像確認 | 未実施 | 未実施 | 未登録 |
| T-PDF-04 | PDF構造解析＋目視 | 部分検証済み・統合待ち | 未実施 | testsのAcceptance属性、MVP-PLANの実行記録 |
| T-PDF-05 | 出力＋字形目視 | 部分検証済み・統合待ち | 未実施 | testsのAcceptance属性、MVP-PLANの実行記録 |
| T-PDF-06 | 障害注入＋出力 | 未実施 | 未実施 | 未登録 |
| T-PDF-07 | 業務＋紙確認 | 未実施 | 未実施 | 未登録 |
| T-SAFE-01 | 保護統合 | 部分検証済み・統合待ち | 未実施 | testsのAcceptance属性、MVP-PLANの実行記録 |
| T-SAFE-02 | ログ検査 | 部分検証済み・統合待ち | 未実施 | testsのAcceptance属性、MVP-PLANの実行記録 |
| T-SAFE-03 | DB＋素材障害注入 | 未実施 | 未実施 | 未登録 |
| T-SAFE-04 | バックアップ統合 | 部分検証済み・統合待ち | 未実施 | testsのAcceptance属性、MVP-PLANの実行記録 |
| T-SAFE-05 | 自動保存統合 | 設定間隔・未設定・失敗再試行・履歴の限定検証 | 稼働中の自動保存と通常終了を確認、媒体未接続の実機試験は未実施 | docs/verification/maintenance-20260922 |
| T-SAFE-06 | 媒体・容量障害注入 | 保存/履歴失敗時の新規出力回収、旧成功保持を限定検証 | 実媒体切断/容量枯渇は未実施 | docs/verification/maintenance-20260922 |
| T-SAFE-07 | 保存世代統合 | 認証後整理、保持対象欠落、取消/部分失敗の4件成功 | 架空保存先で保持1世代を確認 | docs/verification/maintenance-20260922 |
| T-SAFE-08 | 可搬形式統合 | 全30表を含む可搬書出しと隔離先取込を限定2件で再確認。原文・ID・版・素材・監査の主要項目を既存試験で照合。形式の独立互換性は未判定 | nativeの持出し操作は未実施 | docs/verification/restore-journal-20260921、BackupAndPortableArchivesRestoreThroughTheWorkspaceLifecycle |
| T-SAFE-09 | 可搬再構成 | 可搬取込後の新しい回復情報と認証設定、元世代との分離を限定検証。手渡し運用は未判定 | 隔離先のnative再起動操作は未実施 | docs/verification/restore-journal-20260921、BackupAndPortableArchivesRestoreThroughTheWorkspaceLifecycle |
| T-SAFE-10 | 同一PCの隔離復旧 | 回復情報だけを用いた全体backup復旧を限定検証。元保存先を変更せず別世代を開く | nativeの隔離先操作は未実施。別PC条件はユーザー指示で除外 | docs/verification/restore-journal-20260921、BackupAndPortableArchivesRestoreThroughTheWorkspaceLifecycle |
| T-SAFE-11 | 復旧拒否・暗号統合 | 未実施 | 未実施 | 未登録 |
| T-SAFE-12 | 復旧入力検証 | 未実施 | 未実施 | 未登録 |
| T-SAFE-13 | 復旧切替障害注入 | 未実施 | 未実施 | 未登録 |
| T-SAFE-14 | DB更新・配布統合 | 試験旧スキーマからのID・原文・照合履歴保持、失敗時の旧世代保持、旧スキーマ読み取り契約による新DB拒否を限定2件で確認。更新中断と復旧コピーからの戻しは未実施 | 同内容の試験用MSIXを1.0.0.0→1.0.0.1へ更新し、架空の保存記録を再起動後に確認。旧実行ファイルと旧スキーマを伴う実更新は未実施 | docs/verification/schema-upgrade-20260923、docs/verification/offline-package-20260923 |
| T-SAFE-15 | 引継ぎ・終了手順 | 未実施 | 未実施 | 未登録 |
| T-UAT-01 | 利用者通し確認 | 未実施 | 未実施 | 未登録 |
| T-UAT-02 | Windows操作性 | 未実施 | 未実施 | 未登録 |
| T-UAT-03 | Windows配布 | .NETとWindows App SDKを自己完結でpublishし、署名済みMSIXのmanifestと同梱ファイルを確認 | 開発PCへ導入・保存・終了・再起動・MSIX更新を架空データで確認。SDKなし・ネットワークなしの合意対象PCでは未実施 | docs/verification/offline-package-20260923 |
| T-UAT-04 | 範囲・代替運用確認 | 未実施 | 未実施 | 未登録 |
| T-UAT-05 | リリース判断 | 未実施 | 未実施 | 未登録 |
