# Maintenance service critical review rev4

Task `maintenance-service-review` revision 4。対象は `service-review-input-4.json` の固定32ファイルです。baselineは `a37cac02dfdc2c52e204ac40fe7644411e4d7563`、入力manifestのSHA-256は `DCFAADDF32AA0B462D9196A57973E84180B1245D4BD30C2DAFC3301AAEDB0BBD` です。限定差分に **findingはありません**。

## 修正確認

- 場所: `src/Danka.NET.UI.WinUI/MainWindow.xaml.cs:98-131`
- Zendiatorの生成登録は既定`ServiceLifetime.Scoped`である。従来のroot providerからの`IZendiator`解決は`ValidateScopes=true`で失敗し、loop Taskをfaultさせていた。修正版は`MonitorBackupsAsync`の寿命に一つの`AsyncServiceScope`を作り、そのscoped providerから`IZendiator`を解決するため、既定登録と一致する。
- scopeはloop methodの外周にある`await using`で所有される。各`SendAsync`を逐次awaitし、終了時はMainWindowがtokenをcancelして`_backupTask`をawaitする。開始済みoperationが戻り、loopが取消を処理し、scopeが非同期破棄された後にだけnavigation、host、root providerを破棄する。scoped mediatorやhandlerが実行中のままrootを破棄する経路はない。
- cancellationがoperation開始前なら`Task.Run`または`SendAsync`が取消を返し、開始後ならそのTaskを最後まで追跡する。operationが公開境界後に取消を無視して履歴を確定する場合も、loopはその完了を待ってからscopeを破棄する。既存の`LocalWorkspaceManager` drainと競合しない。
- 終了確認や後続処理が失敗してwindowを維持する場合は、完了済みloopに対して`StartBackupLoop`が新しいscopeを作る。終了取消で破棄済みのscopeを再利用しない。
- rev3固定入力との差分は`MainWindow.xaml.cs`だけであり、backup service、retention、UI editor、root service登録は変えていない。

## 証拠と未検証範囲

- Zendiator source `SourceEmitter.Registration.cs:129-136` は引数なし`AddZendiator`がScopedを選ぶ。`ZendiatorConfiguration.cs:15,34-41`も既定lifetimeをScopedと定義する。これは参照元のread-only確認であり、固定32ファイルには含まれない。
- Rootの旧native runでは、root providerからのscoped解決失敗によりstatusが初期値のまま、終了時にfaulted monitorをawaitして終了エラーになったことを確認している。`native-run-1.txt`のSHA-256は `6B5C49B55940D09B7841E2BA7BC64B265E8E6D436E0CABE80CC6C77A3E238FB4`。
- 修正版native runはRelease x64 buildが0 errors、0 warningsで、workspace open後、login前の00:28とlock中の00:29にautomatic backupが成功し、保持1件のfile名が更新された。InfoBarの最終成功表示、設定・履歴の再読込みもRootが確認した。PID 48492は通常Close後にattached sessionがexit 0で終了した。`native-run-2.log`のSHA-256は `0F85A28E016706E28FD91975BB75E3ADD958319F39A5206D7EA0D61914ED33A6`。このログはbuildと起動までで、UI状態とexitはRootの実操作報告と画像による。
- loop取消中の長時間I/O、媒体切断、root provider破棄自体の例外は未実測です。
- このレビュー担当はbuild、test、restore、native、Git操作を実行していない。

## 固定入力

レビュー開始時と終了直前にmanifest記載の32ファイルが全件SHA-256一致した。レビュー中に入力ファイルは変更していない。
