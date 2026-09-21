# Restore journal critical review rev2

Task `restore-journal-review` revision 2。対象は `restore-journal-review-input-2.json` の固定14ファイルです。baselineは `febbc042ba46f3809088f8d5a05faf40ff55563f`、入力manifestのSHA-256は `54B92B630EC250B3BFD3A72A84D9AF57E64C9058D7BA531B78FE26717215A2E5` です。結論は **Medium 1件** です。rev1のHighとMediumは解消しています。

## Finding

### Medium: 退避ポインター名が示す公開済み世代を、旧journalの再配置で削除できる

- 場所: `src/Danka.NET.Infrastructure/Storage/WorkspaceBootstrap.Restore.cs:111-116`、`src/Danka.NET.Infrastructure/Storage/WorkspaceBootstrap.RestoreJournal.cs:121-161`
- 反例: 置換復旧で世代Bを公開すると、`File.Replace` は直前の世代Aを指す内容を `workspace.previous-{B}.json` に保存する。外部の復旧作業でこの退避内容を `workspace.json` に戻し、同じ置換で使った正当な `restore-journal.json` を再配置する。明示retryでは現用pointerと退避pointerの**内容**がAを指すため、line 124-130の参照検査はBを検出しない。Bのownerとcompletionは元journalと正しく一致するので、その後line 157で、以前に公開済みだったBが再帰削除される。
- 期待との差: `workspace.previous-{B}.json` のsuffixは、Bがpointer切替まで到達した公開済み世代であることを示す。この履歴が残る間は、退避ファイルの内容がAでも、retry cleanupがBを未公開の自作候補として回収してはならない。
- 影響: 手動rollbackと旧journalの再配置が重なった場合に、保持対象の公開済み世代を不可逆に失う。通常の中断復帰では発生せず、二つの外部操作が必要なためMediumとした。反例は制御フローから確認し、禁止条件に従って削除操作は実行していない。
- 防御: `workspace.previous-*.json` を走査するとき、各有効pointerの内容に加え、厳密な `workspace.previous-{32桁GUID}.json` のsuffixも確認する。suffixが `journal.NewPointer.GenerationId` と一致する場合は回収を拒否する。この1条件で足り、世代GCや汎用履歴機構は不要。

## 確認できた修正

- ownerはstageの最初にactive journalと同じ内容で書かれ、通常のstage/final cleanupはowner全内容一致を要求する。finalはcompletionのOperationIdとGenerationIdも要求し、現用pointerと全退避pointerの内容から参照される世代を削除しない。journal由来のpathはgenerations直下の厳密なGUID名に限定され、reparse treeを拒否する。これによりrev1の任意の保持世代をjournalのGenerationIdだけで削除できたHighは解消した。
- active journalは`generations`作成より先にflushしてatomic renameされる。active journal前に残るpendingは、厳密なGUID予約名、通常file、64 KiB以下だけをfresh判定で無視し、削除にも世代選択にも使わない。active journalがありgenerationがない中断はOpenを拒否し、明示retryはjournalだけを回収する。rev1のfresh rootが同じ場所でretryできないMediumは解消した。
- portable restoreは新回復コードのcallbackがtrueを返すまでcompletion、final、pointerを公開しない。UIはdispatcher実行前の取消ならdialogを開始せず、開始済みdialogは実Taskの終了まで待つ。backupは既存どおり公開後pending codeを表示する経路を使う。
- fresh verified再開はcompletion、generation/keyring hash、DB integrity/FK、logical rows、追加関係、全asset復号を再検証してからpointerを公開する。置換のpointer前中断は旧世代、pointer切替後は検証済み新世代だけを選ぶ。

## 証拠と未検証範囲

- `restore-journal-test-3.log`: 5 tests passed、0 warnings。SHA-256は `197BB0796BE46D9D729CA08F9737F8B8EAB3C636F900654B69907BB910B16BF3`。改変journalから現用・退避世代を守る2条件、partial pending保持retry、確認拒否後のretry、壊れたcompletion拒否を検査する。ただし今回のfindingである「退避pointerの内容を現用へ戻した状態で、そのファイル名のsuffixが示す世代を守る」条件は未検査です。
- `restore-ack-ui-test-1.log`: 4 tests passed、0 warnings。SHA-256は `94DE62953A403283380D8AC1EE37B6567E2052780F6CD4B895D66B40C3F75573`。portable確認成功と、確認拒否・表示失敗・dispatcher失敗による未公開終了を検査する。queued/started後の取消2件はレビュー確定時点で実行中です。
- `restore-crash-probe-1.log`: rev1実装で3段階×fresh/replacementの6件が成功。SHA-256は `D97BEA8A422978DE1E819589A063AA0F026681DF86BBAB0AE8CAC8DEF93028CE`。rev2のjournal順序とowner cleanupを含む別process強制終了の再実行結果は、レビュー確定時点ではありません。
- このレビューではbuild/test/restore/native/Git操作を実行していない。実電源断、媒体切断、directory metadataのdurability、実WinUI dialogは未検証です。

## 固定入力

レビュー開始時と終了直前にmanifest記載の14ファイルが全件SHA-256一致した。レビュー中に入力ファイルは変更していない。
