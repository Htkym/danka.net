# 復旧の中断と再起動

開始commitはfebbc042ba46f3809088f8d5a05faf40ff55563f。通常復旧に、非秘密の切替記録、世代の所有記録、検証完了印、起動時の再検証を追加した。可搬取込の新回復コードは公開前に記録確認を受ける。既存データ置換の確定前中断は旧世代を選び、新規保存先の完了済み世代は再検証後に開く。コピー途中の世代は開かない。

| 確認 | 結果 | 境界 |
|---|---|---|
| restore-journal-test-1 | 8件成功、警告0 | 既存の全30表往復、拒否、再認証、公開直後の取消。初回journal版で実行 |
| restore-journal-test-3 / -4 | 5件+修正対象1件成功、警告0 | 改変journal、手動rollback後の正当journal再配置、壊れた完了印、確認拒否、途中stageとpartial journalからの明示再試行 |
| restore-ack-ui-test-1 / -2 | 4件+2件成功、警告0 | 新codeの確認、拒否、表示・dispatcher失敗、dispatch前の取消、開始済みdialogの終了追跡 |
| restore-crash-probe-2 | 6件成功 | 隔離先作成後、検証完了後、pointer確定直後でworker processをKillし、別processからOpen。新規/置換の各3件 |
| restore-journal-winui-build-1 | 8projects、エラー0・警告0 | 最終WinUI Release/win-x64 |
| 独立review rev3 | 指摘なし | 固定14file。ownerのない世代の削除と、過去公開済み世代の削除を拒否する修正を確認 |

最初のreviewで、untrusted journalが任意の旧世代を回収できるHighと、active journal前の中断で新規保存先の再試行ができないMediumを検出した。所有記録・退避参照の検査と、journal公開順序・未公開記録の保持で修正した。rev2で手動rollback後の公開履歴も削除を防ぐ必要が判明し、退避pointerのファイル名を含めて保護した。各reviewと修正後の試験を併記している。

`process-restart-results.json`は各workerの強制終了exitと再読込みprocessのexit0を記録する。強制終了workerは架空の新規DBと可搬ファイルを毎回作成し、確認callbackのtrueで利用者による記録確認を模擬する。回復コードは出力しない。元PCを使わない復旧や実電源断、媒体切断、directory metadataの永続化保証を実測した意味ではない。Preparingの中断位置は隔離先・所有記録の作成後であり、DBコピーの各バイト位置を網羅する試験ではない。

probeのソースは`probe/`に保存した。再実行時は3ファイルを`artifacts/fleet-mvp/restore-crash-probe/`へコピーし、csprojをrestore/buildしてから`Run-Probe.ps1`を実行する。生成物と架空データは同じartifacts配下に置く。画面の新しい確認ダイアログはunit/buildまでで、実WinUIの操作は未確認。

MVP全体は未完了。保全の実行履歴、自動バックアップと保持設定、管理・設定画面、検索から公開図への遷移、通し受入を残している。maintenance-scope.mdは次の実装の調査資料であり、実装済みの証拠ではない。
