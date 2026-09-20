# 2026-09-21 一時停止時の確認

ユーザーの指示により、MVP全体の完成前に一度停止する。これは実装途中の保存点であり、配布・運用開始の判定ではない。現在の残件と再開順は [MVP-HANDOFF.md](../../MVP-HANDOFF.md) を参照する。

## 実行した確認

すべてRootがWindows x64、SDK 10.0.300で逐次実行した。build/testはrtk-dotnet-verifyを使用し、終了コードを保持した。全体テストは反復していない。

| ログ | 対象 | 結果 |
|---|---|---|
| csv-preview-test-2.log | 年忌CSV2件、PDF Preview1件 | 3件成功、警告0 |
| memorial-csv-ui-test-1.log | 年忌画面からのCSV保存と条件変更時の拒否 | 1件成功、警告0 |
| map-media-winui-build-2.log | WinUI Release / win-x64 | 8 projects、エラー0、警告0 |
| map-media-ui-test-1.log | 地図の施設・複製選択・下書き保持とロック時の表示解除 | 1件成功、警告0 |
| archive-search-test-2.log | 分割アーカイブ3件、氏名/世帯/法名等の区画検索1件 | 4件成功、警告0 |
| snapshot-stream-test-3.log | 変更中の現用とは独立した暗号化コピー、回復包装 | 1件成功、警告0 |
| portable-table-test-4.log | 固定30表の列一覧、人物/利用者のJSONL往復、不正行拒否 | 2件成功、警告0 |

stream出力の2件はsnapshot-stream-test-1.logで成功した。同じ実行のsnapshot試験はfixtureの変更理由欠落で失敗し、理由とファイル共有に関する試験コードを修正して上表のtest-3で成功した。これらを最初から一括成功だったとは扱わない。

可搬codecではテストの型指定・analyzer・SQLite初期化と、製品のINSERT parameter名不足を修正した。アーカイブではtryブロック括弧、Map mediaではfinally内returnを修正してから再確認した。

## レビューと未確認

CSV backendとCSV/Preview UIの限定レビューはHigh/Mediumの指摘なし。各レビュー時の固定snapshotと範囲は同梱レビューに記録している。

アーカイブ基盤にはMediumが1件残る。ZIP中央ディレクトリの全項目を構築する前に、項目数・入力上限を検査する必要がある。アーカイブはまだ製品の保存・取込経路へ配線していない。

Map mediaの限定レビューではMedium候補が3件報告された。登録済み画像の結果をlease失効後に回収する経路、不確定保存後の編集と再読込による整合、承認前に背景の内容を読める表示が必要である。停止指示のため修正は再開後に扱う。ビルド成功をMap UIの受入完了とはしない。

全30表に実データを持つ往復、全素材・全地図版・監査の一致、保全の定期実行と復旧UI、追加された画像/PDF画面のnative操作は未実施。寺院見本による照合も未実施である。可搬codec、関連検索、未接続の保全Application portの独立レビューは再開後に行う。

`artifacts.json` は同梱ログ・レビューのSHA-256、`source-snapshot.json` はこの保存点の変更したソースとテストのSHA-256を記録する。ソース一覧は試験対象の全機能が受入済みであることを意味しない。
