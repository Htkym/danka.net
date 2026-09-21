# Maintenance service critical review rev1

Task `maintenance-service-review` revision 1。対象は `service-review-input-1.json` の固定26ファイルです。baselineは `a37cac02dfdc2c52e204ac40fe7644411e4d7563`、入力manifestのSHA-256は `3214F264455CA06751AF7DD82F3DBFA9B46337C03A298D28748152F59EABDA65` です。結論は **Medium 1件** です。

## Finding

### Medium: 出力公開後に履歴commitが失敗すると、有効なファイルが失敗履歴のまま残る

- 場所: `src/Danka.NET.Application/Storage/WorkspaceProtectionService.cs:54-70`、`src/Danka.NET.Application/Storage/WorkspaceProtectionService.Automatic.cs:37-61`、`src/Danka.NET.Infrastructure/Storage/WorkspaceArchiveWriter.cs:184-188`。実際の不可逆境界は既存 `OutputFileStore.StagedOutput.Complete` のtargetへのrenameです。
- 反例: manualまたはautomatic backupでarchive検証まで成功させる。`staged.Complete()` が一意なtargetへrenameした直後、`CommitMaintenance` のSQLite書込みまたはtransaction commitを、容量不足、I/O障害、constraint障害などで失敗させる。targetはすでに公開され、`StagedArchive.DisposeAsync` でも削除されない。catchは`RecordFailureAsync`を呼ぶため、再書込みが成功すればrunは`Failed`、失敗すれば`Running`のまま次回起動時に`Interrupted`になる。automaticは`Failed`を返し、manualは例外を返す。
- 影響: 利用者には失敗と通知される一方、検証済みarchiveが保存先に残る。automatic retentionは`Succeeded`かつ`OutputReference != null`のrunだけを候補にするため、このファイルは以後の保持件数整理にも入らず、定期実行のたびに孤児が蓄積し得る。既存ファイルを上書きしない防御と取消後のDB記録は保たれるが、副作用と履歴の対応が崩れる。
- 防御: 既存のDELETE権限付きstaging handleをDB commit成功まで保持し、targetへのrename後も履歴commit例外なら同じ所有handleでtargetを回収する。履歴commit成功後だけ出力をacceptしてhandleを閉じる。旧targetはCreateNewとno-overwrite renameで保護されているため、回収対象をこの操作が作ったファイルへ限定できる。process killで残った未確定fileを推測で成功扱いする仕組みは、この例外修復には不要です。
- 実証区分: 固定sourceの制御フローと既存`OutputFileStore`契約から確認した静的反例です。禁止条件に従い、DB障害注入やファイル生成は実行していません。

## 確認できた防御

- manual backup/exportは開始前と公開直前に、同じsession leaseとDBから再読した利用者状態で権限を確認する。失効、role変更、security version変更、取消ではstaged outputを公開しない。
- automatic backupは`Startup`と`Scheduled`だけを受け、interactive sessionを偽装せず、管理者が保存した固定directoryとintervalを使う。singleton gateがmanual/config/automaticを直列化し、完了前には設定Revisionも再確認する。
- maintenance専用commitは追加・更新された`MaintenanceRun`と追加`AuditEvent`以外を拒否し、`DatasetMetadata.ContentChangeSequence`を増やさない。設定保存は通常の`WorkspaceExecutor`、receipt、変更前後audit、設定Revision競合検査を通るため、設定変更だけはContentSequenceを進める。
- 失敗runも開始時刻を残すため、次のpollが直ちに再実行を繰り返さず、設定intervalまで待つ。保持処理の失敗は成功archiveを失敗扱いに変えず、warningをrunへ記録する。
- MainWindowは未open中を2秒、open後を1分でpollする。終了時はloopをcancelしてTask終了を待ってからnavigationとroot service providerをdisposeする。`LocalWorkspaceManager`は開始済みtransaction/archive workspace leaseが全てreleaseされるまで鍵とworkspace lockを解放しない。
- restoreは成功した世代内にRestoreまたはPortableImportの成功`MaintenanceRun`を追加し、従来どおり管理者resetなどの復旧変更と一緒にContentSequenceを進める。

## 証拠と未検証範囲

- Root作成中の`WorkspaceMaintenanceTests`は、System実行、権限分離、ContentSequence不変、interval待機、旧backup保持、maintenance commit guardを対象にしている。レビュー確定時点では未実行であり、成功証拠として扱わない。
- retention portの製品実装と保全UIは別worktreeで進行中で、固定入力に含まれない。`IWorkspaceArchiveWriter.PruneAutomaticBackupsAsync`の具体実装が未回収である点は既知の統合途中であり、このservice実装のfindingには数えていない。
- build、test、restore、native、Git操作は実行していない。DB commit障害、容量不足、媒体切断、process kill、実際のWinUI終了操作、長時間実行中のdrainは未実測です。

## 固定入力

レビュー開始時と終了直前にmanifest記載の26ファイルが全件SHA-256一致した。レビュー中に入力ファイルは変更していない。
