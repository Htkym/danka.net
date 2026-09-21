# Maintenance service critical review rev2

Task `maintenance-service-review` revision 2。対象は `service-review-input-2.json` の固定32ファイルです。baselineは `a37cac02dfdc2c52e204ac40fe7644411e4d7563`、入力manifestのSHA-256は `1CCC56C120D273924DD1B92E7C8E1F6F678BC3C796AD6A878B4A9D4E981396CC` です。結論は **Medium 1件** です。rev1のMediumは解消しています。

## Finding

### Medium: 欠損した記録が保持枠を消費し、有効な旧バックアップを削除する

- 場所: `src/Danka.NET.Infrastructure/Storage/WorkspaceArchiveWriter.Retention.cs:33-58`
- 反例: 保持件数を2とし、今回作成したnewest Nは有効、直前の成功run Pは外部削除などでfileが欠損、さらに古いrun Oは有効な状態にする。実装はN以外を記録時刻で並べ、実在確認より先に`Skip(retainedCount - 1)`するため、欠損したPが保持枠を消費する。Oはdiscard側で認証後に削除され、実在するbackupはNだけになる。Pは検査対象にならないので`DeletedRunIds`にも入らず、OutputReferenceも残る。保持件数10でも直近9記録が欠損していれば、より古い有効世代を全て削除してNだけにできる。
- 期待との差: 保持件数は、成功記録の行数ではなく、実在して暗号認証できるbackupの数を保護する必要がある。最新fileを先に認証する防御だけでは、保持枠内の欠損・破損・アクセス不能を補えない。
- 影響: primary workspaceとnewest backupは残るが、利用者が設定した冗長数を下回るまで正常な旧backupを削除する。媒体障害や外部整理で一部fileを失った直後に、残った回復世代まで減らすためMediumとした。
- 防御: 削除前にnewestと保持枠の各候補を実在・完全認証し、保持対象はopen handleで変更・削除から保護する。保持枠側がmissingならそのIDだけを結果へ含め、その回は旧世代を削除しない。DBが欠損参照を消した次の実行で候補を再選択すればよい。corruptまたはaccess不能も、その回は削除を止めてwarningを返す。この限定された二段階で足り、汎用ファイル索引は不要です。
- 実証区分: 固定sourceの選択順から確認した静的反例です。既存retention試験のmissing runはdiscard側であり、保持枠欠損を覆っていません。禁止条件に従い、追加のファイル削除試験は実行していません。

## 確認できた修正と防御

- rev1の出力と履歴の不一致は解消した。`Complete(Action persist)`は一意なtargetへrenameした後も既存DELETE handleを保持し、成功履歴commitが返った場合だけacceptする。callback例外では`await using`のdisposeが同じ所有handleへdelete dispositionを設定するため、旧fileに触れずmanual/automaticの新規fileだけを回収する。
- retentionは設定directoryを正規化し、workspace配下、UNC、非fixed/removable drive、存在しないdirectory、親を含むreparse pointを拒否する。候補は成功したautomatic backup、期待するdataset/run名と正規化OutputReferenceの完全一致に限定する。file自身は`OPEN_REPARSE_POINT`で開き、directory/reparseを拒否し、headerと全archiveを認証してから同じDELETE handleで削除する。newestは先に認証し、処理中はhandleを保持する。
- retentionの取消と部分失敗は、完了した削除IDだけを返す。serviceは各runの種別・契機・状態を再確認してOutputReferenceをnullにし、成功したnewestを失敗へ戻さずwarningを記録する。
- ProtectionEditorは設定、履歴、manual backup、portable exportを管理者だけに公開し、service側も権限を再検査する。未確定保存は同じOperationIdと入力を保持し、retry中のUseCaseExceptionでもpendingを捨てない。異なる利用者へ切り替えると設定draft、保存先、履歴を消去し、同じ利用者のlock/unlockではdraftを保持する。回復コードは終了・deactivationで消去する。
- UI既定保持件数はdomain既定値と同じ10。間隔1..1440、保持1..1000、理由必須をUIとApplicationの両方で検査する。

## 証拠と未検証範囲

- `backend-test-3.log`: 6 tests passed、0 warnings。SHA-256は `ED2FD7EC43E407CCE11F3FCFA5CAC5E289FBD7E361420BC7964E17D19D7DEC21`。System実行、権限分離、ContentSequence、失敗間隔、maintenance guard、履歴persist失敗時のmanual/automatic新規file回収を含む限定集合です。
- `backend-test-2.log`: 初回は9 passed、1 failed、0 warnings。SHA-256は `A37FAEEE42A48916F355A441B4ECCFFD5A961F0D64AC30D6871F4E78C84BBE0C`。retentionの既存3経路は成功した。失敗はviewer login自体がContentSequenceを増やす既存挙動を、fixtureがmaintenance増分として比較した誤assertです。製品のmaintenance commit変更ではなく、修正後の限定結果を上記test-3で確認しています。
- `ui-test-1.log`: 2 tests passed、0 warnings。SHA-256は `7A2DB98E86CE21B31D6BF7D091B630821A5DB0D9FA397C33EC133C468BA21016`。未確定保存retry、lock中draft保持、別利用者への非公開、既存manual/portable経路を確認する。
- `winui-build-1.log`: 8 projects、0 errors、0 warnings。SHA-256は `E8DDEAAD338D7193B8AF5AF58519970F75ADE791ABFFA6B43D2522E979FC8275`。
- このレビューではbuild、test、restore、native、Git操作を実行していない。Rootのnative UI確認は実行中で、固定版の証拠に含めない。DB commitの曖昧なOS障害、process kill、実電源断、媒体切断、長時間実行中の終了drainは未実測です。

## 固定入力

レビュー開始時と終了直前にmanifest記載の32ファイルが全件SHA-256一致した。レビュー中に入力ファイルは変更していない。
