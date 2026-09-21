# directory-ui-review revision 2

## 判定

前回の Low は解消した。前回の Medium は同一利用者のロック復帰経路では解消したが、別利用者への切替判定が世帯下書き owner に依存しているため、状態契約を満たさない経路が残る。High はない。

## Finding

### Medium: 世帯下書きを破棄した後は別利用者へ filter が引き継がれる

- 位置: `src/Danka.NET.Presentation/WorkspaceViewModel.cs:153-181,299-312,569-580`、`src/Danka.NET.Presentation/WorkspaceViewModel.HouseholdOptions.cs:17-40,87-100,138-142`
- 再現: 管理者で地区または区分 filter を選び、世帯の未保存入力を作る。別 tab への移動で「破棄」を選ぶと、`DiscardDraft` は `_draftOwnerId` を `Guid.Empty` にするが、新しい filter backing ID は残す。その後に lock し、別の利用者でログインする。`SignInAsync` の利用者交替分岐は `_draftOwnerId != Guid.Empty` を条件にするため実行されず、`SelectDistrictFilter(null)` / `SelectCategoryFilter(null)` が呼ばれない。新しい利用者の最初の `GetHouseholds` も前利用者の backing ID で実行される。
- 影響: lookup 表示名は lock 時に collection から消えるため秘密値の直接表示ではないが、前利用者の検索条件と絞り込まれた結果を別利用者へ引き継ぐ。`household-settings-scope.md:21` の「利用者交替時は候補と選択を消す」を全経路で満たさない。
- 証拠: 追加試験 `WorkspaceViewModelTests.cs:93-116` は lock 前後と別利用者への filter 消去を確認するが、保存済み世帯を選択したままで `_draftOwnerId` が管理者 ID のため、上記の空 owner 経路を通らない。
- 防御: filter または画面状態の owner を draft owner と分けて保持し、認証後の user ID がその owner と異なる場合にだけ SearchText、filter ID、表示選択を消す。新しい抽象化は不要である。回帰試験は filter 選択、世帯 draft の破棄を伴う tab 移動、lock、別利用者ログイン、filter null と全件検索までを含める。

## 解消を確認した点

- `districtFilterId` / `categoryFilterId` を表示 option と分離し、`GetHouseholds` は backing ID を使う。lock は option collection と表示選択だけを消し、同じ利用者の再ログイン後に `ReadHouseholdOptionsAsync` が ID で再結合する。この経路は追加試験の二世帯 fixture で、同じ filter と一件の結果が復元されることを確認している。
- `DirectorySettingsEditorView.xaml:37` の immutable `LookupOption` 表示は `Mode=OneTime` になった。行更新は collection の置換で行うため、この binding に変更通知は不要であり、前回の WMC1506 への最小修正として適切である。

## 証跡と範囲

- 固定 manifest: `artifacts/fleet-mvp/admin-ledger-20260922/directory-ui-review-input-2.json`
- manifest SHA-256: `CCF8D6B8314EF0F30AC8B3DE9BACF3122EA8581F7082E4100CAEAA8611B2647E`
- レビュー開始時、固定11ファイルは全件一致した。
- 提供された `directory-ui-test-2.log` の SHA-256 は `1682DE3FFCF15E603FB4009990CB1A23ED050AA8A33F9DE97BDFF4AF23F08F3A` で、限定1件成功、警告0と記録されている。本レビューでは test を実行していない。
- revision 2 の WinUI build 結果はレビュー確定時点で未提供である。`OneTime` の確認はソース読解であり、build 成功扱いにはしていない。
- 前回の全体レビューは繰り返していない。filter 修正、追加回帰試験、immutable lookup binding の変更影響だけを確認した。

レビュー中に固定11ファイルは変更していない。終了時にも manifest と再照合する。
