# Danka.NET

[English](README.md) · [使い方ガイド](https://htkym.github.io/danka.net/) · [利用範囲と代替手順](docs/V0.3-SCOPE.md) · [架空データでの動作確認](docs/V0.3-OPERATION-CHECK.md)

Danka.NET は、寺務の記録と墓所を管理する Windows アプリです。世帯と家系図、過去帳、年忌、墓所、区画図、変更履歴を一つの台帳にまとめ、パソコンの中に暗号化して保存します。

**Alpha 1（v0.2.0-alpha.1）は架空の記録でお試しください。** 寺院の実見本との照合、担当者による通し確認、配布先のパソコンでの受入は済んでいません。実際の記録の取込や本運用は、担当者が利用範囲を確認してから判断してください。

## Alpha 1 で試すこと

- **名簿・家系図** で世帯と家族をまとめて登録します。[家系図](site/content/ふだんの操作/10-family-tree.md)で一人を選び、親、配偶者、子どもをつなぎます。続柄から候補が出たときは、原本と合う組だけを選びます。
- 氏名や俗名と戒名・法名を左右に並べて確認できます。`Ctrl+K` で名簿、過去帳、墓所をまとめて検索できます。[CSV 取込](docs/CSV-IMPORT.md)では以前の見出しも使えます。
- 家系図は A4 横の PDF に保存できます。**檀家お渡し用** には世帯番号や内部備考を載せません。**寺務控え** には両方を載せます。渡す前に、すべてのページを確認してください。
- 忌日表、年忌候補、縦書き・横書きの過去帳、宛名はがきを出力できます。墓所では名義承継、分骨、改葬の経緯を残せます。寺務内部用の区画図と、来訪者に渡す案内 PDF を使い分けてください。

## Windows にインストールする

ここでは Windows x64 用の Alpha 1 の試用手順を説明します。対象の版と照合用の値は、[リリース一覧](https://github.com/Htkym/danka.net/releases)または管理者に確認してください。.NET 11 と Windows App SDK は同梱しています。今使っている Windows ユーザーだけにインストールされます。

**Beta 1 や Beta 2 から更新する場合**は、旧版で入力を保存してバックアップを取り、回復コードの控えを確かめてからアプリを閉じます。元の台帳とバックアップは別々に保管し、インストール先は前回と同じ場所を選んでください。管理者が承認すると、台帳の保存形式が第4版に更新されます。更新した台帳を旧版で開かないでください。

1. `Danka.NET-0.2.0-alpha.1-win-x64.zip` を用意し、開く前に下の手順で ZIP の値を照合します。
2. ZIP を右クリックして **すべて展開** を選びます。展開先の `インストール手順.txt` を読み、同梱の `SHA256SUMS.txt` でファイルを照合します。インストーラーの署名も確認します。
3. **インストール.bat** をダブルクリックします。`Danka.NET-0.2.0-alpha.1-win-x64-setup.exe` が起動したら、**インストール**、**完了** の順に押します。
4. 自動で開かないときは、スタートメニューかデスクトップの鯉のアイコンから **Danka.NET** を開きます。起動画面の **ガイド** の横に **v0.2.0-alpha.1** と表示されることを確かめます。

### 管理者がファイルを照合する

ZIP を保存したフォルダーで PowerShell を開いて実行します。結果を、配布元か管理者から ZIP とは別に入手した SHA-256 と見比べます。

```powershell
(Get-FileHash -LiteralPath './Danka.NET-0.2.0-alpha.1-win-x64.zip' -Algorithm SHA256).Hash
```

展開先のフォルダーで Windows PowerShell を開き、次のコマンドを実行します。最初にインストーラーの SHA-256、次に署名に使った証明書の SHA-256 が表示されます。

```powershell
$file = './Danka.NET-0.2.0-alpha.1-win-x64-setup.exe'
(Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash
$cert = (Get-AuthenticodeSignature -LiteralPath $file).SignerCertificate
$sha = [Security.Cryptography.SHA256]::Create()
[BitConverter]::ToString($sha.ComputeHash($cert.RawData)).Replace('-', '')
$sha.Dispose()
```

試用版の署名には Beta 2 と同じ自己署名証明書を使います。照合する証明書の SHA-256 は `91EB42229547914B62BEBB6AD4A3115884D5DBB0BACAD77FC4D217423F437197` です。ファイルが足りない、値が合わない、発行元が不明と表示される、Windows が実行を止めるといった場合は、そこで作業を止めて管理者に相談してください。Windows の保護設定は変えないでください。

### 台帳を作る・別のパソコンに移す

- 初めて試すときは **新規作成** を押し、このパソコンの中にある空のフォルダーを選びます。**試用データとして作成する** に印を付け、管理者のパスワードは12文字以上にします。回復コードは台帳とは別に保管します。
- [別のパソコンに移す](site/content/はじめに/05-install.md)場合は、先に移動先にアプリを入れます。管理者が暗号化したバックアップ（`.dankabackup`）と、別に保管した元の回復コードで空のフォルダーに復旧します。台帳のファイルをインストーラーに同梱しないでください。復旧後に記録を照合し、今後入力するパソコンを1台に決めます。
- タイトルバーで管理者名を押すと、ログインの省略を設定できます。有効にすると、ロック後もこのパソコンを操作できる人が管理者として台帳を開けます。共用のパソコンでは使わないでください。
- アプリを削除するときは Danka.NET を閉じ、Windows の「設定」から「アプリ」を開き、Danka.NET の「アンインストール」を選びます。台帳とバックアップ、回復コードは残してください。

## 開発用の起動と検証

Windows 上で `global.json` に合う .NET 11 SDK（11.0.100 以降の 11.0 系）、PowerShell 7、WinApp CLI を用意します。暗号化した台帳には同梱の x64 版 SQLite3 Multiple Ciphers を使います。MSIX の開発用登録ができる環境で、リポジトリのルートから実行してください。

```powershell
dotnet test danka.net.slnx -m:1
dotnet build src/Danka.NET.UI.WinUI/Danka.NET.UI.WinUI.csproj -p:Platform=x64
./scripts/Test-NativeAdapters.ps1
winapp run src/Danka.NET.UI.WinUI/Danka.NET.UI.WinUI.csproj --arch x64 --detach
```

`dotnet test` では業務処理、保存・復旧、UI の計算を確認します。WinUI の実機テストは `Test-NativeAdapters.ps1` で実行します。使い方ガイドのビルドと検証には `./site/Build.ps1` を使います。LithoSharp の版は 6.3.0 です。

起動したアプリの現在の画面は `./scripts/Test-Ui.ps1 -AppPid <プロセスID>` で調べられます。5領域を通して試すときは、ログイン省略をオフにしてアプリを閉じます。日本語 IME をローマ字入力にして次のコマンドを実行します。キー入力とファイル選択を自動で行うため、実行中はほかの操作を控えてください。

```powershell
./scripts/Test-Ui.ps1 -ExerciseDemo -JapaneseIme
```

`-JapaneseIme` を外すと IME 試験を省略できます。架空の台帳、復旧用の別フォルダー、画像、結果は `artifacts/fleet-mvp/` 内に作成されます。

### 紹介動画を作る

Windows で PowerShell 7.4 以降を使い、`ffmpeg` と `ffprobe` を PATH に追加します。アプリを閉じて `./scripts/New-DemoVideo.ps1` を実行すると、架空の台帳を操作し、字幕付きの動画を `artifacts/fleet-mvp/video/0.2.0-alpha.1/` に保存します。収録中はキーボードとマウスを使わず、ほかの画面テストも止めておきます。

上のテストを最後まで実行した直後なら、`-CaptureDirectory` に出力された `artifacts/fleet-mvp/ui/` 内のフォルダーを指定すると、画面操作を繰り返さずに動画を作れます。共有する前に、全7章の字幕と画面を確認してください。

## タグからインストーラーを作る

配布版は [Semantic Versioning](https://semver.org/lang/ja/) に従い、`v0.2.0-alpha.1` のような Git タグで管理します。変更が残っていない状態で対象タグをチェックアウトし、.NET SDK 11.0.101 以降、PowerShell 7.4 以降と [Inno Setup 7](https://jrsoftware.org/isdl.php) を用意します。

```powershell
./scripts/Build-WindowsInstaller.ps1 -Compiler 'C:\path\to\ISCC.exe'
```

`-Compiler` には実際の ISCC.exe の場所を指定してください。アプリとインストーラーのバージョンはタグから取得します。出力先は `artifacts/fleet-mvp/installer/` です。コード署名を行う場合は、設定済みの Inno Setup 署名コマンドを `-SignTool` に渡します。自己署名の試用版を作るときは、`osslsigncode` を実行できる環境で `-SelfSignedCertificateSha256` に証明書の SHA-256 を指定します。プレリリースは GitHub Releases で「Pre-release」に設定します。

## 構成

UI には Microsoft.UI.Reactor と Microsoft.UI.Reactor.Advanced の `0.1.0-preview.19` を使います。処理の振り分けには Zendiator `2.2.0`、入力検証には ZenValidation `0.3.0`、データの変換には ZenMapper `0.2.0`、検索条件の組み立てには ZenPredicator `0.2.0` を使います。

[統合仕様と検証の対応](docs/REACTOR-INTEGRATION.md)、[認証とセッション](docs/MVP-AUTHENTICATION.md)、[受入ケース](docs/MVP-ACCEPTANCE.md)、[性能測定の手順と結果](docs/PERFORMANCE.md)も参照してください。
