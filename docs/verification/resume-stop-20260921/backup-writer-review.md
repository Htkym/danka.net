# backup-writer critical review rev1

結論: 固定11ファイルの範囲に High / Medium finding はありません。snapshot、共有鍵寿命、一時出力、全 archive 読み戻し、最終権限検査、no-overwrite の順序は既存契約を満たしています。

## Fixed target

- 指定 baseline: `b240da1bd70629f165bb303ceccac584a64add46` と Root 提示の11ファイル snapshot。Git 操作は禁止されているため revision は再取得せず、固定値として扱いました。
- 入力: `artifacts/fleet-mvp/resume-20260921/backup-writer-review-input.json`
- 入力 SHA-256: `CD856B46550BA005488CBB343A8F1868ABA0E24F7F8DD296F71EBA1C196B3098`
- 11ファイルの作業前 SHA-256 は入力マニフェストとすべて一致しました。比較元の完全な diff は指定されていないため、固定 revision の契約レビューです。

## Findings

なし。

## 確認した契約

- `WorkspaceProtectionService.cs:23-42` は準備前に session lease と DB 上の利用者状態・権限を確認し、staged archive 作成後に利用者状態を再読込します。`session.Commit` の同期 callback 内で cancellation を再確認してから `Complete` を呼ぶため、lock、role/status/security-version 変更、取消が最終名の作成前に反映されます。
- staged archive は `await using` で所有され、最終検査または rename が失敗すると dispose されます。補助実装 `OutputFileStore.cs:14-40,81-98` は同じディレクトリのランダムな `CreateNew` temp を開き、失敗・取消時に所有 handle から削除し、成功時も `File.Move(..., overwrite: false)` で既存の同名ファイルを置換しません。親ディレクトリの reparse point も準備時と昇格時に拒否します。
- `WorkspaceArchiveWriter.cs:24-113` の全作業は `LocalWorkspaceManager.UseWorkspaceAsync` の operation lease 内です。close は active operation の終了を待つため、snapshot と archive 作成中に共有 `DatasetKeys` が dispose/zero されません。返却される staged file は検証済み ciphertext だけで、workspace keys には依存しません。
- `WorkspaceSnapshot.CreateAsync` は SQLite backup API で committed DB/WAL の一貫した暗号 DB を作り、その copy から content sequence、audit sequence、全 AssetDescriptor、recovery ring を取得します。asset descriptor は immutable asset が確定した後だけ DB に現れる契約で、writer は全 registered asset を復号・hash 検証してから archive 作成へ進みます。
- backup は `BackupKey` のコピーで outer archive を暗号化し、DPAPI payload と recovery code 平文を含めず、recovery-wrapped dataset keys を header に保持します。database と各 encrypted asset は snapshot manifest の length/SHA-256 に対して再読込しながら照合されます。
- portable は既存 recovery code が現在の database/asset/backup keys をすべて開けることを fixed-time 比較で確認した後、独立した32-byte archive keyを生成し、DatasetId と ArchiveId に束縛して wrap します。元の dataset keys は portable header/body へ平文で渡りません。
- `ProtectedArchive.WriteAsync` 完了後、同じ stream、header、key で `ProtectedArchive.ReadAsync` を実行し、consumer が全 entry を `Stream.Null` まで読みます。container manifest、全 chunk AEAD、論理 file length/SHA-256、余分・欠落 entry の検証が完了するまで `StageStreamAsync` は staged output を返しません。その後に disk flush が行われます。
- `WorkspaceArchiveResult.BytesWritten` は検証対象 stream の長さ、SnapshotContentSequence は snapshot DB の値です。`dataset.json` は archive/dataset ID、作成時刻、アプリ・DB・map schema版、content/audit sequence、30表の件数・削除件数・状態、全 MapRevision、template versions、asset/database file hash、秘密除外一覧を持ちます。
- destination は完全修飾名、用途別拡張子、固定/ removable drive、現用 workspace 外を要求します。実体側の出力 store も存在する全親ディレクトリを検査するため、junction/symlink で現用 workspace へ迂回する経路は確認しませんでした。

## Existing evidence

- `artifacts/fleet-mvp/resume-20260921/backup-writer-test-1.log` は `ProtectedArchiveTests` と `WorkspaceArchiveWriterTests` の合計6件成功、警告0、3.9秒を記録しています。
- backup test は recovery code だけで DPAPI なしに header を開き、outer archive、暗号DB、全 registered asset、30表 metadata、raw Unicode を照合します。同名再実行が既存 file hash を維持し、temp を残さないことも確認します。
- final-auth test は archive の作成・読み戻し後、昇格直前に session を lock し、最終 file と temp file が残らず workspace が開いたままであることを確認します。

## Remaining limits

- この turn では build/test/native/Git/restore を実行していません。6件成功は Root の既存ログを確認した結果です。
- 固定テストには portable writer の end-to-end、台帳更新と backup 開始の競合、容量不足・媒体切断、role/status/security-version の DB 変更による最終拒否はありません。実装経路は確認しましたが、これらの障害注入結果は unverified です。
- PortableTableCodec の秘密除外・論理型修正は別 worker の作業で、この11ファイル snapshot には含まれません。writer は現在の codec を呼ぶため、その修正が回収・検証されるまでは portable 完全性を受け入れられません。既知の別 finding を writer の重複 finding にはしていません。
- `CompletenessStatus = "Complete"` は作成した snapshot に対する出力集合の意味です。full restore、隔離再構成、別PC復旧、scheduler、保持世代、MaintenanceRun/UI は未実装または未検証であり、今回の writer 成功から完了とは判断していません。
- root の統合 build と停止メモ、新しい map 修正はレビュー範囲外です。固定11ファイルまたは archive 契約を変更した場合は再レビューが必要です。

## Commands

`Get-Content`、`rg`、`Get-FileHash` による読み取りは exit code 0 でした。補助的な複合 PowerShell 読取り1件は構文エラーで、必要な対象は別の正常な読取り結果から確認済みです。同じ失敗原因は再試行していません。ソース、テスト、設定は変更していません。
