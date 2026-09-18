# 計測結果

同一プロセス・7回の中央値。時間と割当は操作1回あたり。対象と補助コードはREADMEを参照。

| 実装 | 操作 | ns 中央値 | ns 最小..最大 | B 中央値 |
|---|---|---:|---:|---:|
| Zen | construct | 159.31 | 140.33..255.62 | 152.00 |
| Zen | subscribe-current | 476.09 | 360.62..603.19 | 632.00 |
| Zen | notify-distinct | 91.55 | 88.73..92.87 | 0.00 |
| Zen | notify-equal | 2.18 | 2.17..2.19 | 0.00 |
| Zen | transform | 139.19 | 137.41..148.09 | 0.00 |
| Zen | sync-command | 2.18 | 2.17..2.21 | 0.00 |
| Zen | consumer-async-wait | 396.01 | 343.53..615.17 | 104.02 |
| Toolkit | construct | 42.10 | 8.24..57.27 | 40.00 |
| Toolkit | subscribe-current | 115.48 | 104.63..131.93 | 200.00 |
| Toolkit | notify-distinct | 5.97 | 5.76..6.07 | 0.00 |
| Toolkit | notify-equal | 2.22 | 2.17..2.65 | 0.00 |
| Toolkit | transform | 5.98 | 5.74..7.10 | 0.00 |
| Toolkit | sync-command | 2.17 | 2.16..2.77 | 0.00 |
| Toolkit | consumer-async-wait | 285.24 | 227.11..329.38 | 104.02 |
| ReactiveProperty | construct | 617.44 | 573.03..773.50 | 384.00 |
| ReactiveProperty | subscribe-current | 207.81 | 90.44..380.96 | 96.00 |
| ReactiveProperty | notify-distinct | 956.44 | 935.76..1092.95 | 569.23 |
| ReactiveProperty | notify-equal | 2.46 | 2.45..2.71 | 0.00 |
| ReactiveProperty | transform | 962.27 | 934.65..1023.43 | 569.21 |
| ReactiveProperty | sync-command | 7.74 | 7.32..8.19 | 0.00 |
| ReactiveProperty | consumer-async-wait | 1362.68 | 1219.52..1839.76 | 683.32 |
| R3 | construct | 48.28 | 8.78..73.43 | 48.00 |
| R3 | subscribe-current | 128.28 | 108.19..148.72 | 104.00 |
| R3 | notify-distinct | 9.04 | 8.71..9.90 | 0.00 |
| R3 | notify-equal | 3.34 | 3.27..3.66 | 0.00 |
| R3 | transform | 11.33 | 11.20..12.90 | 0.00 |
| R3 | sync-command | 6.91 | 6.23..8.20 | 0.00 |
| R3 | consumer-async-wait | 322.72 | 256.06..839.32 | 104.02 |

Toolkitのcurrent値購読とtransformはPropertyChangedの手動アダプタ。consumer-async-waitは共通Task.Yield消費側を含み、非同期コマンド比較ではない。GCの非同期列はプロセス全体の割当で、背景処理を含みうる。

生成器の生データとコード量はgenerators.json。ReactiveProperty/R3に相当するプロパティ生成器はないためN/A。優劣を別の入力・端末へ一般化しない。
