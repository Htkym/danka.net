# Directory backend critical review rev1

Task `directory-backend-review` revision 1。対象は `directory-review-input-1.json` の固定16ファイルです。baselineは `64601533089c545f755103fc750270d6b650065b`、入力manifestのSHA-256は `ADCB16BC4D2505C9B75F7224364D5E40E5057709A3CC5240EFF111ED5F453521` です。限定範囲に **findingはありません**。

## 確認できた境界

- `GetDirectorySettings`は`Permission.Read`を要求し、寺院名、読取時点のContentChangeSequence、地区・世帯区分の全lookupを返す。viewerも候補を読める一方、二つの保存処理は`Permission.ManageSettings`を要求し、DBから再読した利用者状態でcommit直前にも権限を確認する。
- 寺院名はraw UTF-16をstrict UTF-8へ変換できること、必須、512文字以下を検査し、値を正規化せず`DatasetMetadata.TempleNameRaw`へ保存する。期待ContentChangeSequenceが現在値と一致する場合だけ、変更、監査、operation receipt、ContentChangeSequence増分を同じtransactionで確定する。
- lookupはraw labelとcodeをそのまま保持し、既存`BasicLookup`のRevisionを期待値に使う。新規はExpectedRevision 0、更新は実在行とRevision一致を要求する。登録済み行ではKind不一致を明示拒否し、更新時にもKindを書き換えない。
- lookup削除APIはなく、`IsActive=false`で無効化する。既存Householdの外部キーは残り、同じlookup IDを変更しない世帯更新では既存選択を保持できる。新規割当または別IDへの変更は、既存`HouseholdService`がKind一致かつactiveなlookupだけを受ける。
- lookupの`Kind + Code`一意制約、Revision concurrency token、DatasetMetadataのContentChangeSequence concurrency tokenは既存schemaを再利用する。constraint、競合、監査、receiptのいずれかが失敗すれば同じSQLite transactionがrollbackされる。
- 同じOperationIdと同じrequestの再送は保存済みreceiptから元の結果を返し、変更を重ねない。同じOperationIdで異なるraw値、Revision、Kindなどを送るとrequest digest不一致で拒否する。
- repositoryは既存のtransaction内DbContextとtracked DatasetMetadataを共有し、`SqliteWorkspaceTransaction`とmanager leaseから同じインスタンス境界を公開する。新しいDB/schemaや汎用設定基盤は追加していない。

## 証拠と未検証範囲

- `directory-backend-test-2.log`: 2 tests passed、0 warnings。SHA-256は `44DB54A06C5B3C9FC2CFCD302B152F73D73A501B9691793E14082AEE70E0107A`。寺院名のraw保持、ContentSequence、再送、競合、監査・receiptと、lookupの作成・再送・無効化・既存参照保持・新規割当拒否・Kind固定・一意制約・viewer保存拒否を確認する。
- `directory-backend-test-1.log`: compile失敗。SHA-256は `021E137B791C4C67132D17FAD0BAFDC35F53ED8A05B39F93E259C85119EA283B`。製品欠陥ではなく、testが`HouseholdSaveResult.Id`を参照した命名誤りであり、`HouseholdId`へ修正した後の結果がtest-2です。
- lookup保存のContentSequence増分、lookup自身のaudit/receipt個数、寺院名保存のviewer拒否は専用assertを持たないが、両保存が共通`WorkspaceExecutor.ExecuteAsync`と`SqliteWorkspaceTransaction.Commit`を通ることを静的に確認した。
- UIは別worktreeで実装中のため対象外です。代表者linkの同時保存を含む既存UC02、再起動後のUI候補表示、native操作、複数process、全体buildは未検証です。
- このレビュー担当はbuild、test、restore、native、Git操作を実行していない。

## 固定入力

レビュー開始時と終了直前にmanifest記載の16ファイルが全件SHA-256一致した。レビュー中に入力ファイルは変更していない。
