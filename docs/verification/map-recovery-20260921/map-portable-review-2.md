# map-portable critical review rev2

結論: findings はありません。rev1 の保存不確定中に背景を変更できる Medium finding は解消しています。Restore の新機能は別 review のため対象外です。

## Fixed target

- 指定 baseline: `b61473c5b9611aa2204f59275e467b5eedde37a3` と Root 提示の rev2 snapshot。Git 操作は禁止されているため revision は再取得せず、固定値として扱いました。
- 入力: `artifacts/fleet-mvp/resume-full-20260921/map-portable-input-2.json`
- 入力 SHA-256: `87BE3D4B1DF393F789FE2D5DE3C92A449DD7B72FC255B414B83F495BBA00D615`
- 固定8ファイルの作業前 SHA-256 は入力マニフェストとすべて一致しました。rev1 から製品変更された固定ファイルは `PortableTableCodec.cs` と `MapEditor.Media.cs` です。

## Findings

なし。

## 修正確認

### Pending save guard

- `MapEditor.Media.cs:212` の共通 `IsEditableDraft()` は `IsEditing && !saveRequiresConfirmation && Draft` となりました。
- 背景 transform は `MapEditor.Media.cs:74-88`、画像 import は `160-190`、背景 remove/set は `193-198` でこの共通 guard を通ります。pending image result の document/revision/owner/layer 照合と再適用も `215-216` で同じ guard を通ります。
- したがって save commit 後の reload failure で `saveRequiresConfirmation` が立つと、rev1 の反例だった transform/import/remove の直接呼出しは draft を変更しません。元の `pendingSave` と現在入力の同一性を維持し、同じ request/OperationId の再送か、明示 discard だけで解消できます。
- approval の確認前後も同じ guard を使うため、pending save 中に背景承認へ進む経路はありません。XAML の `CanEditDraft` 無効化と ViewModel の状態境界が一致しました。

### Portable logical row validation

- `PortableTableCodec.cs:101-114` の `ValidateLogicalRowsAsync` は既存の固定30テーブル schema を読み、EF model metadata が Guid/DateTimeOffset と判定した physical columns だけを SELECT します。table/column 名は固定 schema から取得するため、値を SQL 文字列へ連結しません。
- 全行の non-null 値を、import と同じ `ValidateLogicalText` へ渡します。Guid は non-empty uppercase canonical `D`、DateTimeOffset は canonical `O` かつ UTC offset zero です。nullable 列の null は許可し、通常 TEXT の業務原文には触れません。
- 新しい走査は import の `ReadJsonValue` 経路を変更せず、既存 import の reject/preserve 挙動を維持します。reader の非同期 row 読込みは cancellation token を受け、各 table の reader/command は順に dispose されます。
- この helper を restore validation が呼ぶことは確認しましたが、restore の順序、隔離 DB、切替、失敗時 cleanup は今回のレビュー範囲に含めていません。

## Evidence and limits

- `map-regression-test-2.log` は3件中2件成功し、import の旧期待値2に対して実際1だった1件だけが失敗しました。現在のテスト source は、commit result を Apply 前に保持した場合は再送 lookup が増えないため1件を期待する形へ修正されています。`map-regression-test-3.log` はその1件を再実行して成功、警告0、5.2秒です。2つのログを合わせて3障害経路の成功を確認しました。
- `map-regression-test-1.log` はテストコードの compile/analyzer error で、製品 failure の最終証拠には使っていません。
- WinUI の実画像 zoom/scroll と native pointer/keyboard/multi-input は unverified です。
- `ValidateLogicalRowsAsync` 自体を直接壊れた backup DBへ適用する Restore test は別 task の証拠待ちです。既存 Portable 3テスト成功は import/redaction の証拠で、新 helper の全表走査を実行した証拠ではありません。
- この reviewer は build/test/restore/native/Git を実行していません。固定8ファイルまたは共通 guard/metadata validation を再変更した場合は再レビューが必要です。

## Commands

`Get-Content`、`rg`、`Get-FileHash` による読み取りは exit code 0 でした。入力8ファイル、ソース、テスト、設定は変更していません。
