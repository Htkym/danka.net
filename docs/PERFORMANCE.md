# 性能の測定と比較

## 暗号化した保存先での測定

Windows x64 と PowerShell 7 を使い、同じ PC の同じ Windows アカウントで改修前後を測ります。
2 つの作業ツリーで合計 25 GB 以上の空き容量を見込んでください。
測定専用のコンソールアプリは配布物に含めません。

| 規模 | 世帯 | 人物 | 故人 | 区画 | 使用中 | 初期監査行 | バックアップ |
|---|---:|---:|---:|---:|---:|---:|---|
| 標準 | 1,000 | 6,000 | 5,000 | 1,000 | 800 | 30,000 | 1 世代 |
| 大規模 | 3,000 | 18,000 | 15,000 | 3,000 | 2,400 | 100,000 | 各 300 MB 以上を 30 世代 |

各世帯に存命の代表者 1 人と法名のある故人 5 人を登録します。没年は 50 年間に分散させ、全体の 1% を不詳とします。
年忌規則は 10 項目です。墓所検索では「架空山田」に関連する区画が全体の 10% に当たります。
地図には 2,048 × 2,048 ピクセル、RGB で 12 MiB の架空の格子図を使います。
取込サービスには生成済みの PNG を渡します。実機での画像のデコードは UI テストで確認してください。

### 改修前後のデータを準備する

旧版には計測用プロジェクトがありません。このブランチとその履歴がある作業ツリーから、比較用のコピーを作ります。
改修前の `1ad57e5` の製品コードは `v0.1.0-beta.1` と同じです。`51d210c` の計測用プロジェクトは旧版と同じく100件ずつ読み、使用権の名義を個別に取得します。
改修後は `ReadQueries.cs` から、施設と階層を含む墓所一覧と過去帳の一覧用クエリを呼びます。通常の比較には両方で `measure` を使います。改修後の計測用プロジェクトには墓所の初回取得を測る `visit` もあります。

```powershell
$baselineRoot = Join-Path $PWD 'artifacts/fleet-mvp/benchmark-before'
if (Test-Path -LiteralPath $baselineRoot) { throw 'Choose a new directory' }
git clone --local --no-hardlinks --single-branch --no-tags --no-checkout . $baselineRoot
if ($LASTEXITCODE) { throw 'Clone failed' }
git -C $baselineRoot switch --detach 1ad57e5a13f8076c17e5dac8aacce6a11b7b839e
if ($LASTEXITCODE) { throw 'Checkout failed' }
git -C $baselineRoot restore --source 51d210c403e14501acf0fc73f748d3ebc96a3411 --worktree -- tests/Danka.NET.Benchmarks
if ($LASTEXITCODE) { throw 'Benchmark setup failed' }
```

以下を改修前の `$baselineRoot` と改修後の作業ツリーのルートで、それぞれ実行します。各回の測定には専用のコピーを使います。
旧版での長い読み込みに備え、測定中のセッションだけ無操作の上限を 2 時間に設定します。
初回の準備では空のフォルダーを指定し、実データを使わないでください。
バックアップの設定に絶対パスを記録するため、準備後はフォルダーを移動せずに測定します。

```powershell
$work = Join-Path $PWD 'artifacts/fleet-mvp/performance'
$bin = Join-Path $work 'bin'
& "$HOME\.agents\skills\rtk-dotnet-verify\scripts\Invoke-RtkDotNet.ps1" -Action build -Arguments 'tests/Danka.NET.Benchmarks/Danka.NET.Benchmarks.csproj','-c','Release','-o',$bin
if ($LASTEXITCODE) { throw 'Build failed' }
$runner = Join-Path $bin 'Danka.NET.Benchmarks.dll'
foreach ($size in 1000, 3000) {
    $data = Join-Path $work "temple-$size"
    dotnet $runner prepare $data $size
    if ($LASTEXITCODE) { throw 'Preparation failed' }
    dotnet $runner measure $data (Join-Path $work "initial-$size.json")
    if ($LASTEXITCODE) { throw 'Initial measurement failed' }
}
```

### 同じ規模で交互に測る

改修後の作業ツリーに戻り、`$baselineRoot` に比較用コピーの絶対パスを指定します。
ほかのアプリの負荷と電源設定をそろえ、まず大規模、次に `$size = 1000` で標準規模を測ります。

```powershell
$before = Join-Path $baselineRoot 'artifacts/fleet-mvp/performance'
$after = Join-Path $PWD 'artifacts/fleet-mvp/performance'
$size = 3000
./scripts/Compare-Performance.ps1 `
    -Baseline (Join-Path $before 'bin/Danka.NET.Benchmarks.dll') `
    -Candidate (Join-Path $after 'bin/Danka.NET.Benchmarks.dll') `
    -BaselineData (Join-Path $before "temple-$size") `
    -CandidateData (Join-Path $after "temple-$size") `
    -Pairs 5
```

### 墓所を開いた直後の一覧と検索

通常の `measure` では一覧と検索を一度実行した後の値を比較します。別の `visit` では、各プロセスで台帳のコピーの SHA-256 を原本と照合し、保存先を開いて自動ログインします。名簿と寺院の設定を読み、準備中にデータの更新番号が変わっていないことを確認します。ここまでに墓所を開いたり検索したりしません。

`first.burial.list` は最初の施設、階層、区画と現在の使用者を取得する時間です。施設の一覧と階層の起点も検査します。`first.burial.search` は「架空山田」で初めて検索する時間です。同じプロセスでもう一度実行した値は、それぞれ `burial.list` と `burial.search` に残します。初回と再取得のどちらも1接続、3件以内の SELECT、80 ms 以内で判定します。画面部品の生成と描画は含みません。

この比較の起点は施設と階層の一括取得に対応した `df5d25a` です。旧版からの全体比較とは別に、検索用の索引を追加する前後を測ります。2つの保存形式にはそれぞれのプログラムで専用の試験データを作ります。

```powershell
$revision = git rev-parse HEAD
$catalogRoot = Join-Path $PWD 'artifacts/fleet-mvp/before-search-indexes'
if (Test-Path -LiteralPath $catalogRoot) { throw 'Choose a new directory' }
git clone --local --no-hardlinks --single-branch --no-tags --no-checkout . $catalogRoot
if ($LASTEXITCODE) { throw 'Clone failed' }
git -C $catalogRoot switch --detach df5d25a
if ($LASTEXITCODE) { throw 'Checkout failed' }
git -C $catalogRoot restore --source $revision --worktree -- tests/Danka.NET.Benchmarks
if ($LASTEXITCODE) { throw 'Benchmark setup failed' }
```

上の準備手順で `$catalogRoot` にも計測用プログラムと2規模の試験データを用意し、改修後の作業ツリーで次を実行します。短時間の確認には `dotnet $runner visit $data <未使用の出力先.json>` を使えます。

```powershell
$before = Join-Path $catalogRoot 'artifacts/fleet-mvp/performance'
$after = Join-Path $PWD 'artifacts/fleet-mvp/performance'
foreach ($size in 3000, 1000) {
    ./scripts/Compare-Performance.ps1 -FirstVisit `
        -Baseline (Join-Path $before 'bin/Danka.NET.Benchmarks.dll') `
        -Candidate (Join-Path $after 'bin/Danka.NET.Benchmarks.dll') `
        -BaselineData (Join-Path $before "temple-$size") `
        -CandidateData (Join-Path $after "temple-$size") `
        -Pairs 5
}
```

### 比較結果の確認

`artifacts/fleet-mvp/performance` の日時別フォルダーに、DLL のハッシュ、各回の JSON、`summary.csv` と7項目の確認結果 `checklist.txt` を保存します。
測定条件の不一致や測定中の DLL の変更を検出すると処理を中止します。改修後に目標を外れた回があれば失敗です。集計結果は残ります。

- `Errors = 0` と件数を確認します。返された ID の集合、使用者数、年忌と世帯の関連、復号後の SHA-256、PDF のページ数、画像数、文字とバイト数を検査します。
- `cold.open` と `cold.login` は JIT とモデル初期化を含むプロセス初回の測定です。OS のファイルキャッシュは残ります。`open` と `login` は同じプロセスで保存先を開き直したときの値です。
- 新しいプロセスで改修前、改修後の順に 5 ペア以上測ります。`warmup.` が付いた初回の値は JSON に残し、定常時の集計から外します。
- 規模ごとに上表の件数と画像のハッシュをそろえます。保持整理の `Bytes` は保持対象の総容量を表します。実際の読み込み量は含みません。
- 最小値、中央値、最大値をミリ秒で比較します。範囲が重なる場合の改善率を 0% とし、重ならない場合は中央値の短縮率を示します。
- Release x64、同じ .NET ランタイムと暗号プロファイル `sqlite3mc-2.5.1-chacha20-raw256-v1` を使います。一覧では EF Core が記録した接続 ID の種類数と `SELECT` または `WITH` の実行件数を数えます。プロバイダーが直接発行する接続初期化用の SQL などは集計の対象外です。
- `checklist.txt` は目標値に対する最大時間の比率が最も大きい処理を示します。実測内訳を調べ、処理時間を左右する要因を1行で記録します。検索の SQL 件数、画像の復号時間、背景の有無による PDF 出力時間の差を確認します。

| 操作 | 各回の目標 |
|---|---|
| 保存先を開く、自動ログイン | 初回と再オープン時の両方で、それぞれ 300 ms、100 ms 以内 |
| 墓所一覧、関連名からの検索 | 各 80 ms 以内、接続 1 回、SELECT 3 件以内 |
| 過去帳一覧、年忌算定 | 各 100 ms 以内 |
| バックアップの保持整理 | 50 ms 以内 |
| 案内 PDF | 背景の有無を問わず 120 ms 以内、背景なしは 150,000 バイト以下 |

地図では区画と紐付けた 1,000 図形を保存、診断、公開し、次の下書きで 100 図形を入れ替えます。
並行処理ではバックアップを開始してから過去帳を取得し、バックアップの検証が終わるまで待ちます。
一覧の測定範囲はアプリケーション層が行データを返すまでです。WinUI のレイアウト、IME、スクロールと Win2D の描画は実機で別に測定します。

## 暗号化した台帳の比較結果

2026年12月27日、同じ Windows x64 端末（Intel Core Ultra 7 258V、.NET 11.0.0）で変更前後を交互に測りました。単位はミリ秒です。5組そろった比較では、中央値の後に最小値〜最大値を示しました。目安を超えた回も含めています。

### 名簿から墓所を開いたとき

最終版 `a798108` で台帳を開き、名簿と設定を読み込んでから、初めて墓所を取得したときの値です。各規模で5組ずつ測りました。初回と再取得を合わせた40回すべてで接続1回、SELECT 3件に収まりました。表が画面に表示されるまでの時間は[Windows での実測](benchmarks/2026-12-27/winui.md)を参照してください。

| 処理 | 1,000区画 | 3,000区画 |
|---|---:|---:|
| 初回一覧 | 16.46（14.56〜19.04） | 33.44（29.82〜42.51） |
| 初回検索 | 17.32（15.47〜20.00） | 47.04（45.41〜49.08） |
| 一覧の再取得 | 6.02（5.73〜7.46） | 20.37（19.22〜25.83） |
| 再検索 | 5.00（4.57〜6.18） | 13.11（12.49〜14.49） |

比較元の `df5d25a` では、3,000区画の初回検索が 67.17（63.15〜69.62）でした。関連する記録の検索用索引を見直し、最終版では 47.04（45.41〜49.08）に短縮しました。初回一覧は測定範囲が重なったため改善率を0%としました。

### 3,000世帯の台帳全体

旧版 `1ad57e5` と改修途中の `00d3772` を5組比較しました。旧版と最終版の追加比較は、3組目の旧版の準備中に打ち切りました。最後の列には完了した2組の最終版の実測値をそのまま示し、改善率の計算から外しました。最終版での1,000世帯の台帳全体の追加比較は行っていません。

| 処理 | 目安 | 旧版・5回 | 改修途中・5回 | 最終版・1回目 / 2回目 |
|---|---:|---:|---:|---:|
| 保存先を開く | 300 | 8,601.83（8,098.87〜10,642.21） | 166.20（106.17〜188.85） | 112.42 / 115.20 |
| 自動ログイン | 100 | 495.28（365.05〜1,250.51） | 21.93（17.32〜28.67） | 15.79 / 18.80 |
| 墓所の一覧を再取得 | 80 | 18,771.21（17,874.44〜28,951.96） | 18.10（16.96〜25.20） | 19.28 / 18.81 |
| 墓所を再検索 | 80 | 930,770.14（910,518.65〜1,065,023.34） | 64.26（52.96〜93.13） | 12.45 / 15.18 |
| 過去帳の一覧 | 100 | 395,593.01（377,975.41〜496,298.34） | 40.38（30.32〜51.30） | 26.76 / 36.14 |
| 年忌の算定 | 100 | 238.27（199.90〜270.61） | 55.10（42.06〜69.46） | 33.75 / 58.04 |
| バックアップ中の過去帳一覧 | — | 394,790.66（340,400.78〜456,174.34） | 40.91（31.07〜42.15） | 34.03 / 42.75 |
| バックアップの世代整理 | 50 | 18,119.35（17,522.12〜18,463.00） | 8.21（5.74〜10.25） | 8.20 / 8.93 |
| 来訪者用 PDF（背景なし） | 120 | 87.99（74.66〜125.99） | 15.46（11.28〜18.46） | 12.32 / 24.26 |
| 来訪者用 PDF（背景あり） | 120 | 261.49（213.62〜300.44） | 28.10（20.86〜31.01） | 20.41 / 35.35 |

オープンとログインは各プロセスの初回、ほかは準備後の定常時の値です。全体比較では名簿を経由せず、準備中に初めて行う処理に初期化の時間も含まれます。最終版の2回では、準備中の墓所一覧が238.96 / 243.30、過去帳一覧が657.30 / 689.29、年忌の算定が123.31 / 145.13でした。

- 15,000件の過去帳一覧では、旧版の接続151回・SELECT 60,453件が、最終版で接続1回・SELECT 3件になりました。
- 最終版で世代整理の対象は30世代、合計9,671,087,321バイトです。書き出し時に検査した情報を使って照合します。[復旧と整合性の点検](MVP-ARCHIVE-CONTRACT.md)では全チャンクを検証します。
- 案内 PDF は2回とも背景なしで44,641バイト、背景ありで323,432バイトでした。背景なしの目安は150,000バイトです。最終版の画像単体の復号は12.45 / 31.48ミリ秒で、背景を含めた出力では画像処理にも時間がかかります。

### 測定記録

[5組そろった比較の集計](benchmarks/2026-12-27/ledger.csv)と[各回の測定値](benchmarks/2026-12-27/ledger-runs.csv)は `Phase`、`Households`、処理名で照合できます。`Pair` は実行順、`Variant` は変更前の A と変更後の B です。完了した各回のエラーは0件で、計測プログラムと依存する [DLL の SHA-256](benchmarks/2026-12-27/assemblies.csv) は実行開始時と集計時に一致しました。

| Phase | A | B | 規模と組数 |
|---|---|---|---|
| `wave-a` | `1ad57e5` | `2a2d881` | 標準・大規模を各5組 |
| `pre-catalog` | `1ad57e5` | `00d3772` | 大規模を5組。施設・階層をまとめる前 |
| `wave-c` | `1ad57e5` | `a798108` | 大規模を2組。各回の測定値のみ |
| `visit` | `df5d25a` | `44d4d5e` | 標準・大規模の墓所を各5組。索引変更後 |
| `visit-final` | `df5d25a` | `a798108` | 標準・大規模の墓所を各5組。施設・階層・区画と同じ読取で更新番号も取得 |

旧版には `51d210c` の計測プログラムを、2つの `visit` 比較には `411fac6` の計測用ソースを使いました。DLL の一覧では旧版を `beta1`、`df5d25a` を `visit-A`、`44d4d5e` を `visit-B`、最終版を `wave-c` と記しています。

[初回取得の試作記録](benchmarks/2026-12-27/first-visit.csv)は計測用プロジェクトへの組み込み前に取得しました。`catalog` は `bd8b98e` と `df5d25a` の比較です。3,000区画の一覧取得が接続3回・SELECT 10件から接続1回・SELECT 3件になりました。`indexes` は `df5d25a` と `a08f38c` の比較です。準備用の組も `Pair=0` で残しました。

改修途中の `wave-a` では1,000世帯の初回オープンが5回中2回、300ミリ秒を超えました（最大385.83）。`pre-catalog` では3,000区画の再検索が5回中1回、80ミリ秒を超えました（最大93.13）。初期の比較は、残していた各回の JSON と DLL のハッシュを使い、初回オープンとログインも判定する現在の条件で再集計しました。

## Windows 画面での測定

[2026年12月27日の計測結果と記録](benchmarks/2026-12-27/winui.md)に、Microsoft IME での入力、未保存の確認画面、区画図の操作、墓所の一覧・検索をまとめました。3,000区画の初回一覧では取得に36.55ミリ秒、表の表示までに184.62ミリ秒かかりました。どちらも5回の中央値です。

## 旧 UI の性能比較記録

以下は旧実装の測定結果です。現在の Reactor 画面の性能評価には使えません。測定時のプログラムと実行条件は移行前のコミット `b9e9b69` にあります。

2026-09-19。Intel Core Ultra 7 258V / Windows 10.0.26200 / .NET 10.0.8 / x64で計測した。SDKは10.0.300、TieredCompilationは0。測定前に2回ウォームアップし、実装順を回転して7回測定した。全件の出力件数と合計値は一致し、終了コードは0だった。

対象ソースは Zen `d92dfe67953679a652eb129d41ab04c66810d1d9`、Danka `c0dfb87855a2d933f271b121e6eab21f9a9e01f7`。いずれも計測時の追跡ソースに差分はない。Dankaの元から存在する未追跡conceptは計測対象外。

### 状態とコマンド

時間は操作1回あたりの中央値。括弧内は割当B/op。通常処理は1回の測定で100万操作、構築/購読は10万操作、非同期待機は1万操作。

| 操作 | Zen | Toolkit | ReactiveProperty | R3 |
|---|---:|---:|---:|---:|
| 状態の構築 | 159.31 ns (152) | 42.10 ns (40) | 617.44 ns (384) | 48.28 ns (48) |
| 現在値の購読と解除 | 476.09 ns (632) | 115.48 ns (200) | 207.81 ns (96) | 128.28 ns (104) |
| 異なる値の通知 | 91.55 ns (0) | 5.97 ns (0) | 956.44 ns (569.23) | 9.04 ns (0) |
| 等値の抑止 | 2.18 ns (0) | 2.22 ns (0) | 2.46 ns (0) | 3.34 ns (0) |
| 値に1を足す変換 | 139.19 ns (0) | 5.98 ns (0) | 962.27 ns (569.21) | 11.33 ns (0) |
| 同期コマンド | 2.18 ns (0) | 2.17 ns (0) | 7.74 ns (0) | 6.91 ns (0) |
| 共通の非同期待機 | 396.01 ns (104.02) | 285.24 ns (104.02) | 1362.68 ns (683.32) | 322.72 ns (104.02) |

今回のゼロ割当の目標は、Zenの生成プロパティを型付きストリームで購読した反復通知、等値抑止、Select、同期コマンドについて達成した。全演算子や非同期処理には一般化しない。

同じ入力を通知する条件ではToolkitとR3の通知・変換がZenより速かった。Zenを全般的に最速とは評価しない。各ライブラリの機能集合、競合処理、検証機能の実装は異なる。

Toolkitの現在値購読と変換はPropertyChangedの手動アダプタ。ReactivePropertyは完全版のReactiveProperty<T>をImmediateSchedulerで使用し、Slim版との比較ではない。共通の非同期待機は購読側のTask.Yieldと完了待機を含む。非同期コマンドの比較や、ライブラリ単体の割当測定ではない。

### 生成器

同じ100個のintプロパティについて、Roslyn 5.0.0のdriverを使った。時刻計測の外で生成結果をコンパイルしてエラーがないことを確認した。順序はZenとToolkitを反復ごとに交代した。

| 実装 | fresh driver 中央値 | cached 中央値 | unrelated edit 中央値 | 生成ファイル | 生成文字数 |
|---|---:|---:|---:|---:|---:|
| Zen | 0.92 ms | 0.17 ms | 3.01 ms | 1 | 94,966 |
| Toolkit | 79.39 ms | 0.22 ms | 3.64 ms | 3 | 402,295 |

freshはJITをウォームアップした後の新しいdriverであり、プロセスの初回起動時間ではない。生成する属性・診断・補助機能が同一ではないため、他のViewModelや全機能への速度比として扱わない。ReactiveProperty/R3は相当するプロパティ生成器を持たないため、この列は対象外。

### 再現と証拠

- [全測定値](benchmarks/2026-09-19/final/runtime.csv)、[中央値と最小・最大](benchmarks/2026-09-19/final/summary.md)
- [生成器の全測定値](benchmarks/2026-09-19/final/generators.json)
- [環境](benchmarks/2026-09-19/final/environment.json)、[CPU](benchmarks/2026-09-19/final/cpu.json)、[コマンド・時刻・終了コード](benchmarks/2026-09-19/final/execution.json)
- [ソースSHA256](benchmarks/2026-09-19/final/source-sha256.json)、[DLL SHA256](benchmarks/2026-09-19/final/assembly-sha256.json)、[Git状態](benchmarks/2026-09-19/final/git-status.txt)

最終測定の除外値はない。旧条件の[予備測定](benchmarks/2026-09-19/initial/summary.md)も保存したが、反復数・scheduler・tier条件が違うため比較の結論には使わない。
同一端末の少数回の測定であり、他プロセスやGCの影響は残る。特に構築と非同期待機はばらつきが大きいため、中央値だけでなく全範囲を参照する。
