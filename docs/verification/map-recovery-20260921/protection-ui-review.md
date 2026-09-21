# Protection UI critical review rev1

対象は `protection-ui-review-input.json` の固定14ファイルです。baselineは `b61473c5b9611aa2204f59275e467b5eedde37a3`、入力manifestのSHA-256は `49FA06880845A4ECED2280956512E4A3DBF08C97CB2D5F25B717B12E65AF64D5` です。結論は **Medium 1件、Low 1件** です。

## Findings

### Medium: 失敗した認証と画面非活性化で、入力パスワードがlive ViewModelに残る

- 場所: `src/Danka.NET.Presentation/WorkspaceViewModel.cs:127-134,218-233,273-312`
- 復現: ログイン画面で誤ったパスワードを入力し、ログインする。`SendAsync(SignIn)` が例外になるため、成功後にしか実行されないline 285の `LoginPassword = string.Empty` へ到達せず、`LoginPassword`とPasswordBoxに入力値が残る。新規作成でも、作成失敗時はline 231へ到達せず、`SetupPassword`と確認欄が残る。画面を非活性化しても `OnDeactivatedAsync` はrestore用の4項目だけを消し、これら3項目を消さない。
- 実害: 失敗後や画面の非活性期間にも、再利用されるViewModelとUI controlが平文資格情報への参照を保持する。画面再表示、診断時のobject inspection、同一プロセス内の誤参照に秘密を残す時間が長くなる。
- 防御: `SignInAsync` と新規作成の試行後は、成功・失敗・取消を問わず入力パスワードを `finally` で空にする。`OnDeactivatedAsync` でもsetup/login/restoreの入力資格情報を一括して空にする。`_pendingRecoveryCode` は復旧不能を防ぐ唯一の未確認copyなので、この一括消去に含めず、ackまたは終了拒否の現契約を維持する。

### Low: 可搬回復コードの入力が自動ロックの活動記録へ接続されていない

- 場所: `src/Danka.NET.UI.WinUI/ProtectionEditorView.xaml:27`、`src/Danka.NET.UI.WinUI/ProtectionEditorView.xaml.cs:6-16`。支援実装の `src/Danka.NET.Presentation/WorkspaceEditor.cs:57` には `RecordActivity` があるが、このviewは呼ばない。
- 復現: 自動ロック期限の直前に可搬回復コードを入力し続ける。他の主要入力はchange eventから活動を記録するが、このPasswordBoxには `PasswordChanged` がないため、timerは入力中でもセッションを失効する。lease取消により出力は安全に停止し、入力値はclearされるが、利用者の現在操作をidleと扱う。
- 実害: 秘密や未確定出力は漏れないが、長い回復コードの入力・確認中に突然ロックし、入力をやり直すことがある。
- 防御: PasswordBoxの `PasswordChanged` をview code-behindの `ViewModel.RecordActivity()` へ接続する。ロック後のcode消去とApplication層の権限再検査はそのまま維持する。

## 確認できた接続と防御

- 復旧画面はarchive picker、置換資格情報、確認dialogから `RestoreWorkspace` requestへ実際に接続する。成功結果の回復コードは表示前に `_pendingRecoveryCode` へ保持する。dialog失敗・「あとで記録する」では消さず、再表示buttonを残す。`MainWindow.OnClosing` は `CanLeaveAsync` を通し、ackできなければ終了を拒否する。
- restore入力の回復コード、新旧管理者パスワードは、復旧commandの成功・失敗・取消後に `finally` でUI propertyから除去する。
- ProtectionEditorは表示上Administratorだけを有効化し、command本体では `BackupOrRestore` / `PortableExportOrImport` leaseを取得する。Applicationの `WorkspaceProtectionService` が準備前とfinal promotion直前にDB上の利用者状態と権限を再検査するため、lock・役割変更・利用停止後に未確定出力を確定しない。
- 可搬出力は個人情報持出し確認後だけ `PersonalDataExportConfirmed=true` を渡す。確認・picker待機中に回復コードが変われば拒否し、操作終了時には成功・失敗・取消を問わず入力propertyを空にする。
- WinUI save pickerは `.dankabackup` / `.dankaexport` を選択でき、request handlerは実際の `WorkspaceProtectionService` へ到達する。Application/Infrastructureは完全修飾path、拡張子、保存先、既存file、session final権限を再検査し、既存fileを上書きしない。
- DIはApplication assemblyのhandler scan、`IWorkspaceFileInteraction`、ProtectionEditor、DataTemplate、selectorまで接続されている。

## 証拠と未検証範囲

- `protection-ui-build-1.log`: 8 projects、0 errors、0 warnings。logのSHA-256は `BF102C0D5FEB815D7418C2655030684C91B9D39B1F57A1F907E73EA721141EE5`。
- このレビューではbuild/test/native/Git操作を実行していない。別workerのUI 2 tests logはレビュー時点で提示されていない。
- 実WinUI picker/dialog、window close、実際の自動ロック時刻、キーボード・スクリーンリーダー、Windows実機は未検証。復旧bootstrap固定9ファイルとT-SAFE-13 journalは今回の対象外。
- 自動backup scheduler、保持設定・世代表示、管理者交代など、未実装のS10全体をこの部分UIの合格とは扱わない。

## 固定入力

レビュー開始時にmanifest記載の14ファイルが全件SHA-256一致した。レビュー中に入力ファイルは変更していない。
