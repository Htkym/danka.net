# Danka.NET

[English](README.md) · [使い方ガイド](https://htkym.github.io/danka.net/) · [利用範囲と代替手順](docs/V0.3-SCOPE.md) · [架空データでの動作確認](docs/V0.3-OPERATION-CHECK.md)

Danka.NET は、寺務の記録と墓所を管理する Windows アプリです。名簿、過去帳・年忌、墓所・区画図、保全・持出し、管理・監査の5領域で、一つの台帳を扱います。

Beta 2 では v0.2〜v0.3 の計画に沿って、名簿の登録、旧台帳の移行、墓所の管理、帳票の出力を拡充しました。

- 名簿で世帯と家族をまとめて登録し、`Ctrl+K` で名簿、過去帳、墓所を横断して探せます。[CSV 取込](docs/CSV-IMPORT.md)では登録前に全行の検査結果を確認できます。
- 逝去時の記録、名義承継、分骨、改葬の経緯を残せます。区画図では連番区画を格子に配置し、現地との照合結果をまとめて記録できます。
- 忌日表、年忌候補、縦書き・横書きの過去帳、宛名はがき、寺務内部用の区画図を出力できます。来訪者には専用の案内 PDF を使います。

架空の記録で試してください。寺院の実見本との照合、担当者による通し確認、配布先 PC での受入は済んでいません。実データへの移行や本運用の開始は、担当者と利用範囲を確認してから判断してください。

## Windows に β 版をインストールする

**[Danka.NET v0.1.0-beta.2 をダウンロード（Windows x64 用）](https://github.com/Htkym/danka.net/releases/download/v0.1.0-beta.2/Danka.NET-0.1.0-beta.2-win-x64-setup.exe)** · [配布内容と確認用の SHA-256](https://github.com/Htkym/danka.net/releases/tag/v0.1.0-beta.2) · [リリース一覧](https://github.com/Htkym/danka.net/releases)

このリポジトリを閲覧できるアカウントで GitHub にログインしてください。セットアップには .NET 11 と Windows App SDK が入っています。別途インストールする必要はありません。

**Beta 1 から更新する場合**は、旧版でバックアップを取り、回復コードの控えを確認してからアプリを閉じます。インストール先は前回と同じ場所を選んでください。台帳の保存形式は、管理者が更新を承認すると切り替わります。更新した台帳を旧版で開かないでください。

1. 上のリンクからインストーラーをダウンロードし、[配布ページ](https://github.com/Htkym/danka.net/releases/tag/v0.1.0-beta.2)の `SHA256SUMS.txt` と照合します。
2. 末尾が `win-x64-setup.exe` のファイルをダブルクリックし、**インストール**、**完了** の順に押します。今使っている Windows ユーザーだけにインストールされます。
3. 次回からは、スタートメニューで鯉のアイコンの **Danka.NET** を選びます。[使う前の準備](https://htkym.github.io/danka.net/prepare/) に沿って、アプリとは別の空のフォルダーに練習用の台帳を作ります。

インストーラー、アプリ、アンインストーラーには Beta 2 専用の自己署名証明書で署名しています。別のパソコンでは発行元が不明と表示されることがあります。照合結果が異なる場合や、Windows が実行をブロックした場合は、保護設定を変更せず、管理者に相談してください。

「ダウンロード」フォルダーで PowerShell を開き、次のコマンドを実行してください。1行目はファイルの SHA-256、2行目は署名に使った証明書の SHA-256 です。

```powershell
$file = './Danka.NET-0.1.0-beta.2-win-x64-setup.exe'
(Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash
(Get-AuthenticodeSignature -LiteralPath $file).SignerCertificate.GetCertHashString('SHA256')
```

証明書の SHA-256 は `91EB42229547914B62BEBB6AD4A3115884D5DBB0BACAD77FC4D217423F437197` です。

削除するときは Danka.NET を閉じ、Windows の「設定」から「アプリ」を開き、Danka.NET の「アンインストール」を選びます。別の場所に作った台帳とバックアップ、回復コードは手元に残してください。

## 初めて使うとき

旧版の保存先は、開くとデータ形式が更新されます。旧版でバックアップを作り、回復コードの控えを確かめてください。元の保存先を残し、別の空フォルダーで復旧を試してください。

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

UI には Microsoft.UI.Reactor と Microsoft.UI.Reactor.Advanced の `0.1.0-preview.18`、アプリケーション層には Zendiator `2.0.0` を使います。[統合仕様と検証の対応](docs/REACTOR-INTEGRATION.md)、[認証とセッション](docs/MVP-AUTHENTICATION.md)、[受入ケース](docs/MVP-ACCEPTANCE.md)、[性能測定の手順と結果](docs/PERFORMANCE.md)も参照してください。

## タグからインストーラーを作る

配布版は [Semantic Versioning](https://semver.org/lang/ja/) に従い、`v0.1.0-beta.2` のような Git タグで管理します。変更が残っていない状態で対象タグをチェックアウトし、.NET SDK 11.0.101 以降、PowerShell 7.4 以降と [Inno Setup 7](https://jrsoftware.org/isdl.php) を用意します。

```powershell
./scripts/Build-WindowsInstaller.ps1 -Compiler 'C:\path\to\ISCC.exe'
```

`-Compiler` には実際の ISCC.exe の場所を指定してください。アプリとインストーラーのバージョンはタグから取得します。出力先は `artifacts/fleet-mvp/installer/` です。コード署名を行う場合は、設定済みの Inno Setup 署名コマンドを `-SignTool` に渡します。自己署名の試用版を作るときは、`osslsigncode` を実行できる環境で `-SelfSignedCertificateSha256` に証明書の SHA-256 を指定します。β 版などのプレリリースは GitHub Releases で「Pre-release」に設定します。
