# 性能比較の記録

2026-09-19。Intel Core Ultra 7 258V / Windows 10.0.26200 / .NET 10.0.8 / x64で計測した。SDKは10.0.300、TieredCompilationは0。測定前に2回ウォームアップし、実装順を回転して7回測定した。全件の出力件数と合計値は一致し、終了コードは0だった。

対象ソースは Zen `d92dfe67953679a652eb129d41ab04c66810d1d9`、Danka `c0dfb87855a2d933f271b121e6eab21f9a9e01f7`。いずれも計測時の追跡ソースに差分はない。Dankaの元から存在する未追跡conceptは計測対象外。

## 状態とコマンド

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

## 生成器

同じ100個のintプロパティについて、Roslyn 5.0.0のdriverを使った。時刻計測の外で生成結果をコンパイルしてエラーがないことを確認した。順序はZenとToolkitを反復ごとに交代した。

| 実装 | fresh driver 中央値 | cached 中央値 | unrelated edit 中央値 | 生成ファイル | 生成文字数 |
|---|---:|---:|---:|---:|---:|
| Zen | 0.92 ms | 0.17 ms | 3.01 ms | 1 | 94,966 |
| Toolkit | 79.39 ms | 0.22 ms | 3.64 ms | 3 | 402,295 |

freshはJITをウォームアップした後の新しいdriverであり、プロセスの初回起動時間ではない。生成する属性・診断・補助機能が同一ではないため、他のViewModelや全機能への速度比として扱わない。ReactiveProperty/R3は相当するプロパティ生成器を持たないため、この列は対象外。

## 再現と証拠

- [ハーネスと条件](../benchmarks/Zen.MVVM.Comparison/README.md)
- [全測定値](benchmarks/2026-09-19/final/runtime.csv)、[中央値と最小・最大](benchmarks/2026-09-19/final/summary.md)
- [生成器の全測定値](benchmarks/2026-09-19/final/generators.json)
- [環境](benchmarks/2026-09-19/final/environment.json)、[CPU](benchmarks/2026-09-19/final/cpu.json)、[コマンド・時刻・終了コード](benchmarks/2026-09-19/final/execution.json)
- [ソースSHA256](benchmarks/2026-09-19/final/source-sha256.json)、[DLL SHA256](benchmarks/2026-09-19/final/assembly-sha256.json)、[Git状態](benchmarks/2026-09-19/final/git-status.txt)

最終測定の除外値はない。旧条件の[予備測定](benchmarks/2026-09-19/initial/summary.md)も保存したが、反復数・scheduler・tier条件が違うため比較の結論には使わない。
同一端末の少数回の測定であり、他プロセスやGCの影響は残る。特に構築と非同期待機はばらつきが大きいため、中央値だけでなく全範囲を参照する。
