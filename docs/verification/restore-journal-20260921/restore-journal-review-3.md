# Restore journal critical review rev3

Task `restore-journal-review` revision 3。対象は `restore-journal-review-input-3.json` の固定14ファイルです。baselineは `febbc042ba46f3809088f8d5a05faf40ff55563f`、入力manifestのSHA-256は `AD2234BEFF6653BF113B0D5014E6B29665C2ECFEB9FAB043725610EFA142A2C0` です。最終差分に **findingはありません**。rev2のMediumは解消しています。

## 修正確認

- 場所: `src/Danka.NET.Infrastructure/Storage/WorkspaceBootstrap.RestoreJournal.cs:124-130`
- `AbandonRestoreAsync` は、退避pointerの内容を読む前に `workspace.previous-{NewGenerationId:N}.json` の存在を検出し、cleanupを拒否する。これにより、退避pointerの内容を現用へ手動rollbackし、元の正当なownerをactive journalとして再配置しても、以前公開済みの新世代を未公開候補として削除できない。
- 判定は既存のpointer走査に1条件を加えただけで、通常の未公開stage/final cleanup、現用・退避pointerの内容による参照保護、owner全内容一致、completionのoperation/generation一致を変えていない。rev2で示した反例を閉じる最小の修正です。
- `WorkspaceRestoreTests.Journal.cs:9-29` の回帰は、置換公開後の退避pointerを現用へ戻し、公開世代の正当なownerをjournalへ再配置する。retry拒否後に公開世代の全ファイルとrollback後の現用pointerが保持されることを検査しており、反例と防御を直接覆う。

## 証拠と未検証範囲

- `restore-journal-test-4.log`: 限定回帰1 test passed、0 warnings。SHA-256は `B620212C61AF19F028799C3802C57E0A2F95E61B579088CAA292EAFE9348A34F`。
- `restore-ack-ui-test-2.log`: dispatcher待機中とdialog開始後の取消2 tests passed、0 warnings。SHA-256は `C6A988F8D7F5E953C14DA3AE600B7614D3C48F37E6A6198062B45B2CF335842C`。待機中はdialogを開始せず、開始後はdialog Taskの終了まで待つ経路を補う。
- rev3の別process 3段階×fresh/replacement強制終了probeとWinUI全体buildはRootが実行中で、レビュー確定時点の結果には含めない。rev1実装の6経路成功は、rev3の実測証拠として再利用していない。
- このレビューではbuild/test/restore/native/Git操作を実行していない。実電源断、媒体切断、directory metadataのdurability、実WinUI dialogは未検証です。

## 固定入力

レビュー開始時と終了直前にmanifest記載の14ファイルが全件SHA-256一致した。製品差分は `WorkspaceBootstrap.RestoreJournal.cs` のsuffix一致拒否だけで、他13ファイルはrev2入力と一致する。レビュー中に入力ファイルは変更していない。
