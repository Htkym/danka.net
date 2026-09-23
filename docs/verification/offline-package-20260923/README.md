# x64 オフライン試験パッケージ

2026-09-23時点の検証記録。`win-x64.pubxml`は.NETとWindows App SDKの両方を自己完結で発行する。試験用のPFX、CER、MSIXと操作ログは`artifacts/fleet-mvp/package-trial/`に置き、PFXは配布・commitしない。

Rootが順に確認する手順:

1. `dotnet publish src/Danka.NET.UI.WinUI/Danka.NET.UI.WinUI.csproj -c Release -r win-x64 --self-contained true -p:Platform=x64 -p:PublishProfile=win-x64 -p:PublishDir=D:/gitroot/danka.net/artifacts/fleet-mvp/package-trial/publish/`。`coreclr.dll`とWindows App SDKの実体を確認する。publish先にはmanifestと画像素材がコピーされないため、同じビルドで生成された`src/Danka.NET.UI.WinUI/bin/x64/Release/net10.0-windows10.0.26100.0/win-x64/AppxManifest.xml`とソースの`Assets/`をpublish先へコピーする。生成済みmanifestに外部`Microsoft.WindowsAppRuntime`依存が残る場合は止める。
2. `winapp cert generate --manifest artifacts/fleet-mvp/package-trial/publish/AppxManifest.xml --output artifacts/fleet-mvp/package-trial/trial.pfx --export-cer`で試験用証明書を作る。`winapp package artifacts/fleet-mvp/package-trial/publish --cert artifacts/fleet-mvp/package-trial/trial.pfx --output artifacts/fleet-mvp/package-trial/Danka.NET_1.0.0.0_x64.msix`で署名付きMSIXを作る。`--self-contained`をwinapp packageへ重ねると、この環境のCLI 0.6.1は別途`.winapp/self-contained/x64/deployment`を要求して失敗した。publish済みの自己完結ファイルをそのまま格納する。MSIXのmanifest、署名とSHA-256を記録する。
3. 同じidentityの開発用loose packageがあれば、アプリ終了後に`winapp unregister --manifest src/Danka.NET.UI.WinUI/Package.appxmanifest`で開発登録だけを解除する。管理者権限で公開鍵CERを`Cert:\LocalMachine\TrustedPeople`へ信頼登録し、`Add-AppxPackage -Path artifacts/fleet-mvp/package-trial/Danka.NET_1.0.0.0_x64_final.msix`で導入する。`--clean`や実データの削除は使わない。試験専用の保存先で保存・終了・再起動を確認する。
4. 更新は同じpackage name・publisher・証明書を維持し、MSIX版を`1.0.0.1`へ上げた別パッケージで試す。更新前後の試験データと`Get-AppxPackage`の版を照合する。旧スキーマからの更新、中断、旧アプリで新DBを開いたときの拒否、復旧コピーからの戻しは別途`T-SAFE-14`として記録する。

最終ソースのpublishと試験用MSIX作成は成功した。`Danka.NET_1.0.0.0_x64_final.msix`は122,846,115 bytes、SHA-256は`13D53691BCD629D42355B22F9ADF136DEE509F7EABEA2A0CE29B82C2BF9FB27E`で、archive内にmanifest、`coreclr.dll`、`Microsoft.WindowsAppRuntime.dll`、画像素材がある。生成manifestに外部Windows App RuntimeのPackageDependencyはない。証明書信頼登録後の`Get-AuthenticodeSignature`は`Valid`。最終成果物として配布しない。

初回の非昇格セッションではCurrentUserのTrustedPeopleとRootへ証明書を入れても`0x800B0109`で拒否された。利用者が管理者権限の使用を認めた後、公開鍵CERをマシンのTrustedPeopleへ登録した。これは[MicrosoftのMSIX署名手順](https://learn.microsoft.com/en-us/windows/msix/package/sign-msix-package-guide)に従う。試験証明書のthumbprintは`585DC4645991A87935F00FE2356C961EE229C429`。以前にCurrentUserのTrustedPeopleへ入れた分は削除できたが、Rootの同証明書は自動承認レビューが削除操作を拒否したため残っている。PFXはリポジトリの無視対象artifacts内だけに置く。

`1.0.0.0`のMSIXを導入し、`C:\Program Files\WindowsApps`からの起動を確認した。架空保存先`artifacts/fleet-mvp/package-trial/runtime-workspace`で`MSIX試験世帯`を保存し、通常終了後に再起動して同じ記録を確認した。次にmanifestの版だけを`1.0.0.1`へ上げて同じ証明書で署名した試験用MSIXを導入した。SHA-256は`59DD09DDA35FD8BD9053815AD5C76737DFC9A298165A37A94CE6DF2C13298C94`。`Get-AppxPackage`は`1.0.0.0`から`1.0.0.1`となり、再起動後も同じ架空世帯を確認した。両MSIXの署名状態は`Valid`。終了後のアプリは起動しておらず、現在は試験用`1.0.0.1`がインストールされ、マシンのTrustedPeopleに試験証明書が残る。旧スキーマの実アプリ更新ではなく、パッケージ更新と保存済みデータ保持の確認である。

この開発PCにはSDKとRuntimeが既にあるため、同じPCでの成功だけでは`T-UAT-03`の「開発SDKなし・ネットワークなしの合意対象PC」を証明できない。クリーンな隔離環境または対象PCでの実操作が残る。
