# Published map target critical review rev1

Task `published-map-target-review` revision 1。対象は `map-target-review-input-1.json` の固定9ファイルです。baselineは `64601533089c545f755103fc750270d6b650065b`、入力manifestのSHA-256は `2F7D0A072C3A09E112C071966CA2C43F1415638F402E9CFE15C120D2EE8FA0BB` です。限定範囲に **findingはありません**。

## 確認できた境界

- Application serviceは`Guid.Empty`を拒否し、指定IDの区画を同じtransactionで読み、存在して削除されていないことを確認する。repositoryへ渡す施設IDは呼出し値ではなく、その区画自身の`BurialSiteId`であるため、別施設の文書を混入できない。
- queryは`Permission.Read`を使う。viewerを含む通常閲覧権限で利用でき、PDF出力権限や地図編集・公開権限を要求しない。`WorkspaceExecutor.ReadAsync`により、開始前と結果返却前に同じ利用者sessionとDB上の状態を確認する。
- SQLite queryは`MapShape`、`MapRevision`、`MapDocument`を直接joinし、100件上限のある既存`DocumentsAsync`を経由しない。指定区画、同じ施設、active文書を先に限定し、さらにrevisionがPublishedで、文書の`PublishedRevisionId`とrevision IDが一致する図形だけを全件返す。
- 下書き、Superseded旧版、別施設、別区画、archived文書のshapeはtargetへ入らない。active文書に下書きや旧版のlinkだけがある場合は`NoPublishedMap`、active文書に当該区画へのlinkが全くない場合は`MapNotRegistered`となる。archived文書だけにlinkがある場合もactive登録なしとして`MapNotRegistered`になる。
- 一つの区画が複数のactive文書の現Published版に現れる場合は各文書のtargetを返す。既存map保存検証が同じrevision内の区画重複を拒否するため、同一文書から同じ区画targetが重複する通常経路はない。
- 返却値は文書ID、内部原表記名、現Published revision ID、shape IDだけで、draft内容、旧版内容、素材、管理用検証情報を含まない。

## 証拠と未検証範囲

- `map-target-test-1.log`: 1 test passed、0 warnings。SHA-256は `573F125E937F941B2CE4745A139F6852A2253B58A9C9AF53A60D638103300D57`。
- 回帰は、未登録、draft linkのみ、二つの現Published target、同じ文書の新draft作成中、公開差替え後の旧shape除外、archived文書除外、viewer readを確認する。
- 削除済み区画、別施設、100件超の文書、同じPublished版の複数shapeを使った専用回帰はない。前二つはservice/query条件、100件上限不使用、同一revision内重複拒否を静的に確認した。
- UIから検索結果を選び地図へ遷移する処理は未実装であり、今回の対象外です。native操作、全体build、実データ規模でのquery計測は未検証です。
- このレビュー担当はbuild、test、restore、native、Git操作を実行していない。

## 固定入力

レビュー開始時と終了直前にmanifest記載の9ファイルが全件SHA-256一致した。レビュー中に入力ファイルは変更していない。
