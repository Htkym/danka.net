# Danka.NET

寺務の記録と墓所管理のための Windows アプリケーションです。v0.1 の機能を実装・検証中で、実データによる利用者受入と配布先 PC での確認は終わっていません。[扱える操作と未提供業務](docs/V0.1-SCOPE.md)を確認してください。

UI の状態管理とコマンドに Zen.MVVM、Application の型付き処理呼出しに Zendiator を使用します。
既存の業務・保護・復旧要件と現在の実装範囲は [導入記録](docs/ZEN-MVVM-INTEGRATION.md) を参照してください。

開発には .NET SDK 10.0.300 と、隣接する `../zen.mvvm` のソースが必要です。WinUI の起動には WinApp CLI 0.6.1 以降を使います。Zen.MVVM はプライベートリポジトリへのアクセスが必要です。

Zenの作業ディレクトリがまだない場合は、Danka.NETのルートで検証済みコミットを取得します。既存の作業ディレクトリがある場合は、その作業を保存したうえで参照先を確認してください。

```powershell
git clone https://github.com/Htkym/Zen.MVVM.git ../zen.mvvm
git -C ../zen.mvvm checkout --detach d92dfe67953679a652eb129d41ab04c66810d1d9
```

```powershell
dotnet test tests/Danka.NET.Presentation.Tests/Danka.NET.Presentation.Tests.csproj -c Release
./scripts/Test-NativeAdapters.ps1
winapp run src/Danka.NET.UI.WinUI/Danka.NET.UI.WinUI.csproj --debug-output --arch x64
```

起動したプロセス ID を `scripts/Test-Ui.ps1 -AppPid <id>` に渡すと初期画面の操作を確認できます。

比較計測の条件、生データ、制約は [性能比較の記録](docs/PERFORMANCE.md) にあります。
