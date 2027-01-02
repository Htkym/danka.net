# Danka.NET

[English](README.md) · [Alpha 4 をダウンロード（Windows x64）](https://github.com/Htkym/danka.net/releases/tag/v0.2.0-alpha.4) · [使い方ガイド](https://htkym.github.io/danka.net/) · [利用範囲と代替手順](docs/V0.3-SCOPE.md) · [架空データでの動作確認](docs/V0.3-OPERATION-CHECK.md)

Danka.NET は、寺務の記録と墓所を管理する Windows アプリです。世帯と家系図、過去帳、年忌、墓所、区画図、変更履歴を一つの台帳にまとめ、パソコンの中に暗号化して保存します。

**Alpha 4（v0.2.0-alpha.4）は架空の記録でお試しください。** 寺院の実見本との照合、担当者による通し確認、配布先のパソコンでの受入は済んでいません。実際の記録の取込や本運用は、担当者が利用範囲を確認してから判断してください。

## Alpha 4 で試すこと

- **名簿・家系図** で[世帯と家族を登録](site/content/ふだんの操作/01-household.md)します。世帯番号は自動で入ります。「列の設定…」で世帯番号や維持費、墓の有無、仏数を一覧に加えられます。
- `Ctrl+K` で氏名や戒名・法名、電話番号を探せます。登録済みの連絡先は、直すと[自動で保存](site/content/はじめに/04-basics.md)されます。新規登録や削除は、対象を確かめてからボタンを押します。
- [家系図](site/content/ふだんの操作/10-family-tree.md)では、続柄の候補を原本と照合して親子や配偶者をつなぎます。PDF の「檀家お渡し用」では世帯番号と内部備考を省きます。両方を載せた「寺務控え」は寺院で保管します。
- **過去帳・年忌** で **故人を追加** を押し、[名簿の一覧](site/content/ふだんの操作/03-register.md)で世帯、生年月日、戒名・法名を見比べて本人を選びます。過去帳の「列の設定…」では、世帯一覧とは別に列を選んで並べ替えられます。日本語 IME を使っているときは、氏名や住所の欄で日本語入力に、電話番号や西暦年の欄で直接入力に切り替わります。
- 左の **表作成** から[縦書きの年回表](site/content/ふだんの操作/11-tables.md)を作ります。一覧から人を選んだり書体を変えたりすると、右の印刷プレビューに反映されます。「表を選び直す」で別の表に切り替えられます。
- **墓所・区画図** では[墓地や位牌堂の枠を描き](site/content/ふだんの操作/06-map.md)、中に墓所や位牌を並べます。来訪者に渡す案内図は、位置と掲載内容を確かめてから更新します。
- 管理者は **設定** で利用者や操作履歴を確認できます。**バックアップ** で控えを取り、空のフォルダーに復旧して記録を照合します。

## Windows にインストールする

[Alpha 4 の配布ページ](https://github.com/Htkym/danka.net/releases/tag/v0.2.0-alpha.4)から、Windows x64 用の ZIP、2ページのインストール手順書、画像入りのオフラインガイドを入手できます。ZIP の照合用の値も同じページで確認できます。.NET 11 と Windows App SDK は同梱しています。今使っている Windows ユーザーだけにインストールされます。

**Alpha 2 から更新するとき**は、控えを作ってアプリを閉じ、前回と同じ場所にインストールします。台帳の形式は同じです。今までの台帳をそのまま開けます。年忌 CSV の状態を使って集計している方は「算定不能」を「計算できない記録」に読み替えてください。列名と順序は同じです。

**Alpha 1 やベータ版から更新するとき**は、旧版でバックアップを取り、回復コードの控えを確かめてから[台帳の移行手順](site/content/はじめに/06-upgrade.md)に進みます。管理者が更新すると、台帳のコピーが第5版になります。新しい台帳に世帯の読みと操作履歴の理由欄は引き継ぎません。個人の読み、世帯番号、変更前後の記録は残ります。元の台帳とバックアップを別々に保管し、更新後の台帳を旧版で開かないでください。

元の表を使って別の台帳を作り直すときは、[CSV 取込](docs/CSV-IMPORT.md)を使えます。図面や操作履歴は CSV から復元できません。

1. `Danka.NET-0.2.0-alpha.4-win-x64.zip` を用意し、開く前に下の手順で ZIP の値を照合します。
2. ZIP を右クリックして **すべて展開** を選びます。展開先の `インストール手順.txt` を読み、同梱の `SHA256SUMS.txt` でセットアップを照合します。インストーラーの署名も確認します。
3. **インストール.bat** をダブルクリックします。`Danka.NET-0.2.0-alpha.4-win-x64-setup.exe` が起動したら、**インストール**、**完了** の順に押します。
4. 自動で開かないときは、スタートメニューかデスクトップの鯉のアイコンから **Danka.NET** を開きます。起動画面の **ガイド** の横に **v0.2.0-alpha.4** と表示されることを確かめます。

### 管理者がファイルを照合する

ZIP を保存したフォルダーで PowerShell を開いて実行します。結果を、配布元か管理者から ZIP とは別に入手した SHA-256 と見比べます。

```powershell
(Get-FileHash -LiteralPath './Danka.NET-0.2.0-alpha.4-win-x64.zip' -Algorithm SHA256).Hash
```

展開先のフォルダーで Windows PowerShell を開き、次のコマンドを実行します。最初にインストーラーの SHA-256、次に署名に使った証明書の SHA-256 が表示されます。

```powershell
$file = './Danka.NET-0.2.0-alpha.4-win-x64-setup.exe'
(Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash
$cert = (Get-AuthenticodeSignature -LiteralPath $file).SignerCertificate
$sha = [Security.Cryptography.SHA256]::Create()
[BitConverter]::ToString($sha.ComputeHash($cert.RawData)).Replace('-', '')
$sha.Dispose()
```

証明書の照合用の値を配布元か管理者に確認します。参考までに、Beta 2 で使用した自己署名証明書の SHA-256 は `91EB42229547914B62BEBB6AD4A3115884D5DBB0BACAD77FC4D217423F437197` です。ファイルが足りない、値が合わない、発行元が不明と表示される、Windows が実行を止めるといった場合は、そこで作業を止めて管理者に相談してください。Windows の保護設定は変えないでください。

### 台帳を作る・別のパソコンに移す

- 初めて試すときは **新規作成** を押し、このパソコンの中にある空のフォルダーを選びます。**試用データとして作成する** に印を付け、管理者のパスワードは12文字以上にします。回復コードは台帳とは別に保管します。
- [別のパソコンに移す](site/content/はじめに/05-install.md)場合は、先に移動先にアプリを入れます。管理者が暗号化したバックアップ（`.dankabackup`）と、別に保管した元の回復コードで空のフォルダーに復旧します。台帳のファイルをインストーラーに同梱しないでください。復旧後に記録を照合し、今後入力するパソコンを1台に決めます。
- 管理者は「設定」の「基本設定」で、次回からパスワード入力を省略するかどうかを選べます。有効にすると、ロック後もこのパソコンを操作できる人が管理者として台帳を開けます。共用のパソコンでは使わないでください。
- アプリを削除するときは Danka.NET を閉じ、Windows の「設定」から「アプリ」を開き、Danka.NET の「アンインストール」を選びます。台帳とバックアップ、回復コードは残してください。

## 開発用の起動と検証

Windows 上で `global.json` に合う .NET 11 SDK（11.0.100 以降の 11.0 系）、PowerShell 7、WinApp CLI を用意します。暗号化した台帳には同梱の x64 版 SQLite3 Multiple Ciphers を使います。MSIX の開発用登録ができる環境で、リポジトリのルートから実行してください。

```powershell
dotnet test danka.net.slnx -c Release -m:1
dotnet build src/Danka.NET.UI.WinUI/Danka.NET.UI.WinUI.csproj -p:Platform=x64
./scripts/Test-NativeAdapters.ps1
winapp run src/Danka.NET.UI.WinUI/Danka.NET.UI.WinUI.csproj --arch x64 --detach
```

`dotnet test` では業務処理、保存・復旧、UI の計算を確認します。WinUI の実機テストは `Test-NativeAdapters.ps1` で実行します。使い方ガイドのビルドと検証には `./site/Build.ps1` を使います。LithoSharp の版は 6.3.0 です。

起動したアプリの現在の画面は `./scripts/Test-Ui.ps1 -AppPid <プロセスID>` で調べられます。各画面を通して試すときは、ログイン省略をオフにしてアプリを閉じます。日本語 IME をローマ字入力にして次のコマンドを実行します。キー入力とファイル選択を自動で行うため、実行中はほかの操作を控えてください。

```powershell
./scripts/Test-Ui.ps1 -ExerciseDemo -JapaneseIme
```

`-JapaneseIme` を外すと IME 試験を省略できます。架空の台帳、復旧用の別フォルダー、画像、結果は `artifacts/fleet-mvp/` 内に作成されます。

## タグからインストーラーを作る

配布版は [Semantic Versioning](https://semver.org/lang/ja/) に従い、`v0.2.0-alpha.4` のような Git タグで管理します。変更が残っていない状態で対象タグをチェックアウトし、.NET SDK 11.0.101 以降、PowerShell 7.4 以降と [Inno Setup 7](https://jrsoftware.org/isdl.php) を用意します。

```powershell
./scripts/Build-WindowsInstaller.ps1 -Compiler 'C:\path\to\ISCC.exe'
```

`-Compiler` には実際の ISCC.exe の場所を指定してください。アプリとインストーラーのバージョンはタグから取得します。出力先は `artifacts/fleet-mvp/installer/` です。コード署名を行う場合は、設定済みの Inno Setup 署名コマンドを `-SignTool` に渡します。自己署名の試用版を作るときは、`osslsigncode` を実行できる環境で `-SelfSignedCertificateSha256` に証明書の SHA-256 を指定します。プレリリースは GitHub Releases で「Pre-release」に設定します。

## 構成

UI には Microsoft.UI.Reactor と Microsoft.UI.Reactor.Advanced の `0.1.0-preview.19` を使います。処理の振り分けには Zendiator `2.2.0`、入力検証には ZenValidation `0.3.0`、データの変換には ZenMapper `0.2.0`、検索条件の組み立てには ZenPredicator `0.2.0` を使います。

[統合仕様と検証の対応](docs/REACTOR-INTEGRATION.md)、[認証とセッション](docs/MVP-AUTHENTICATION.md)、[受入ケース](docs/MVP-ACCEPTANCE.md)、[性能測定の手順と結果](docs/PERFORMANCE.md)も参照してください。
