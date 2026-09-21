# map-portable critical review rev1

結論: Medium finding が1件あります。Portable の2指摘と、Map の画像取込結果保持・全背景確認後の同一性再検査は修正されています。Map の保存不確定中の編集停止は、背景編集 API の境界に抜けがあります。

## Fixed target

- 指定 baseline: `b61473c5b9611aa2204f59275e467b5eedde37a3`。Git 操作は禁止されているため revision は再取得せず、固定値として扱いました。
- 入力: `artifacts/fleet-mvp/resume-full-20260921/map-portable-input.json`
- 入力 SHA-256: `04EB03B2142439E64AEC53F5B171E81E0DCFB838402E3C5036614F6AE87C0E6F`
- 固定8ファイルの作業前 SHA-256 は入力マニフェストとすべて一致しました。比較元の完全な diff は指定されていないため、既知指摘に対する固定 revision の契約レビューです。

## Finding

### Medium: 保存不確定中でも背景編集 API が draft を変更できる

- 場所: `src/Danka.NET.Presentation/Maps/MapEditor.Media.cs:74-88,160-198`、関連状態 `src/Danka.NET.Presentation/Maps/MapEditor.cs:102-105,165-181,525-540`
- 期待: save の commit 結果を読み直せず `saveRequiresConfirmation` が立った後は、同一の `SaveMapDraft` を再送するか、利用者が明示的に draft を破棄して再読込するまで、保存対象の入力を変更できないこと。
- 実際: `CanEditDraft` は `!saveRequiresConfirmation` を含みますが、`TryUpdateBackgroundTransform`、`ImportBackgroundAsync`、`SetBackgroundAsync` は `CanEditDraft` ではなく `IsEditableDraft()` だけを検査します。したがって pending save 中でも背景の倍率・位置、取込、削除を ViewModel API から変更できます。
- 再現条件: 保存 command を commit させた後の `ReloadAfterMutationAsync` を失敗させ、`HasPendingSave == true` のままにします。そこで `TryUpdateBackgroundTransform` を直接呼ぶか `RemoveVisitorBackgroundAsync` を呼ぶと成功して `MapDraftInput` が変わります。次の `SaveAsync` では `GetSaveRequest` の同一性比較が失敗し、`SAVE_CONFIRMATION_REQUIRED` となるため、元の OperationId/request を再送できず、利用者は新しい入力を含めて破棄するしかありません。
- 影響: server 側 commit の重複は防ぎますが、保存結果が不確かな経路で、修正目的だった「入力を凍結して同一操作を再試行する」回復手段を失います。データ破壊ではないものの、利用者入力を捨てないと確認状態を解消できないため Medium とします。
- 既存の防御: `MapEditorView.xaml:44-51,68,73` は該当 UI を `CanEditDraft` で無効化し、通常の単一入力操作では到達しにくくしています。しかし ViewModel の public API は受理し、無効化通知と既に queued された UI event、テスト・別 host の呼出しに対する契約防御にはなりません。Root が別 worker で進める3障害経路テストは、この固定 snapshot では未確認です。

## 修正を確認した範囲

### Map image import

- `MapEditor.Media.cs:160-190,215-274` は画像選択直後、送信前に owner/document/revision/layer、同じ OperationId、file name、kind、bytes を `PendingImageImport` へ固定します。commit 後に応答を失った場合は同じ request を再送し、operation receipt の idempotency を利用できます。
- result を受け取った場合は `Apply` より先に保持し、元 bytes を zero 化します。lease/activation がその後失効しても result は残り、同じ owner/document/revision/layer で再実行すると asset を重複作成せず背景へ適用します。明示 discard/reset は pending bytes/result を破棄します。
- `SaveCoreAsync` は unresolved image import を拒否するため、asset result を draft に適用しないまま保存する経路はありません。

### Save uncertainty and discard

- `MapEditor.cs:165-181,525-540` は送信前に `pendingSave` を作り、結果が不確かな失敗では保持します。入力が一致する再試行だけ同じ request/OperationId を返します。確定的な初回 `UseCaseException` だけ pending を解除します。
- `CanEditDraft` と `CanCreateDraft` は pending 中 false になり、XAML は主要な保存対象入力を無効化します。warning と「入力を破棄して再読み込み」操作も表示されます。Finding の背景 API を除けば、shape/canvas/link/verify command は `CanEditDraft` を確認します。
- discard は共通 `CanLeaveAsync` の明示確認を通り、`Reset` で pending save/image import を消した後に server 状態を再読込します。

### Visitor background approval

- `WorkspaceFileInteraction.cs:16-43` は確認対象 PNG を pixel width/height で全体表示し、fit、原寸、zoom、scroll を提供します。primary action も「全画像を確認して承認」と明示しています。
- `MapEditor.Media.cs:102-121` は確認前に document/revision/revision number と visitor `MapBackgroundInput` を固定し、確認後に同じ draft、同じ revision、同じ asset/scale/offset、未承認、未変更であることを再検査します。その後に session を再確認して approval command を送ります。
- asset は immutable encrypted store から ID/hash で読み、Application の approve 側も current revision、asset kind、metadata policy、origin、plaintext hash と placement digest を再検査します。同じ ID の内容差替えで確認画像と承認対象をずらす経路は確認しませんでした。

### Portable audit redaction

- `PortableTableCodec.cs:225-253,338-373` は `AuditEvent.BeforeAfterJson` だけを JSON として解析し、6つの認証列名を大小文字を区別せず、object/array の全階層で除去します。それ以外の property/value は JSON 型のまま再構成し、DB列には redacted JSON text を保存します。
- business text の値に `CredentialHash` 等の単語が含まれるだけでは削除しません。テストは nested object/array、大小文字違い、業務用 raw text、AuditEvent の sequence/ID/action/time を照合します。schema manifest に AppUser と audit JSON の除外項目も記録します。

### Portable logical types

- `PortableTableCodec.cs:309-336,419-439` は手書きの列名推測ではなく EF model の CLR property と physical table/column metadata から Guid/nullable Guid、DateTimeOffset/nullable DateTimeOffset を列挙します。owned HistoricalDate の検証者 ID・検証時刻も同じ physical table に対応します。
- import は Guid を non-empty、uppercase canonical `D`、DateTimeOffset を canonical `O` かつ UTC offset zero に限定し、SQLite INSERT 前に `InvalidDataException` とします。通常 TEXT の raw business value は変更しません。
- `PortableTableCodecTests.cs:130-200` は malformed/lowercase Guid、非時刻 text、owned UTC時刻を検査し、正常値の physical text が往復後も一致することを確認します。

## Existing evidence and limits

- `docs/verification/resume-stop-20260921/portable-repair-test-2.log` は固定 source snapshot と一致する PortableTableCodecTests 3件成功・警告0を記録しています。`portable-repair-test-1.log` の2成功/1失敗は logical metadata 修正途中の旧実行で、最終判定には使っていません。
- `docs/verification/resume-stop-20260921/map-repair-winui-build-1.log` は同じ固定 source hashes に対する Release/win-x64 8 projects、0 errors、0 warningsを記録しています。
- この reviewer は build/test/restore/native/Git を実行していません。Map の commit-success/reload-failure、commit-unknown/retry、確認中 source change の3障害経路は別 worker の結果待ちです。WinUI の実画像 zoom/scroll、pointer/keyboard/multi-input と pending save の競合も未検証です。
- Portable の全30表実データ往復、隔離 restore、旧版 compatibility はこの8ファイルの修正証明に含まれません。Root の Restore 作業と混同していません。
- Finding 修正後は背景 transform/import/remove を pending save 中に直接呼ぶ regression testを加え、3障害経路と同じ固定 revision で再レビューしてください。

## Commands

`Get-Content`、`rg`、`Get-FileHash` による読み取りは exit code 0 でした。Windows wildcard をそのまま渡した補助 `rg` 2件は path syntax error となり、必要な対象は `-g` と明示ファイルによる正常な読取りで確認しました。同じ失敗原因は再試行していません。入力8ファイル、ソース、テスト、設定は変更していません。
