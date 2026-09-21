# Protection UI critical review rev2

対象は `protection-ui-review-input-2.json` の固定14ファイルです。入力manifestのSHA-256は `260509C7DE32553A0E935FA07CA952EBA9F6199F4CEEB2C36A23A9B8FAE198A0` です。**新たなHigh / Medium / Low findingはありません。** rev1の2件は解消しています。

## 解消確認

- `WorkspaceViewModel.CreateWorkspaceAsync` は入力検証、作成失敗、回復コードdialogの確認拒否・例外、取消、成功の全経路を覆う `finally` で `SetupPassword` と確認欄を空にする。
- `WorkspaceViewModel.SignInAsync` は認証失敗、利用者切替確認の中止、取消、成功の全経路を覆う `finally` で `LoginPassword` を空にする。
- `OnDeactivatedAsync` はrestore用資格情報に加え、login/setupの3項目を空にする。一方、作成・復旧後の唯一の未確認copyである `_pendingRecoveryCode` は消さず、ackまでの再表示と終了拒否を維持する。
- `ProtectionEditorView` の回復コードPasswordBoxは `PasswordChanged` から `ProtectionEditor.RecordActivity()` へ接続した。sessionが有効なら自動ロック時刻を更新し、lock後のprogrammatic clearではsessionがないため再開しない。
- 可搬出力の確認前後に回復コードが変わった場合の拒否、操作終了時のcode clear、session lease取消、Application層の準備前／final promotion前の権限再検査は維持されている。

## 接続確認

- archive/folder/save picker、復旧・backup・portable request、Zendiator handler scan、ProtectionEditorのDI、DataTemplateとselectorは実呼出し経路で接続される。
- backup/portableのbutton表示はAdministratorに限定され、commandを直接呼んでもApplicationのpermission検査でEditor/Viewerを拒否する。
- recovery code dialogの表示失敗・後回しではpending codeを保持する。`MainWindow.OnClosing` は `CanLeaveAsync` から再確認し、ackできなければwindowを閉じない。
- save picker後も完全修飾path、拡張子、現用root外、固定／removable drive、既存fileなしを再検査する。外部出力はstage後、確定直前のsession検査を通過した場合だけ非上書きでfinal名へ移す。

## 証拠と未検証範囲

- `protection-ui-test-2.log`: 3 tests passed、0 warnings。SHA-256は `6A4E01B2B17BBDBF546CCDD5C7555C9074DD8B849397251E935A36900CEE0231`。失敗Create/SignInとdeactivationのsecret clear、pending recovery code、backup/portable作成、確認拒否、非Administrator拒否、復旧後ackを検査する。
- rev1 native実行は、架空workspace作成、login、保全tab、FileSavePicker、659,348-byte backup保存、正常終了exit 0まで実施済み。`protection-native-saved.png`（SHA-256 `D176784BBB84F7E72F2F1C9DCB568AC985EB53C9A9343C9BC08D9C89DCA72CE0`）で「バックアップを保存しました」を確認した。
- 上記native証拠と `protection-ui-build-1.log` はrev1時点である。rev2で追加した `PasswordChanged="OnPasswordChanged"` を含むWinUI 8-project build結果とnative自動ロック活動確認は、レビュー時点で提示されていない。
- このレビューではbuild/test/native/Git操作を実行していない。実picker/dialog、window close、スクリーンリーダー、実時間の自動lock、Windows実機のportable/restoreは未検証。
- 復旧journal、full 30-table fixture、scheduler、保持設定、管理者交代をこの部分UIの合格とは扱わない。

## 固定入力

レビュー開始時にmanifest記載の14ファイルが全件SHA-256一致した。レビュー中に入力ファイルは変更していない。
