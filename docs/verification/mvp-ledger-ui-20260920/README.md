# 台帳・墓所・年忌・初期画面の検証

2026-09-20。全MVPの受入ではなく、今回接続した範囲の証拠。

| 対象 | 結果 | 記録 |
|---|---|---|
| 人物・故人の保存/検索/関係/日付/権限 | 対象3件成功、警告0 | people-tests-2.log |
| 墓所の階層・番号・現在関係 | 対象2件成功、警告0 | burial-tests-3.log |
| 管理者限定の訂正 | 修正後の対象1件成功、警告0 | burial-tests-4.log |
| 年忌規則の保存/確認/廃止・候補 | 専用worktreeの対象2件成功、警告0 | memorial-child-test.log |
| 初期画面・世帯画面の状態と再試行 | 対象3件成功、警告0 | workspace-ui-tests-3.log |
| WinUI Release x64 | 8プロジェクト、エラー0、警告0 | winui-build.log |
| 初期フォーム・入力拒否・操作完了・画像 | 5確認成功。通常終了exit0 | workspace-native-ui-results.json、initial.png |

RootはRTK経由の対象試験とビルドを実行した。年忌は担当の実行ログ・hashと実装差分を確認し、同じ試験は繰り返していない。WinUIの起動は `winapp run src/Danka.NET.UI.WinUI/Danka.NET.UI.WinUI.csproj -c Release --arch x64 --debug-output`、PID45560。画像は保存先未指定で作成を試した際の正しい入力拒否画面。回復コード、利用者切替、保存後再読込失敗の修正はその後の対象3試験と最終ビルドで確認し、実画面の通し試験は繰り返していない。

独立レビューは人物・墓所・年忌を `/root/workspace_boundary_review`、画面を `/root/workspace_ui_review` が担当。画面の実装担当 `/root/workspace_ui`、年忌担当 `/root/memorial_service`、Rootとは別の文脈で確認した。指摘を修正後、各限定範囲に残るHigh/Mediumの所見はない。対象hashは同梱のreview snapshotを参照する。

最終レビュー・試験後に、墓所試験のAcceptance属性を原資料のT-BURへ訂正し、回復コードダイアログの説明文だけを実動作に合わせた。この2件は試験ロジック・処理を変えないため再試験はしていない。

native-debug.logには入力拒否時のCLR例外の初回通知と、対応するスタックがないRPC_E_WRONG_THREADの一行が残る。これをコードの不具合や例外ゼロと断定しない。初期フォーム操作と通常終了は成功している。

人物・故人・年忌・墓所の業務画面、地区/区分/代表者選択、統合検索、CSV業務出力、地図、バックアップ・完全可搬import/exportは後続。実寺院の字形・年忌・地図の確認は未実施。
