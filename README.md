# Danka.NET

寺務の記録と墓所管理のための Windows アプリケーションです。現在は UI と Application の基盤を実装中です。実データを保存する業務機能はまだ利用できません。

UI の状態管理とコマンドに Zen.MVVM、Application の型付き処理呼出しに Zendiator を使用します。
既存の業務・保護・復旧要件と現在の実装範囲は [導入記録](docs/ZEN-MVVM-INTEGRATION.md) を参照してください。

開発には .NET SDK 10.0.300 と、隣接する `../zen.mvvm` のソースが必要です。WinUI の起動には WinApp CLI 0.6 以降を使います。

```powershell
dotnet test tests/Danka.Presentation.Tests/Danka.Presentation.Tests.csproj -c Release
winapp run src/Danka.UI.WinUI/Danka.UI.WinUI.csproj --debug-output --arch x64
```

起動したプロセス ID を `scripts/Test-Ui.ps1 -AppPid <id>` に渡すと初期画面の操作を確認できます。
