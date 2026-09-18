# 計測結果

同一プロセス・7回の中央値。時間と割当は操作1回あたり。対象と補助コードはREADMEを参照。

| 実装 | 操作 | ns 中央値 | ns 最小..最大 | B 中央値 |
|---|---|---:|---:|---:|
| Zen | construct | 148.07 | 19.00..575.62 | 184.00 |
| Zen | subscribe-current | 679.19 | 264.67..1445.57 | 680.04 |
| Zen | notify-distinct | 231.50 | 93.64..249.46 | 0.00 |
| Zen | notify-equal | 1.20 | 1.01..77.80 | 0.00 |
| Zen | transform | 262.98 | 144.29..381.19 | 0.00 |
| Zen | sync-command | 2.30 | 2.05..71.55 | 0.00 |
| Zen | consumer-async-wait | 1022.40 | 638.40..2404.50 | 104.17 |
| Toolkit | construct | 31.62 | 11.44..697.32 | 72.00 |
| Toolkit | subscribe-current | 81.87 | 41.69..770.63 | 200.01 |
| Toolkit | notify-distinct | 6.78 | 3.70..95.50 | 0.00 |
| Toolkit | notify-equal | 6.22 | 2.22..12.14 | 0.00 |
| Toolkit | transform | 6.65 | 3.62..93.59 | 0.00 |
| Toolkit | sync-command | 3.46 | 1.81..11.59 | 0.00 |
| Toolkit | consumer-async-wait | 734.50 | 218.00..1054.10 | 104.17 |
| ReactiveProperty | construct | 202.66 | 99.63..578.98 | 416.00 |
| ReactiveProperty | subscribe-current | 51.48 | 27.83..135.30 | 144.01 |
| ReactiveProperty | notify-distinct | 583.58 | 528.15..635.74 | 565.57 |
| ReactiveProperty | notify-equal | 3.46 | 2.60..25.49 | 0.00 |
| ReactiveProperty | transform | 597.53 | 564.26..645.31 | 572.57 |
| ReactiveProperty | sync-command | 6.02 | 4.99..76.41 | 0.00 |
| ReactiveProperty | consumer-async-wait | 2070.70 | 1577.10..2967.30 | 616.17 |
| R3 | construct | 84.19 | 24.70..118.21 | 80.00 |
| R3 | subscribe-current | 260.07 | 83.85..462.11 | 152.01 |
| R3 | notify-distinct | 24.05 | 5.30..86.95 | 0.00 |
| R3 | notify-equal | 2.18 | 1.90..53.53 | 0.00 |
| R3 | transform | 28.68 | 6.93..111.84 | 0.00 |
| R3 | sync-command | 33.30 | 4.01..66.11 | 0.00 |
| R3 | consumer-async-wait | 1376.30 | 664.70..4535.80 | 104.17 |

Toolkitのcurrent値購読とtransformはPropertyChangedの手動アダプタ。consumer-async-waitは共通Task.Yield消費側を含み、非同期コマンド比較ではない。GCの非同期列はプロセス全体の割当で、背景処理を含みうる。

生成器の生データとコード量はgenerators.json。ReactiveProperty/R3に相当するプロパティ生成器はないためN/A。優劣を別の入力・端末へ一般化しない。
