# map-service-review rev2

## 固定対象

- main HEAD: `c67c7fd64297cd27649a486082769047d5f61718`
- `artifacts/fleet-mvp/map-service-review-2-snapshot.json`: SHA-256 `633568969E22BF6A15F3A3653A63D19813D5D85E6C8F7781FFB118ADBB04D5B5`
- スナップショット記載の39ファイル: 39/39 SHA-256一致
- 前回レビュー: `D:/gitroot/danka.net-map-service/artifacts/fleet-mvp/map-service-review/review.md`
- 対象: 前回4件の修正、`MapService`、`MapContentDigest`、直接関係するRepository・transaction・DI・試験

## Findings

確認できたHigh/Mediumの所見はありません。

## 前回所見の再確認

- High「Queryの`UseCaseException`が名前解決できない」: 修正済み。`MapService.Query.cs:1`が`Danka.NET.Application.Common`をimportしている。提供された試験ログも対象プロジェクトのコンパイルと4件の試験成功を示す。
- Medium「nonnullの承認IDを保存・複製時に常に拒否する」: 修正済み。`MapService.cs:65-71`は承認状態、文書、素材ID、平文hash、Canvasを含む配置digestを照合する。`MapService.Save.cs:67-73`は一致する承認だけを保存し、不一致・撤回済み・背景なしはnullへ落とす。同じ文書内の公開版から新しい下書きを複製する場合も一致する承認を保持できる。`MapContentDigest.cs:30-35,54`はCanvasを配置digestへ含め、JSON往復で変わり得る`-0`を`0`へ正規化する。
- Medium「監査afterに無効な照合IDが残る」: 修正済み。`MapService.Save.cs:74-87`は検証後に実際へ適用した`verificationId`を持つ`MapShape`を`savedShapes`へ集め、監査afterをその確定予定値から生成する。削除対象は含めない。文書監査も更新前値を`documentBefore`へ退避している。
- Medium「来訪者背景がPNG・派生素材であることを検査しない」: 修正済み。`MapService.cs:56-80`は来訪者素材のkind、media type、metadata policy、正の寸法、別IDの元素材、元素材の存在とkindを要求する。`MapService.cs:82-98`は暗号化素材読込後の平文hashに加えてPNG署名、先頭IHDR、申告寸法との一致を確認する。承認は`MapService.Publish.cs:106-128`、公開は`MapService.Publish.cs:71-103,152-164`で同じ由来・素材・配置条件を再確認する。

## 修正に関係する追加防御

- `MapService.Publish.cs:79-86`は公開直前にDBからCanvasと図形を再構成して入力検査を行い、現在の素材記述子で再計算したcontent digestと保存値を比較してから保持素材を検査する。
- `SqliteMapRepository.cs:30-35`は現在の公開版を同じDB transaction内で先にSupersededとしてflushし、部分unique indexを解放する。その後の新版・文書pointer・監査・receipt保存が失敗した場合は、`SqliteWorkspaceTransaction.cs:54-57`のtransaction破棄で先のflushもrollbackされる。提供された試験はpointer更新をtriggerで失敗させ、旧公開版、下書き、pointer、receiptのrollback後に同じ要求を再試行している。
- `InfrastructureServices.cs:30`は`MapService`をDIへ登録している。

## 証拠と実行結果

- `git rev-parse HEAD`: exit 0。固定HEADと一致。
- スナップショットの`Get-FileHash`: exit 0。指定SHA-256と一致。
- 記載39ファイルの個別SHA-256照合: exit 0。差異0件。
- 前回レビュー、固定ソース、直接関係するRepository・transaction・domain/schema・DI、試験ソースの読取り: exit 0。
- 前回対象との`git diff --no-index`: 差分があるためexit 1。4所見に対する修正差分を確認した読取り専用結果であり、実行失敗ではない。
- 提供された`artifacts/fleet-mvp/map-service-test-2.log`: 4 tests passed、0 warnings。本レビューでは試験を再実行していない。

## 未検証と制限

- 指示に従いbuild、test、restore、launchは実行していない。試験ログの生成条件や、その4件以外の組合せは本レビューでは再現していない。
- PNG検査は平文hash、PNG署名、先頭IHDR、申告寸法の一致までであり、全chunk、CRC、完全な画像復号、再エンコード結果の安全性を証明しない。今回の修正を画像全体の妥当性検査とは評価していない。完全な素材取込・再エンコードとPDF側サニタイズは今後の統合対象である。
- 保存時の承認保持は保存済み承認と素材記述子を照合する。素材実体と元素材は承認時および公開時に再検査されるため、破損や由来変更は公開を通らないが、保存だけでは実体を再読込しない。
- UIと素材取込は別担当の作業中であり、本レビューの受入対象ではない。ソース変更後の再レビューと最終受入はRootが行う。

## 変更したパス

- `artifacts/fleet-mvp/map-service-review-2/review.md`
