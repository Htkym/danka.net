# v0.1 受入ケースの追跡

正本は concept/v0.1/DankaNET_v0.1_Test_Spec.md。全84ケース。各ケースは資料の全期待結果を満たした時だけ完了にする。部分的な単体成功は総合成功にしない。実見本・別PC・利用者確認は自動fixtureと別に記録する。

2026-09-19のユーザー変更: 別PCの実機試験は不要。元環境のDPAPIに依存しない隔離環境へのexport/importと、件数・原文・関連・全地図版・素材・監査の一致を確認する。T-P0-04/T-SAFE/T-UATの別PC条件はこの試験へ置き換える。寺院見本担当は未定。PDFはMIT/Apache 2.0/自作に限定する。

部分証拠: Domain15b7153の21試験と、artifacts/fleet-mvp/sqlite-probe-final-2.txtの暗号化DB基礎3試験が成功。T-P0-04/T-ARC-02/T-SAFE-01/04などの一部を検証しているが、統合条件は未達のため行全体を完了扱いにしない。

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
| T-AUTH-03 | 認証統合 | 部分検証済み・統合待ち | 未実施 | testsのAcceptance属性、MVP-PLANの実行記録 |
| T-AUTH-04 | UI手動 | 部分検証済み・統合待ち | 未実施 | testsのAcceptance属性、MVP-PLANの実行記録 |
| T-AUTH-05 | UI＋Application | 部分検証済み・統合待ち | 未実施 | testsのAcceptance属性、MVP-PLANの実行記録 |
| T-AUTH-06 | Application＋出力統合 | 部分検証済み・統合待ち | 未実施 | testsのAcceptance属性、MVP-PLANの実行記録 |
| T-AUTH-07 | 保護構成確認 | 未実施 | 未実施 | 未登録 |
| T-AUTH-08 | 自動保存統合 | System実行、閲覧者権限分離、保存済み連番を限定検証 | 架空保存先でログイン前/lock中の自動保存を確認 | docs/verification/maintenance-20260922 |
| T-LED-01 | Domain＋DB＋UI | 部分検証済み・統合待ち | 未実施 | testsのAcceptance属性、MVP-PLANの実行記録 |
| T-LED-02 | 検索統合 | 部分検証済み・統合待ち | 未実施 | testsのAcceptance属性、MVP-PLANの実行記録 |
| T-LED-03 | 文字往復＋目視 | 部分検証済み・統合待ち | 未実施 | testsのAcceptance属性、MVP-PLANの実行記録 |
| T-LED-04 | Domain＋DB | 部分検証済み・画面統合待ち | 未実施 | docs/verification/mvp-ledger-ui-20260920、対応サービス試験 |
| T-LED-05 | DB＋UI | 部分検証済み・画面統合待ち | 未実施 | docs/verification/mvp-ledger-ui-20260920、対応サービス試験 |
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
| T-BUR-08 | 検索統合＋UI | 部分検証済み・統合待ち | 未実施 | testsのAcceptance属性、MVP-PLANの実行記録 |
| T-MAP-01 | Domain＋UI＋保存 | 未実施 | 未実施 | 未登録 |
| T-MAP-02 | 座標単体＋Windows | 部分検証済み・統合待ち | 未実施 | testsのAcceptance属性、MVP-PLANの実行記録 |
| T-MAP-03 | Domain＋UI | 部分検証済み・統合待ち | 未実施 | testsのAcceptance属性、MVP-PLANの実行記録 |
| T-MAP-04 | 編集単体＋DB | 部分検証済み・統合待ち | 未実施 | testsのAcceptance属性、MVP-PLANの実行記録 |
| T-MAP-05 | 編集単体＋UI | 部分検証済み・統合待ち | 未実施 | testsのAcceptance属性、MVP-PLANの実行記録 |
| T-MAP-06 | DB＋UI | 部分検証済み・統合待ち | 未実施 | testsのAcceptance属性、MVP-PLANの実行記録 |
| T-MAP-07 | DB＋Application | 部分検証済み・統合待ち | 未実施 | testsのAcceptance属性、MVP-PLANの実行記録 |
| T-MAP-08 | Query＋UI | 未実施 | 未実施 | 未登録 |
| T-MAP-09 | Domain＋Application | 部分検証済み・統合待ち | 未実施 | testsのAcceptance属性、MVP-PLANの実行記録 |
| T-MAP-10 | DB＋UI | 未実施 | 未実施 | 未登録 |
| T-MAP-11 | DB＋障害注入 | 未実施 | 未実施 | 未登録 |
| T-MAP-12 | Application＋業務確認 | 部分検証済み・統合待ち | 未実施 | testsのAcceptance属性、MVP-PLANの実行記録 |
| T-MAP-13 | UI＋性能測定 | 未実施 | 未実施 | 未登録 |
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
| T-SAFE-08 | 可搬形式統合 | 未実施 | 未実施 | 未登録 |
| T-SAFE-09 | 可搬再構成 | 未実施 | 未実施 | 未登録 |
| T-SAFE-10 | Windows別PC復旧 | 部分検証済み・統合待ち | 未実施 | testsのAcceptance属性、MVP-PLANの実行記録 |
| T-SAFE-11 | 復旧拒否・暗号統合 | 未実施 | 未実施 | 未登録 |
| T-SAFE-12 | 復旧入力検証 | 未実施 | 未実施 | 未登録 |
| T-SAFE-13 | 復旧切替障害注入 | 未実施 | 未実施 | 未登録 |
| T-SAFE-14 | DB更新・配布統合 | 未実施 | 未実施 | 未登録 |
| T-SAFE-15 | 引継ぎ・終了手順 | 未実施 | 未実施 | 未登録 |
| T-UAT-01 | 利用者通し確認 | 未実施 | 未実施 | 未登録 |
| T-UAT-02 | Windows操作性 | 未実施 | 未実施 | 未登録 |
| T-UAT-03 | Windows配布 | 未実施 | 未実施 | 未登録 |
| T-UAT-04 | 範囲・代替運用確認 | 未実施 | 未実施 | 未登録 |
| T-UAT-05 | リリース判断 | 未実施 | 未実施 | 未登録 |
