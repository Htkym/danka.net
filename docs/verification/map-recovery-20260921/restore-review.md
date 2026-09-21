# Restore critical review rev1

対象は `restore-review-input.json` の固定9ファイルです。baseline は `b61473c5b9611aa2204f59275e467b5eedde37a3`、入力manifestのSHA-256は `54F98C330953660CB9943B56A53D21F31B4EEDAB1A3F393B16DE5CCF3D599E80` です。結論は **High 1件、Medium 2件** です。

## Findings

### High: pointer公開後の取消・終了競合で、新しい回復コードを失う

- 場所: `src/Danka.NET.Infrastructure/Storage/WorkspaceBootstrap.Restore.cs:48-53,70-84`、`src/Danka.NET.Infrastructure/Storage/LocalWorkspaceManager.cs:41-54,131-149,177-193`
- 復現: 通常可搬の復旧を開始し、`WorkspaceBootstrap.RestoreAsync` が `workspace.json` を公開した直後に取消す。`LocalWorkspaceManager.RestoreAsync` は同じtokenで `IsDemo` を読むため `OperationCanceledException` になり、`CreatedWorkspace.RecoveryCode` を返さない。より確実な競合は、復旧中に `DisposeAsync` を開始すること。`closing=true` の後、bootstrapが公開を完了すると `Attach` が `WORKSPACE_CLOSING` を投げ、候補handleだけを破棄する。
- 実害: 保存先は新しいDatasetKeysとpointerへ切り替わっているのに、呼出元は失敗を受け取る。通常可搬で生成した回復コードは保存されず、戻り値だけが伝達経路なので、以後その保存先からの回復に必要な情報を利用者へ渡せない。取消後に「旧データのまま」と判断することもできない。
- 防御: pointer切替後には取消可能なDB読取りや失敗可能なmanager状態遷移を残さない。`IsDemo` を隔離検証中に取得し、予約済みopenに対するcloseは結果返却まで待たせるなど、publishとmanager commitを一つの失敗しない境界にする。少なくとも、公開済みなら回復コードと成功結果を必ず返してからhandleを閉じる回帰試験が必要。

### Medium: 破損archiveによる置換失敗でも、現用DBが先に変更される

- 場所: `src/Danka.NET.Infrastructure/Storage/WorkspaceBootstrap.Restore.cs:32-37,108-124`。支援実装の `src/Danka.NET.Infrastructure/Security/SqliteAuthenticationGateway.cs:46-75` では、認証成功時にも `ContentChangeSequence` を増やし `CredentialsVerified` 監査をcommitする。
- 復現: `ReplaceExisting=true`、正しい既存管理者資格情報、認証後に拒否される破損archiveを渡す。置換認証はarchiveのheader・認証・manifest検査より先にcommitされる。その後復旧は失敗しpointerと旧世代は残るが、旧DBの連番、監査列、ファイルhashは変わる。
- 実害: T-SAFE-11の「拒否入力では現用データを変更しない」と現用hash証拠を満たせない。復旧失敗時の「以前のデータは保持しています」という通知も、byte単位・業務連番上は成立しない。
- 防御: 失敗回数の永続化は維持しつつ、成功した置換認証の監査を新世代の復旧監査へ統合するか、archiveを完全検証した後の最終切替transactionへ遅延する。正しい認証＋破損archiveで、pointerだけでなく現用DBと素材のhashが不変である試験を置く。

### Medium: 強制終了で残る復旧世代を再起動時に回収できず、新規保存先を再利用できない

- 場所: `src/Danka.NET.Infrastructure/Storage/WorkspaceBootstrap.Restore.cs:55-80,90-103,108-114`。支援実装の `src/Danka.NET.Infrastructure/Storage/WorkspaceBootstrap.cs:95-131` は `workspace.json` だけを開き、pending/stagingからの回復をしない。
- 復現: 空の保存先への復旧で、`generations` または `.restoring-*` を作った後、`workspace.json` 公開前にプロセスを強制終了する。`finally` は実行されない。再実行すると、非lock項目の存在により `WORKSPACE_NOT_EMPTY` で拒否される。`ReplaceExisting=true` でも `workspace.json` がないため認証用の既存世代を読めない。
- 実害: 不完全世代を開かない点は安全だが、T-SAFE-13が要求する切替ジャーナルと再起動回復がない。検証済みfinal generationまで到達していても自動採用も安全な廃棄もされず、同じ保存先で復旧を再試行できない。
- 防御: 所有を証明できる `.restoring-*`、`workspace.pending-*`、pointer未参照generationについて、起動・復旧開始時に状態を判定する。検証済みpendingを完了するか、未公開の自生成物だけを削除して再試行可能にする。各中断点を別プロセスで再現し、旧世代または検証済み新世代へ戻ることを検査する。

## 確認できた防御

ProtectedArchiveの全entry認証完了後にportable transactionをcommitし、30表の固定一覧、JSONL論理型、schema、SQLite integrity/FK、表別件数・状態、DatasetId・連番、地図版・template版、追加関係、素材件数・hash・復号を隔離generationで検査している。可搬は新規DatasetKeysで暗号DBと暗号素材へ再構成し、認証秘密列を復元せず、backupは暗号DB・暗号素材をそのまま検証する。選択した既存管理者IDを維持して資格情報を再設定し、portableでは新しい回復コード、両形式で新しいInstallationIdとlocal wrappingを作る。通常の例外・取消では作成したpending/generationを削除し、置換の最終pointerは `File.Replace` で旧pointerを退避する。

## 未検証

- build/test/restore/native操作は禁止されているため、このレビューでは実行していない。レビュー時点で製品Restore試験の成功logは提示されていない。
- 30表full fixture、別PC、実際の強制終了、容量不足、final pointer障害、Windows実機、UI/schedulerはこの固定9ファイルの静的レビュー結果に含めない。
- 読み取った既存契約と支援実装を含む静的確認であり、暗号強度やOSの永続化保証を新たに実測したものではない。

## 固定入力

レビュー前後ともmanifest記載の9ファイルは全件SHA-256一致。レビュー中に入力ファイルは変更していない。
