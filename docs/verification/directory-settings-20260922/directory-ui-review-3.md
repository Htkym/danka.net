# directory-ui-review revision 3

## 判定

Pass。revision 2 の残存 Medium は解消した。この限定差分に新しい High、Medium、Low の所見はない。

## 修正確認

- `WorkspaceViewModel.cs:26-27,561-578` は表示状態の所有者 `_viewOwnerId` を世帯下書き所有者 `_draftOwnerId` から分離した。`ShowSignedInUser` は両方を認証済み利用者へ設定し、`DiscardDraft` は下書き owner だけを消す。このため、下書きを破棄しても filter と検索語の所有者を判定できる。
- `WorkspaceViewModel.cs:300-315` は新しい利用者が `_viewOwnerId` と異なる場合、下書き確認後に SearchText、地区・区分 filter、trash 状態を消してから新しい表示 owner を設定する。新しい利用者の `LoadHouseholdsCoreAsync` は消去後の条件で実行される。
- `WorkspaceViewModel.cs:407-423` と `WorkspaceViewModel.HouseholdOptions.cs:87-100` は非同期 read の適用前に `_viewOwnerId` を照合する。古い表示 owner の結果を現在の画面へ適用しない一方、保存可否と代表者候補の下書き整合性には従来どおり `_draftOwnerId` を使う。
- `WorkspaceViewModelTests.cs:112-123` は filter 選択後に未保存入力を作り、People tab への移動で破棄して `_draftOwnerId` が空になる経路を通す。その後、lock と別利用者ログインを行い、両 filter、検索語、検索結果が新しい利用者の状態へ戻ることを確認する。前回の反例に対応している。

## 証跡と範囲

- 固定 manifest: `artifacts/fleet-mvp/admin-ledger-20260922/directory-ui-review-input-3.json`
- manifest SHA-256: `0BE533378D6EBFDBEBAA564C953113AF089EFB07159B17A18DC6F293D804E585`
- レビュー開始時、固定11ファイルは全件一致した。
- `directory-ui-test-3.log` の SHA-256 は `4D8A2A21F658DF4F773A1439AB59898CBC934B61807C18C96B1996D1BE357EF5`。既存 lock 試験1件は成功したが、修正途中の新試験1件は fixture の誤った `SelectedHousehold == null` 期待で失敗しているため、成功証跡には数えない。
- 訂正後の `directory-ui-test-4.log` の SHA-256 は `3CAD72D20BC589E581E77F1E7DA09C07FB2712084C5C9491582A7FADEC7938AB` で、対象1件成功、警告0と記録されている。本レビューでは test を実行していない。
- `directory-winui-build-3` は owner 修正前の成果である。revision 3 固定入力に対する WinUI build はレビュー確定時点で未提供のため、成功扱いにしていない。
- 前回の全体レビューは繰り返さず、表示 owner の分離、所有 guard、訂正試験だけを確認した。

レビュー中に固定11ファイルは変更していない。終了時にも manifest と再照合する。
