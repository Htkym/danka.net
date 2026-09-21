# 地図の修正と保全・復旧の接続

2026-09-21、開始commit b61473c。通常のバックアップ・可搬形式の作成と復旧、WinUI入口を接続した。MVP全体の受入やT-SAFE-13の電源断復帰が完了した記録ではない。

| 確認 | 結果 | 範囲 |
|---|---|---|
| map-regression-test-2 / -3 | 2件+対象再実行1件成功、警告0 | commit後lease失効の画像結果保持、保存不確定時の編集停止/再試行/破棄、全背景確認後の配置再検査 |
| restore-test-1 | 8件成功、警告0 | backup/portable復旧、誤鍵/破損/未知entry/取消、既存管理者再認証と旧世代保持、pointer公開直後の取消でも新回復コードを返す |
| restore-full-tables-test-2 | 2件成功、警告0 | 全30表が非空の同PC隔離復旧、主キー、revision、raw値と関係、公開/過去/下書き3版、4素材の実バイト、監査と保全履歴 |
| protection-ui-test-2 | 3件成功、警告0 | 実DIのbackup/portable、確認拒否と権限不足、復旧後のcode表示失敗/ack再試行、入力passwordの消去 |
| protection-ui-build-3 | 8projects、エラー0・警告0 | 最終WinUI Release/win-x64 |
| native | PID46816、通常終了exit0 | 架空新規作成、login、保全tab、Windows保存ダイアログ、659348byte backupの生成と成功表示 |

Nativeは`winapp run ... --debug-output -c Release --arch x64`で接続を保って起動した。保存ボタンのinvokeはツールが失敗表示したが、実状態ではSave Asが開いていたため、再起動せずそのHWNDを操作して完了した。新しいpassword消去と活動通知の修正はnative実行後で、限定unit/buildと独立reviewまで確認した。画像は架空データのみ。

初回失敗と修正: Map fixtureのValueTask型推論/Assert.Single analyzer、結果保持時に再要求を期待する誤ったassert、全表fixtureのreader変数重複/Published更新順、別UI fixtureの新picker stub不足を修正した。最終UI build前にZen.WinUIのproject.assets.jsonにRID targetがなくNETSDK1047となり、そのprojectのwin-x64 restoreだけで解消した。

独立レビュー: map-portable rev2は指摘なし。protection-ui rev2も指摘なし。restore rev2はHigh0/Medium1で、T-SAFE-13の切替journalと完了印が残る。journal設計案は未採用であり、実装/中断再起動試験は次の作業。

全表fixtureの素材payloadは保存・暗号・ID参照の往復確認用であり、復旧後の実画像/字体描画の受入を表さない。native復旧操作、実寺院UAT、管理・設定・自動バックアップ・全体通し受入は未完了。concept原本10件は全件hash一致、未追跡のまま保全した。
