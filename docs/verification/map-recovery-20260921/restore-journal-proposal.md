# Restore switch journal proposal

T-SAFE-13 は、現用ポインターが常に完全な世代だけを指すことを不変条件にする。既存の `workspace.json` の原子的切替、`File.Replace` が残す `workspace.previous-{operationId}.json`、世代を削除しない現行方針をそのまま使う。切替用の小さな journal と、検証完了済み世代にだけ置く完了印を加えればよい。コピー中の `.restoring-*` はいかなる場合も `Open` の候補にしない。

## 永続物

ルートに操作ごとに一つの `workspace.restore-{operationId}.journal.json` を置く。更新時は既存の `WriteNewJsonAsync` と一意な pending ファイルを使い、flush 後に原子的に置き換える。journal は次の非秘密値だけを持つ。

- `FormatVersion`、`OperationId`、`Kind` (`Backup` または `Portable`)、`Phase`
- `DatasetId`、新しい `InstallationId`、新しい `GenerationId`
- 置換元がある場合の `PreviousGenerationId` と `PreviousPointerFileName`
- 完了印の相対ファイル名、生成日時
- portable の場合だけ `RecoveryCodeAcknowledged`。コード自体は持たない。

世代内には `restore.complete.json` を置く。`FormatVersion`、`OperationId`、`DatasetId`、`InstallationId`、`GenerationId`、`generation.json` の SHA-256、完了日時だけを記録する。`generation.json`、keyring、データベースを既存の検証で通した後に、この印を書いて flush する。読み込み側は ID と digest が journal および世代 manifest と一致し、既存の `ReadGenerationAsync` / DB 検証も成功した場合だけ完了印を信用する。

パスワード、現在または新しい Recovery Code、復号鍵、archive の鍵、管理者ログイン、復旧理由、archive の内容や絶対パスは journal と完了印に書かない。既存の `KeyProtection` が作る keyring だけが鍵を保持し、コードは UI に返す短命な値のまま finally でゼロ化する。

## Restore の順序

`RestoreCoreAsync` の staging と検証、最終世代への rename、既存の `LocalWorkspaceManager` の commit 境界を残す。

1. lock 取得直後、最終 `GenerationId` を決め、`Preparing` journal を flush する。既存世代の置換なら、現用 pointer を `workspace.previous-{operationId}.json` として先に durable に書き、読み直して旧世代を検証する。これができなければ staging 作成前に失敗し、現用 pointer を変更しない。
2. `.restoring-{operationId}` に archive を展開し、既存の構造、暗号、schema、hash、DB 検証、管理者再設定を完了する。最後に完了印を flush してから、ディレクトリを `generations/{GenerationId}` へ rename する。
3. 最終ディレクトリをもう一度既存の generation 読み込みで検証してから、`Verified` journal を flush する。この時点では `workspace.json` を変えない。失敗時は旧世代を開ける。新規ルートでは workspace はまだ存在しない。
4. `workspace.pending-{operationId}.json` を新世代向けに flush し、`Publishing` journal を flush する。その後だけ既存の `File.Replace`（新規なら `File.Move`）で pointer を切り替える。切替後に `Published` journal を flush し、manager の既存 commit で candidate を attach する。
5. attach 後に journal と pending を消す。削除に失敗しても `Published` journal と完成印は残り、次回の `Open` は同じ新 pointer を検証して開ける。

Portable restore は手順 3 と 4 の間に、最小限の確認境界を置く。`Verified` candidate と新しい Recovery Code を UI に一度だけ渡し、利用者がコードを確認した後にだけ `Publishing` へ進む。これは全 restore 用の再開機構にはせず、portable の新規コード確認だけに限定する。確認前の cancel または強制終了では pointer を切り替えない。journal にコードはなく、再起動後は当該 verified 世代を自動公開しない。利用者は同じ archive から復旧をやり直すか、所有操作であることを確認した明示的な安全放棄を選ぶ。

## 起動時の判定

`OpenAsync` は lock の下で通常の `workspace.json` 読み込み前に journal を一件だけ確認する。journal のファイル名、相対パス、ID は root と `generations` 配下に制限し、壊れた journal を任意パスの削除や読み込みに使わない。

`Preparing` と `.restoring-*` は無視する。`Verified` で現用 pointer が旧世代を指す場合は旧世代を開く。最終世代は完成印と既存検証が通っていても、明示的な再試行または放棄まで開かない。これによりコピー途中や確認前 portable 世代を現用化しない。

`Publishing` または `Published` では、現用 pointer が完成印付きの新世代を指し既存検証が通れば新世代を開く。pointer が旧世代を指すなら旧世代を開き、切替を自動で再実行しない。pointer が壊れているか完成印のない新世代を指す一方、検証済みの `PreviousPointerFileName` がある場合は、その旧 pointer を新しい pending 経由で原子的に戻してから旧世代を開く。戻せなければ失敗として停止し、壊れた新世代を開かない。

新規 root には旧世代がない。journal があっても `workspace.json` が存在しないか、完成印付き新世代を指していなければ `Open` は「復旧の完了または放棄が必要」として停止する。ディレクトリ走査で verified 世代を見つけて自動公開しない。これは portable の新 Recovery Code が未確認のまま強制終了した場合にも同じであり、失われたコードを journal から再表示することはしない。

明示的な放棄は journal の `OperationId` と generation ID、完成印を照合してから、その操作が所有する pending/staging/final generation だけを対象にする。未知のフォルダーや旧世代は削除しない。再試行は既存 archive 入力から新しい操作 ID を作る。`Verified` 世代の pointer 切替を後から無条件に続ける API は追加しない。

## 最小テスト

1. 展開または検証前に中断する。`Preparing` と `.restoring-*` を残して再起動し、置換では旧世代が開き、新規 root では open が停止すること、staging を選択しないことを確認する。
2. 検証・完成印・最終 rename 後、pointer 切替前に中断する。`Verified` と旧 pointer を残して旧世代だけが開くことを確認する。portable のコード未確認ケースでは pointer がなく、journal と完成印に Recovery Code の文字列・byte 列がなく、再試行または明示放棄を要求することも確認する。
3. `File.Replace` の直前と直後に障害を注入する。直前は旧 pointer から旧世代、直後は完成印付き新 pointer から新世代へ再起動できることを確認する。さらに新 pointer が完成印なしを指すケースでは、検証済み旧 pointer に戻るか、新規 root なら停止し、不完全世代を開かないことを確認する。

この構成では commit 後に process が落ちても pointer と journal の組み合わせだけで安全な候補を決められる。archive を再展開して状態を推測する仕組みや、未知の作業ディレクトリを自動削除する仕組みは不要である。
