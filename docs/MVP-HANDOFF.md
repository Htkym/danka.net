# v0.1 MVP 再開メモ

2026-09-20更新。ゴールはDanka.NETのv0.1 MVP全体。部分実装だけでcompleteにしない。ユーザーはresumeを明示したので実作業は続行中だが、get_goalはpausedのまま。提供されたgoal APIにresume機能はなく、ホスト側での状態変更が必要。activeに変更したとは報告しない。

## 維持する指定

- 正式名Danka.NET、solution danka.net.slnx。PDF依存はMIT / Apache 2.0 / 自作のみ。
- 別PCは不要。同PCの隔離import/exportで原文・ID・関連・全地図版・素材・監査を保持する。寺院見本の担当者は未定。
- 検証は最小限。変更箇所・保全に直結する試験だけを行い、全体試験を反復しない。
- Fleet、実装、進捗メモ、検証済みソースのcommit/pushは許可済み。公開リリースは対象外。
- conceptの10原本は未追跡のまま保全し、変更/add/deleteしない。開始hashはartifacts/fleet-mvp/baseline.json。

## Gitと作業状態

main HEAD6165b81、origin/mainはfc0f9bbまでpush済み。今回の人物・故人・墓所・年忌・初期画面の変更は未コミット。git statusを必ず再確認する。現環境はdanger-full-access / approval neverであり、sandbox_permissionsを付けない。

## 実装と証拠

既存のDomain、正規化30表、暗号化SQLite3MC/WAL、鍵束/回復鍵、認証・セッション、業務/監査/receipt/変更連番の同時確定、世帯CRUD、素材暗号保存、WorkspaceBootstrap、寿命追跡、PDF描画器、CSV安全化は前の記録を参照。

今回追加した人物/故人のCRUD・別名・多世帯/関係者・法名・部分日付は、3件のfocused test成功（artifacts/fleet-mvp/people-tests-2.log）。独立レビューの法名の読み欠落、別名の読み別重複判定を修正し、再レビュー指摘なし。review snapshot2 SHA56706C0A0D352671AFECFEFE73A5069F976B95BD7C4FBF0AAE57397434025B5C。

墓所の施設/階層/番号範囲・区画・現在使用者・現在納骨の初期登録/訂正/無効化を追加。2件成功（burial-tests-3.log）、訂正を管理者限定へ修正後の対象1件成功（burial-tests-4.log）。独立再レビュー指摘なし、snapshot2 SHA6BE76755A1CE0A80043BBCD4ADC2CBC9BE3E2506D4B095373017BD819150A44F。番号の再利用禁止、空きと現在関係の矛盾、2つ目の現在納骨を拒否する。UIは未接続。

年忌の規則保存/確認/廃止・候補計算はFleet担当からmainへコピー済み。MemorialServiceとZendiator入口、DIを追加。子の2件成功ログmemorial-child-test.log（SHA EC0F32263EB42E65F7D6B4C0869F3BDF748DACE8B9D8D09E9CB3B1855F58BD4F）。Rootレビュー・統合検証、CSVとUIは未完了。

初期設定/開く/ログイン/世帯編集画面はmainへコピーし、App/MainWindowをWorkspacePage/WorkspaceViewModelへ接続した。旧準備画面MainPage/ShellViewModel/GetWorkspaceStatusとその4試験を削除。新UIテストへ置き換える途中。ロック時の未保存入力保持・異なる利用者の破棄確認・実行中の追跡・変更前lease照合を修正中。回復コードは表示確認までメモリーで保持し、表示失敗時の再試行ボタンと終了時の表示を追加。Rootの最新UI変更は未ビルド/未テスト。子のUIビルドは成功したがWMC1506が2件あり、最新変更後の実ビルドで確認する。

## Fleet

/root/workspace_ui: 完了・凍結、D:/gitroot/danka.net-ui。最初にmainへ書いたため、後半は専用worktreeへ移し、4ファイルだけ回収済み。追加のsource変更はRoot mainが所有する。
/root/memorial_service: 完了・凍結、D:/gitroot/danka.net-memorial。Application/MemorialのIMemorialRepository以外の新ファイルとMemorialServiceTestsだけ回収。コピーされた他のdirty baselineを取り込まない。
/root/workspace_boundary_review: 人物/墓所の限定レビュー完了。/root/portable_contract: 完全可搬形式の調査完了。現在のlive状態は再確認する。close APIなし。

## 次の手順

新WorkspaceViewModelの実DIを使う少数の試験、WinUIビルド/起動、UIと年忌の限定レビューを完了し、今回のまとまりをcommit/pushする。メモを更新してから次のUI・地図・保全へ進む。人物/故人/年忌/墓所の画面、地区・区分と代表者選択、地図編集/照合/公開/安全PDF、管理者設定・監査、自動バックアップ・完全可搬export/import・安全世代切替は残作業。全MVPの受入は未完了。

可搬形式の調査では全30表・全素材・全版を対象とし、通常exportから認証秘密を除外、backupは保護された認証情報を保持する。既存AuthenticatedEnvelopeは64MiB上限。標準ZipArchiveの各entryを既存AEADで暗号化し、認証manifestで集合/名前/長さ/hashを束ねる案をRootが検討中だが未実装・未確定。DatasetId/業務ID保持、新KeyIdで素材再暗号化、import利用者の資格情報再設定、安全なpointer置換の契約を実装前に固定する。

## 直近の追加更新

年忌13ファイルの独立レビューは指摘なし（snapshot SHA3A377FDEB1EE04E57A90C00062E1A9F0631823298FE3FE9B8D5D7B7EE8186858）。

UIは実起動PID45560、Release x64のビルド0警告/0エラー、初期フォーム・作成入力拒否・終了の確認を行った。デバッグログに例外の初回通知とRPC_E_WRONG_THREADが一行あるが、スタックもコードとの対応もなく、具体的な不具合とは断定していない。通常終了exit0。UIレビューで回復コードEsc、前利用者の検索語、保存後の一覧失敗の再試行、フィルター外の保存内容消失を修正。現在3試験成功（workspace-ui-tests-3.log）、UI再レビューrevision3待ち。IWorkspaceInteraction.ShowRecoveryCodeAsyncはboolを返し、Primary操作のみ記録済みとする。最新sourceの最終WinUIビルドはworkspace-ui-build-4.logへ出力中。前の--no-restoreビルドは他の試験でZen.WinUIのRID assetsが変わってNETSDK1047になったため、restore込みへ変更した。

地図の確認履歴→現在MapShapeの複合FKは、確認済み下書き図形の削除を阻害する。実装時には確認履歴を残したまま、このFKをSourceRevisionId→MapRevisionの参照へ変更する必要がある。既存DB向けの安全なschema移行と一緒に扱い、既存DBを削除して済ませない。確認記録を作る権限はEditDraftMap（管理者/入力者）、公開と来訪者背景承認は管理者。Researcher /root/portable_contractのmap-integrity-contract結果参照。まだschema変更はしていない。

UI再レビューrevision3は4件すべて解消しHigh/Medium指摘なし。最終WinUIビルド8project/0error/0warning（workspace-ui-build-4.log）。回復コードの説明文と墓所試験のAcceptance属性だけをその後訂正。証跡と注意点はdocs/verification/mvp-ledger-ui-20260920/README.md。今回のまとまりをcommit/pushする段階。

f5d56343d5fe81a000322ca0b9f80164595912deをmainへcommit/push済み。次の画面実装の共通WorkspaceEditorを追加し、個別画面の編集スコープ/セッションlease/非同期後のApply/未保存確認を共通化。対象1試験と独立レビューrevision2に問題なし。現在mainではWorkspaceViewModelに登録済みWorkspaceEditorのタブ選択をつなぎ、WorkspacePageに表示先を追加中。親の既存3試験は通ったが、WinUIの新しいタブ構成は未ビルドで、具体的な個別画面と一緒に統合確認する。子は個別UserControlでActivate/Deactivateを二重に行わず、親が順序を管理する。
