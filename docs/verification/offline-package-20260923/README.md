# x64 オフライン試験パッケージ

2026-09-23時点の準備記録。以下の作成・導入・更新はまだ実行していない。`win-x64.pubxml`は.NETとWindows App SDKの両方を自己完結で発行する。試験用のPFX、CER、MSIXと操作ログは`artifacts/fleet-mvp/package-trial/`に置き、PFXは配布・commitしない。

Rootが順に確認する手順:

1. `dotnet publish src/Danka.NET.UI.WinUI/Danka.NET.UI.WinUI.csproj -c Release -r win-x64 --self-contained true -p:Platform=x64 -p:PublishProfile=win-x64 -p:PublishDir=D:/gitroot/danka.net/artifacts/fleet-mvp/package-trial/publish/`。出力の`coreclr.dll`、Windows App SDKの同梱ファイル、生成済み`AppxManifest.xml`を確認する。生成済みmanifestに外部`Microsoft.WindowsAppRuntime`依存が残る場合はここで止める。元の`Package.appxmanifest`を生成済みmanifestの代わりにパッケージへ入れない。
2. `winapp cert generate --manifest src/Danka.NET.UI.WinUI/Package.appxmanifest --output artifacts/fleet-mvp/package-trial/trial.pfx --export-cer`で試験用証明書を作る。`winapp package artifacts/fleet-mvp/package-trial/publish --cert artifacts/fleet-mvp/package-trial/trial.pfx --self-contained --output artifacts/fleet-mvp/package-trial/Danka.NET_1.0.0.0_x64.msix`で署名付きMSIXを作る。MSIXのmanifest、署名とSHA-256を記録する。
3. 現在は同じidentityの開発用loose package `1.0.0.0`が登録されている。アプリを終了し、`winapp unregister --manifest src/Danka.NET.UI.WinUI/Package.appxmanifest`で開発登録だけを解除する。管理者権限で公開鍵CERを信頼済みにしてから、`Add-AppxPackage -Path artifacts/fleet-mvp/package-trial/Danka.NET_1.0.0.0_x64.msix`で導入する。`--clean`や実データの削除は使わない。試験専用の空フォルダーで保存・終了・再起動を確認する。
4. 更新は同じpackage name・publisher・証明書を維持し、MSIX版を`1.0.0.1`などへ上げた別パッケージで試す。更新前後の試験データと`Get-AppxPackage`の版を照合する。旧スキーマからの更新、中断、旧アプリで新DBを開いたときの拒否、復旧コピーからの戻しは別途`T-SAFE-14`として記録する。

この開発PCにはSDKとRuntimeが既にある。同じPCで導入できても、`T-UAT-03`の「開発SDKなし・ネットワークなしの合意対象PC」は証明されない。クリーンな隔離環境または対象PCでの実操作を別に確認する。証明書の信頼登録、MSIX導入・更新も現時点では未実施。
