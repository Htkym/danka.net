# Danka.NET

寺務の記録と墓所管理のための Windows アプリケーションです。v0.1 MVPの機能実装と開発側の限定検証は一区切りになりました。利用者による動作確認、実データでの受入、配布先PCでの確認はまだ終わっていません。[扱える操作と未提供業務](docs/V0.1-SCOPE.md)を確認してください。

架空データで主要画面を確認する場合は、[v0.1 動作確認手順](docs/V0.1-OPERATION-CHECK.md)を使ってください。結果は利用者が記録し、実データの試用判断と分けて扱います。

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

デモで素早く開く場合は、管理者でログインした後、左下のアカウントメニューで「ログインを省略する（このPC）」をオンにします。以後このPCでは、初期画面の「前回の保存先」の「開く」だけで管理者として台帳が開きます。自動ログインは監査履歴に `AutomaticSignIn` として残ります。この設定がオンの間はロック中でも誰でも管理者として開けるため、共用PCや実データでは使わないでください。詳細は[認証とセッションの接続](docs/MVP-AUTHENTICATION.md)にあります。

比較計測の条件、生データ、制約は [性能比較の記録](docs/PERFORMANCE.md) にあります。
