# archive-directory critical review rev2

結論: findings はありません。rev1 の可変 ZIP64 record 互換性 finding は修正されています。対象は固定マニフェスト4ファイルで、新しい backup writer はレビュー範囲外です。

## Fixed target

- 指定基点: `b240da1bd70629f165bb303ceccac584a64add46` と Root 提示の rev2 snapshot。Git 操作は禁止されているため revision は再取得せず、固定値として扱いました。
- 入力: `artifacts/fleet-mvp/resume-20260921/archive-directory-review-input-2.json`
- 入力 SHA-256: `48F3B52816856244D19FFDB87508E611E74E6A31660632220B0104C7C87A0B2C`
- 4ファイルの作業前 SHA-256 は入力マニフェストとすべて一致しました。rev1 から変更されたのは `ProtectedArchive.Directory.cs` と `ProtectedArchiveTests.cs` です。

## 修正確認

- `ProtectedArchive.Directory.cs:27-37` は ZIP64 locator から record offset を取得し、record 全長を56バイト以上、`56 + 64 KiB` 以下に制限します。最小56バイトは12バイトの signature/size fields と44バイトの固定フィールドで、追加分だけが extensible data sector です。
- size field は `locatorOffset - recordOffset - 12` と一致する必要があります。ZIP64 size field が先頭12バイトを含まない定義と一致し、sector を短く申告する場合、長く申告する場合、locator がずれる場合を拒否します。
- record の固定56バイトは既存の stack buffer だけで読み、可変 sector 自体を allocation または materialize しません。sector は最大64 KiBで位置関係だけを検証するため、元の bounded-reader 目的を維持しています。
- ZIP64 record の後を central-directory boundary に使う処理は変わっていません。entries は2から200,002、central record は46から174バイト、宣言件数と実件数、directory offset/length の完全一致を引き続き検証します。
- `ProtectedArchiveTests.cs:18-20,47-72` は最小 ZIP64 record に加えて16バイトの extensible data sector を持つ archive を構築し、`ReadAsync` で header、manifest、chunk を最後まで検証します。helper は size field を `44 + extensionLength`、locator を `56 + extensionLength` 後へ置いており、修正対象を正しく通します。
- `ReadHeaderAsync` と `ReadAsync` は変更されず、どちらも `ZipArchive` 構築前に同じ `ValidateDirectory` を呼びます。したがって rev1 で確認した巨大 entry table の事前拒否も維持されています。

## Remaining limits

- rev2 のテストは有効な16バイト sector を追加しています。size field と locator 距離の不一致、64 KiBちょうど、64 KiB超過の個別テストはありません。実装条件は直接確認でき、現時点では finding にしていませんが、境界回帰を固定するなら focused cases を追加する余地があります。
- Root は rev2 を新しい backup writer のテストとまとめて実行する予定で、この review 時点には rev2 snapshot の実行ログがありません。build/test 結果は unverified です。
- 呼出元による preflight から read 完了までの source 不変条件、認証 manifest、entry allowlist、復旧の最終切替は既存契約のままです。
- 新しい backup writer、backup/export orchestration、全復旧受入はレビューしておらず、full backup 完了とは判断していません。
- 外部 APPNOTE と runtime source はネットワーク禁止に従い再取得していません。判断は固定 source、リンク済み契約、ZIP64 field layout に基づきます。

## Commands

`Get-Content`、`rg`、`Get-FileHash` による読み取りは exit code 0 でした。build/test/native/Git/network は実行していません。ソース、テスト、設定は変更していません。

修正範囲は、統合テスト実行後または ZIP preflight を再変更した場合に再レビューしてください。
