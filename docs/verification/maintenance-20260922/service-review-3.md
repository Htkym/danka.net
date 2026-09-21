# Maintenance service critical review rev3

Task `maintenance-service-review` revision 3。対象は `service-review-input-3.json` の固定32ファイルです。baselineは `a37cac02dfdc2c52e204ac40fe7644411e4d7563`、入力manifestのSHA-256は `DDCA166D42420F8870B50884B95AEAF0BEF87138211B5065AEC4BCF35BA003F4` です。限定差分に **findingはありません**。rev2のMediumは解消しています。

## 修正確認

- 場所: `src/Danka.NET.Infrastructure/Storage/WorkspaceArchiveWriter.Retention.cs:38-94`
- newestを完全認証した後、保持枠`retainedCount - 1`件をdiscard選択より先に開いて完全認証する。正常な保持対象のhandleは全discard処理が終わるまで`keepHandles`で保持され、ほかの処理による変更・rename・削除を防ぐ。
- 保持枠のfileが欠損していれば、そのrun IDだけを`DeletedRunIds`へ加え、warning付きで旧世代削除前に返る。service側は欠損runのOutputReferenceを消し、次回の実行で候補を再選択できる。rev2の「欠損記録が枠を消費し、古い正常copyを削除する」反例では、古い正常copyとnewestの両方が残る。
- 保持枠が破損、別dataset、認証失敗、directory/reparse、またはアクセス不能なら外側の失敗経路へ抜ける。保持枠検査中の取消も取消結果を返す。いずれもdiscard loopへ到達せず、正常な旧fileを削除しない。
- discard候補は、newestと全保持handleが生存している間に、従来どおり候補自身を完全認証して同じDELETE handleで削除する。完了した削除IDだけを追跡し、取消・部分失敗時にも未削除IDを返さない。
- 修正は`WorkspaceArchiveWriter.Retention.cs`だけで、rev2固定入力のほか31ファイルは同一です。汎用索引や新しい保持形式は追加していません。

## 証拠と未検証範囲

- `retention-test-4.log`: 4 tests passed、0 warnings。SHA-256は `7EC159C0A52D93CF9BB3AB5F1B7CAEE7CE5E17984619ED440642CED21F1DBAC3`。新しい保持枠欠損回帰は、欠損IDだけを返し、古い正常copyとnewestを保持することを確認する。既存の正常削除、newest破損、取消・部分失敗も同じ限定実行で成功した。
- 上記testはRoot実行のログを確認したもので、このレビュー担当はtestを実行していない。入力manifest自体にverification配列はなく、ログをfixed sourceの一部として扱っていない。
- corruptまたはaccess不能な保持枠の専用回帰はないが、両方ともdiscard計算・削除より前の外側catchへ抜けることを静的に確認した。
- build、restore、native、Git操作は実行していない。Rootのnative UI確認は今回のretention差分の受入証拠には含めない。process kill、実電源断、媒体切断は未実測です。

## 固定入力

レビュー開始時と終了直前にmanifest記載の32ファイルが全件SHA-256一致した。レビュー中に入力ファイルは変更していない。
