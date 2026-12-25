# Danka.NET

[English](README.md) · [使い方ガイド](https://htkym.github.io/danka.net/) · [利用範囲と代替手順](docs/V0.1-SCOPE.md) · [架空データでの動作確認](docs/V0.1-OPERATION-CHECK.md)

Danka.NET は、寺務の記録と墓所を管理する Windows アプリです。名簿、過去帳・年忌、墓所・区画図、保全・持出し、管理・監査の5領域で、一つの台帳を扱います。

v0.1 は、少量の架空データで操作を試す段階です。寺院の実見本との照合、担当者による通し確認、配布先 PC での受入は済んでいません。実データへの移行や本運用の開始は、担当者と利用範囲を確認してから判断してください。

## 初めて使うとき

起動時に「新規作成」を選び、この PC 内の空フォルダーを指定します。「試用データとして作成する」をオンにしてください。管理者のパスワードは12文字以上にします。回復コードはデータと別の安全な場所に控えます。

タイトルバーで管理者名を押すと、ログインの省略を設定できます。有効にすると、ロック後もこの PC を操作できる人が管理者として台帳を開けます。共用 PC や実データでは使わないでください。

## 開発用の起動と検証

Windows 上で `global.json` に合う .NET 11 SDK（11.0.100 以降の 11.0 系）、PowerShell 7、WinApp CLI を用意します。暗号化した台帳には同梱の x64 版 SQLite3 Multiple Ciphers を使います。MSIX の開発用登録ができる環境で、リポジトリのルートから実行してください。

```powershell
dotnet test danka.net.slnx -m:1
dotnet build src/Danka.NET.UI.WinUI/Danka.NET.UI.WinUI.csproj -p:Platform=x64
./scripts/Test-NativeAdapters.ps1
winapp run src/Danka.NET.UI.WinUI/Danka.NET.UI.WinUI.csproj --arch x64 --detach
```

`dotnet test` では業務処理、保存・復旧、UI の純粋な計算を確認します。WinUI の実機テストは `Test-NativeAdapters.ps1` で実行します。起動したアプリの現在の画面を調べるには `./scripts/Test-Ui.ps1 -AppPid <プロセスID>` を使います。

5領域を通して試すときは、ログイン省略をオフにしてアプリを閉じます。日本語 IME をローマ字入力にし、`./scripts/Test-Ui.ps1 -ExerciseDemo -JapaneseIme` を実行します。キー入力とファイル選択を自動で行うため、実行中はほかの操作を控えてください。`-JapaneseIme` を外すと IME 試験を省略できます。架空の台帳、復旧用の別フォルダー、画像、結果は `artifacts/fleet-mvp/` 内に作成されます。

UI には Microsoft.UI.Reactor と Microsoft.UI.Reactor.Advanced の `0.1.0-preview.18`、アプリケーション層には Zendiator `2.0.0` を使います。[統合仕様と検証の対応](docs/REACTOR-INTEGRATION.md)、[認証とセッション](docs/MVP-AUTHENTICATION.md)、[受入ケース](docs/MVP-ACCEPTANCE.md)、[過去の性能測定](docs/PERFORMANCE.md)も参照してください。
