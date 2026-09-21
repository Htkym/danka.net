# Restore critical review rev2

対象は `restore-review-input-2.json` の固定9ファイルです。入力manifestのSHA-256は `456921E861BD79370D93904C439FDA235A360D1CAA27FBF17A59196539105D16` です。結論は **Highなし、Medium 1件** です。rev1のHighと、拒否archiveより前に置換認証をcommitする問題は解消しています。

## Finding

### Medium: 電源断後の切替ジャーナル復帰は未実装

- 場所: `src/Danka.NET.Infrastructure/Storage/WorkspaceBootstrap.Restore.cs:59-96,104-118,124-128`。支援実装の `src/Danka.NET.Infrastructure/Storage/WorkspaceBootstrap.cs:95-131` は `workspace.json` が指す世代だけを開き、staging、pending、pointer未参照の検証済み世代を判定しない。
- 要件根拠: `concept/v0.1/DankaNET_Development_Backlog.xlsx:562` は「電源断では切替ジャーナルと完了印から『旧世代または検証済み新世代』に復帰」と明記する。`concept/v0.1/DankaNET_v0.1_Test_Spec.md:180` のT-SAFE-13も、隔離中・検証後・現用切替中の中断／再起動と、切替ジャーナル・世代状態・再起動結果を要求する。
- 復現: 新PCの空rootへの復旧で、検証済みgenerationと `workspace.pending-*` の作成後、`File.Move(..., workspace.json)` より前にプロセスを強制終了する。再起動時に `OpenAsync` は `workspace.json` 欠落で拒否し、復旧再実行もroot内の `generations` により `WORKSPACE_NOT_EMPTY` となる。検証済み新世代へ完了する経路も、自生成の未公開物を明示的に放棄して同じrootを再利用する経路もない。
- 判断: 「同じ新規rootを自動削除して再利用すること」までは明示要件ではない。unknown/incomplete rootを暗黙に再帰削除する実装は不要であり、避けるべきである。ただし、別の空folderを選ぶ運用だけでは、上記のジャーナル／完了印による復帰要件とT-SAFE-13の再起動結果を満たした証拠にはならない。
- 防御: 自動削除に限定せず、所有を証明できるjournalと完了状態を記録し、再起動時に検証済みpendingを完了するか、利用者へ安全な放棄手順を提示する。実プロセス停止を隔離中・検証後・pointer切替境界へ注入し、旧世代または検証済み新世代だけが開くことを確認する。

## 解消確認

- `WorkspaceBootstrap.RestoreCoreAsync` は全archive認証、schema/FK/件数・関係・素材検査、管理者再設定、`IsDemo` 読取り、generation/pending作成、置換再認証、取消検査をpointer公開前に終える。
- `LocalWorkspaceManager.RestoreAsync` はmanagerのgate内で `EnsureNotClosing`、pointer公開、handleと`IsDemo`のownership登録を同期実行する。公開後に取消可能なDB読取りや`Attach`を残さない。公開直後にtokenを取消しても、新しいportable回復コードを返す。
- 置換認証は隔離generationの全検証後、pointer確定直前へ移動した。誤パスワード時の失敗回数・認証監査は既存のsecurity契約として現用DBに残るが、破損、未知entry、誤回復情報、事前取消では置換認証へ到達しない。
- pointer確定失敗では生成したpending/generationを削除し、既存pointerと旧generationを保持する。成功時は `File.Replace` で旧pointerを退避する。

## 証拠と未検証範囲

- Root実行の `restore-test-1.log` は8 tests passed、0 warnings。logのSHA-256は `A1772C9701A95A7B7623883FCF0C1C7A5DBA43406FAAA33EE9F0B3CEC10F41DB`。happy backup/portable、wrong key、corrupt、unknown entry、事前取消、置換認証と旧世代、公開直後取消後の回復コードを対象としている。
- このレビューではbuild/test/restore/native操作を実行していない。
- full 30-table fixture、別PC、実際の電源断・プロセス停止、容量不足、UI/scheduler、Windows実機は未完または別作業であり、この結果から合格とはしない。

## 固定入力

レビュー開始時にmanifest記載の9ファイルが全件SHA-256一致した。レビュー中に入力ファイルは変更していない。
