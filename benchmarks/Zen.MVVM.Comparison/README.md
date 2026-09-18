# 状態管理と生成器の比較計測

対象は .NET 10、Zen.MVVM、CommunityToolkit.Mvvm 8.4.2、ReactiveProperty 9.9.0、R3 1.3.1。
出力の件数と合計値を各測定後に照合し、不一致があれば実行を失敗させる。

固定する条件:

- 同一プロセス、同じint値、等値抑止、購読時の現在値1回と以後の通知。購読の測定は事前に値を7にし、現在値の内容も確認する。
- 初期構築、購読構築/解除、繰り返し通知、同期コマンド、単純変換、非同期待機を別々に測る。初期構築では各ライブラリの状態オブジェクトのみを作り、保持配列の確保と破棄は測定外に置く。
- 状態更新と購読の補助コードは、測定前に選んだ型付きdelegateを呼ぶ。実装ごとに回数が変わる型判定を反復内に入れない。補助delegateの呼出しコストは全実装に含まれる。
- JIT warmupを2回、測定7回。実装順を繰り返しごとに回転し、生成器の順序も交互にする。Stopwatchの単調時計とGC割当カウンタを使う。
- 通常処理は1,000,000回、構築/購読は100,000回、非同期は10,000回。
- ReactivePropertyのPropertyChanged schedulerをImmediateに固定し、同じ同期通知条件にする。最終実行ではDOTNET_TieredCompilation=0を設定し、測定途中のtier切替を避ける。
- 生データをCSV、環境/ソースrevision/コマンドをJSONに保存。両repoのgit status/diff、対象ソースと実行DLLのSHA256も自動保存し、dirtyな入力を識別する。中央値と範囲を算出する。
- 生成器は同じ100プロパティを入力し、fresh driverと同driver更新を分離し、出力をコンパイルしてコード量と時間を測る。
- CommunityToolkitにReactive Selectはないため、手動変換の補助コードを含むことを明記する。ReactiveProperty/R3には同等のプロパティ生成器がないため生成器比較は対象外。
- .NETスケジューラや利用者callbackを含む値は、ライブラリ単体の割当や処理時間として説明しない。

予備実行 `artifacts/benchmarks/initial` は旧条件（各反復数は上記の1/10、tiered compilation既定、ReactiveProperty scheduler既定）で、タイミングのばらつきと実行先の差があった。比較の結論には用いず、全生データを保持する。

実行例:

```powershell
$env:DOTNET_TieredCompilation = '0'
dotnet run --project benchmarks/Zen.MVVM.Comparison -c Release -- --output artifacts/benchmarks/final
```
