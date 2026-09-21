# directory-ui-review revision 1

## 判定

修正が必要である。High はなく、Medium 1件と Low 1件を確認した。世帯の地区・区分・代表者 ID の保存、無効な既存 lookup の再表示、設定保存の同一 OperationId 再送、別利用者への切替時の破棄、Upgrade 確認拒否時のパスワード消去には、この固定範囲で追加の重大な欠陥を確認しなかった。

## Findings

### Medium: 同一利用者の再ログインで世帯検索フィルターが解除される

- 位置: `src/Danka.NET.Presentation/WorkspaceViewModel.HouseholdOptions.cs:21-29,76-89,127-131`、`src/Danka.NET.Presentation/WorkspaceViewModel.cs:321,405-421,534-555`
- 再現: 地区または区分を選んで検索し、ロック後に同じ利用者で再ログインする。ロック通知は候補 collection とともに `SelectedDistrictFilter` / `SelectedCategoryFilter` を `null` にする。編集用の三つの ID と異なり、filter ID は別の field に保持されていない。再ログインは候補の再読込より先に `LoadHouseholdsCoreAsync` を呼び、`null` の filter で `GetHouseholds` を実行するため、一覧は無条件検索へ変わる。その後の候補再読込でも元 ID を復元できない。
- 影響: データや未保存の世帯編集値は失われないが、同一利用者の認証復帰で検索条件と検索結果が変わる。`household-settings-scope.md:21` の「ロック時は private list だけ隠し、利用者交替時は候補と選択を消す」という状態契約に反する。
- 証拠: `WorkspaceViewModelTests.cs:68-100` は編集用の地区・区分・代表者 ID のロック保持を確認するが、filter は再ログイン後に新たに選択しており、この経路を検出しない。
- 防御: filter の nullable ID を表示用 option とは別に保持し、lock では表示 option だけを外す。検索は保持 ID を使い、候補再読込後に ID で option を再結合する。別利用者への切替を受け入れた場合だけ filter ID も消す。同一利用者の filter 検索、lock、再ログイン、同じ filter と結果の復元までを一件で固定する。

### Low: immutable lookup 行の OneWay 関数 binding が XAML compiler 警告を残す

- 位置: `src/Danka.NET.UI.WinUI/DirectorySettingsEditorView.xaml:37`
- 証拠: `directory-winui-build-2.log:3-5` は WMC1506 を1件記録し、8 projects、0 errors、1 warning である。`LookupText(Kind, Code, IsActive)` は immutable な `LookupOption` 行に対する表示で、変更時は collection 自体を置換する。
- 影響: 現在の更新方式では表示不整合を再現できておらず、安全上の欠陥ではないが、警告0の検証条件を満たさない。
- 防御: この binding を `Mode=OneTime` にする。変更通知や新しい ViewModel 層は不要である。

## 確認した防御

- `ReadHouseholdOptionsAsync` は候補更新前の filter ID と編集 ID を使って新しい option へ再結合し、既存の inactive lookup も一覧へ残す。編集時は現在値と同じ inactive ID だけを許可する。
- 代表者は `GetPeople(HouseholdId, Skip, Take: 100)` でページングし、先頭100件外の既存代表者を `GetPerson` で補完する。追加ページでは ID 重複を除く。
- `DirectorySettingsEditor` は管理者と settings 読込済みの両方を編集条件にし、寺院名と lookup を個別 request で保存する。保存後の再読込失敗では pending request を残し、入力を変えない再試行で同じ OperationId を使う。mode または row の変更は既存の `CanLeaveAsync` に従う。
- busy 中は editor 全体を無効化し、role による表示分岐は維持する。`WorkspaceViewModel.UpgradeWorkspaceAsync` は確認拒否を含む `finally` で setup password を消す。

## 証跡と未検証範囲

- 固定 manifest: `artifacts/fleet-mvp/admin-ledger-20260922/directory-ui-review-input-1.json`
- manifest SHA-256: `E430C89E96EAE21DF578C089597865745C4083A34A7BB7C062C197112B1FDB6C`
- 固定11ファイルはレビュー開始時に全件一致した。
- 提供された `directory-ui-test-1.log` の SHA-256 は `5D4220936B53AB58FF70A133CDE1DF190DD8A7371C707BE53111A7F9BD639BC2` で、5件成功、警告0と記録されている。本レビューでは test を実行していない。
- 提供された `directory-winui-build-2.log` の SHA-256 は `2860BCAF10F312E5BF98CF498F442C5EAD82C3EBF4395284CB7072A9C6B9160E` で、8 projects、0 errors、1 warning と記録されている。本レビューでは build を実行していない。
- 固定テストは101人以上の代表者候補、実WinUIの ComboBox 選択イベント順序、キーボード・スクリーンリーダー、実際の自動ロック時刻を実行していない。ページングはコード読解による確認である。
- backend、全体 test、native UI は今回の対象外であり、成功扱いにしていない。

レビュー中に固定11ファイルは変更していない。終了時にも manifest と再照合する。
