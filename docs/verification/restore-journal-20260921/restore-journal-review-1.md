# Restore journal critical review rev1

Task `restore-journal-review` revision 1。対象は `restore-journal-review-input-1.json` の固定11ファイルです。baselineは `febbc042ba46f3809088f8d5a05faf40ff55563f`、入力manifestのSHA-256は `30FADBE291E039CBD266A8DA69FBEA34A81E1C19E496019BFB25827D6EA6C31D` です。結論は **High 1件、Medium 1件** です。

## Findings

### High: untrusted journalのGenerationIdだけで、保持中の旧世代を再帰削除できる

- 場所: `src/Danka.NET.Infrastructure/Storage/WorkspaceBootstrap.RestoreJournal.cs:22-29,46-56,120-139`
- 反例: 現用pointer Aと、以前の復旧・更新で保持しているgeneration Bがある状態を作る。`restore-journal.json` を、`PreviousPointer=A`、`NewPointer.GenerationId=B`、その他は非emptyかつformat 1の値として置く。明示的な `RestoreAsync` retryを呼ぶと、line 50-52でAを検証した後、line 55から `AbandonRestore` に入り、Bにoperation所有印やcompletionのOperationId一致を要求せず `Directory.Delete(..., recursive: true)` する。新archiveの検証や既存管理者再認証より前にBが消える。
- 期待との差: journalはuntrusted JSONであり、retry cleanupはこのoperationが作ったstage/finalだけを回収し、現用・旧世代を保持する必要がある。実装はGUIDからroot/generations直下へ制限し、reparse treeを拒否する防御を持つが、「このoperationが作ったもの」の証明がない。well-formedだが改変されたjournalは、任意path外へは出なくても、同じgenerations配下の正規の旧世代を削除できる。
- 影響: 復旧可能な旧世代を不可逆に失う。現用Aは残るが、rollback・監査・障害回復用の世代保持契約に反する。反例は静的制御フローから確認したもので、禁止条件により実ファイル削除の再現は実行していない。
- 防御: active journalを確定した後、staging作成直後に `OperationId`、`GenerationId`、active journalのdigestを持つ小さいowner markerをdurableに作る。cleanupはmarkerとjournalの一致を必須にする。finalを消す場合はcompletionも同じOperationIdであること、`workspace.json` と全 `workspace.previous-*.json` のどの有効pointerからも参照されないことを確認する。条件を満たさない場合は削除せずinvalid/interruptedとして停止する。この限定された所有確認で足り、一般的なGCや世代管理基盤は不要。

### Medium: active journal確定前の電源断で、fresh rootを同じ場所からretryできない

- 場所: `src/Danka.NET.Infrastructure/Storage/WorkspaceBootstrap.Restore.cs:39-40,64-78`、`src/Danka.NET.Infrastructure/Storage/WorkspaceBootstrap.RestoreJournal.cs:22-25`、`src/Danka.NET.Infrastructure/Storage/WorkspaceBootstrap.Restore.cs:150-154`
- 反例: fresh空rootでline 64の `generations` 作成後、またはline 71で `restore-journal.pending-*` をflushした後、line 73のactive `restore-journal.json` renameより前にプロセスを終了する。再試行時、`ResolveInterruptedRestoreAsync` はactive journalがないため何もせず返る。その後の非置換検査は `generations` またはpending fileを未知の非lock項目として `WORKSPACE_NOT_EMPTY` で拒否する。
- 期待との差: Preparing以降のstageは安全に回収できるが、journal公開前の同じoperationが作った初期artifactは認識できず、明示retryが成立しない。不完全世代を開かない点と、未知の利用者fileを削除しない点は守られる。
- 影響: archiveと回復情報は残るため別の空folderでは再実行できるが、対象rootは手動調査なしに再利用できない。T-SAFE-13の全中断点を通した同root retry証拠にならない。これは未実行のpower-loss順序に基づく静的反例で、Rootからpending-only未対応との確認も得た。
- 防御: fresh rootではactive journalのatomic確定を `generations` 作成より先にする。active rename前に落ちたpending-only状態にはgeneration/stageが存在しない構造にし、exact reserved name、bounded/strict JSON、PreviousPointerなし、rootに他項目なしを満たす場合だけ明示retryで安全に解消する。所有を証明できないpartial pendingは削除せず、別folder案内を返す。wildcard cleanupやunknown directory削除は不要。

## 確認できた防御

- Portable restoreはcallback必須で、新回復コードのackがtrueになるまでcompletion marker、final generation、pending pointer、`workspace.json` を作らない。callback拒否・取消・通常例外では作成物を回収する。
- completion markerは回復コード、パスワード、archive pathを含まず、OperationId、GenerationId、generation/keyring hashだけを持つ。fresh verified再開時はmarker、generation、keyring、DB integrity/FK、logical rows、追加関係、全asset復号を再検証してからpointerを公開する。
- 置換のpointer前中断はjournalのPreviousPointerと現用pointer一致を確認し、旧DBを検証して旧世代を選ぶ。pointer切替後はnew pointerとcompletionを検証し、invalidな新世代から旧世代へ黙ってfallbackしない。
- pointerはfreshで `File.Move(..., overwrite:false)`、置換で `File.Replace` を使う。通常の取消・失敗cleanupは呼出しが所有するpathをgenerations直下へ制限し、reparse treeを拒否する。
- `LocalWorkspaceManager` はgate内でpointer publishとhandle ownership移譲を連続実行し、publish後に取消可能な読取りを残さない。

## 証拠と未検証範囲

- `restore-journal-test-1.log`: 既存8 tests passed、0 warnings。SHA-256は `60320B764D093FC47CD785E21B71D6CE7E0A86C88BA91C05B9AA61BA2EE108B9`。
- `restore-journal-test-2.log`: 新規2 tests passed、0 warnings。SHA-256は `DAA8B4EC056E04ED80114CB7E3226ACB994B4EB3138BE34AB89F3E6237487F42`。確認拒否、Preparing状態のcopyからOpen拒否と同root retry、未知fieldを持つcompletion拒否を検査する。
- 新2件はcheckpoint時点のfile copyによる再現で、別processの強制終了ではない。Root準備中の3-phase crash probeはレビュー確定時点で成功証拠がなく未検証。
- このレビューではbuild/test/restore/native/Git操作を実行していない。UI callback実装、別PC、実電源断、directory metadataのdurability、媒体切断は未検証。
- 固定11ファイル外のarchive codec/全30表検証は既存支援実装として必要箇所だけ参照し、今回の再受入とは扱わない。

## 固定入力

レビュー開始時にmanifest記載の11ファイルが全件SHA-256一致した。レビュー中に入力ファイルは変更していない。
