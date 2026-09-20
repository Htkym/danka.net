# Danka.NET v0.1 MVP 再開メモ

2026-09-20更新。ゴールはv0.1 MVP全体。ユーザーがresumeを明示し実作業は続行している。get_goalはpausedのままで、提供APIにはresumeがない。完遂前にcompleteへ変更しない。

## 固定事項

正式名Danka.NET、solution danka.net.slnx。PDF依存はMIT/Apache2.0/自作だけ。別PCは不要、同PCの隔離import/exportで原文/ID/全関連/全地図版/素材/監査を保持する。実寺院見本の担当は未定。検証は最小限、変更境界の少数試験と必要な実UIに絞る。Fleet、ソース編集、privatecommit/pushは許可済み、公開リリースは除外。concept10原本は未追跡のまま保全しadd/deleteしない。hash baselineはartifacts/fleet-mvp/baseline.json。

現環境はdanger-full-access / approval never。sandbox_permissionsを付けない。.NETはPATHの10.0.300。全worktreeがD:/gitroot/zen.mvvm出力を共有するので、dotnet build/test/restoreはRootだけが逐次実行する。非自明build/testはrtk-dotnet-verify。実UIはwinapp run --debug-outputでattached起動し、直接exeやdetached起動をしない。

## Gitと完了済みの境界

Danka main/originは06040e36e1921bbd7ddd286d643eb68e5e1dacbdまでpush済み。この後の人物/年忌UI34filesは検証してstage済み、これからcommit/pushする。git statusを必ず再確認する。Zen.MVVM main/originは64e836fへpush済み。

既存のDomain、暗号化SQLite/WAL/素材、30表、認証/セッション、業務/監査/receipt/連番の同時確定、世帯/人物/故人/墓所/年忌Backendは前のMVP-PLAN/証跡を参照。初期設定/ログイン/世帯UIはf5d5634、共通WorkspaceEditorは963a7ba、GetPerson/GetDeceased exactqueryはd5b0bf6。

06040e3でSchema2の明示更新を追加。管理者認証後、旧1を別の暗号化世代へコピーし2表を再構築、全schema/FK/integrity/素材検査後にpointerをFile.Replace。元の世代と旧pointerを保持する。旧世代の認証カウンター/監査は通常更新するが、業務行は変えない。確認履歴はSourceRevisionId→MapRevisionのFKへ変え、図形削除後も残す。WorkspaceUpgradeTests2件成功・独立限定レビュー指摘なし。docs/verification/schema-upgrade-20260920。

Zen.MVVM 64e836fは継承CanExecuteと複数Observableから共通Notify先への衝突を修正。対象2件成功、独立レビュー指摘なし。静的述語は従来どおり使える。argsは実APIでPropertyChangedEventArgsを渡す。

## 人物/年忌UIの統合

PeopleEditor/HistoricalDateEditorとMemorialEditorをmainへ回収し、WorkspaceViewModelのTabs/ActiveEditor、DataTemplateSelector、Appscoped登録へ接続。GetHousehold exactqueryも追加。親が個別EditorのActivate/Deactivate/CanLeaveと利用者交代Resetを管理する。個別Viewは二重に生命周期を動かさない。

共通WorkspaceEditorのprotectedvirtual NotifyCommandsがCanRead/CanWriteの変更を通知し、派生がコマンドと算出状態を再評価する。手動通知はcached PropertyChangedEventArgs。Observablepartialはpublic、初期化子禁止でctor初期化、Notifyは一属性一対象。

人物rev2と年忌rev2の独立レビューで4件/5件を修正済み。対象3試験はeditor-integration-test-3.logで成功。人物入力訂正、確定後再読込失敗の同一操作再試行、未保存切替拒否/破棄/再表示、管理者trashから一般入力者復帰、年忌規則保存/確定を実DI/暗号化保存で確認。

WinUIはledger-editors-winui-build-6.logで8project/0error/0warning。最初のnativePID53268はテンプレートrootへのDataContext={x:Bind}自己書戻しでstack overflow。dotnet tool exec dotnet-dumpのmanaged stackで特定し、そのバインドを外して修正。PID31304で既存fixtureのopen/login→人物切替/新規/保存→年忌切替/新規→通常終了exit0。現在appは起動していない。証跡docs/verification/ledger-editors-20260920。最後の寸法/共通日付見出し変更はbuildのみでUIを反復していない。

UIデモ保存先artifacts/fleet-mvp/editor-smoke-workspaceは架空寺院/架空人物のみ。native初回のdumpには試験資格情報があり得るためコミットしない。クラッシュ調査補助winappPID52416は終了し、元のattachedsession58653はexit1、修復後session27183はexit0。

## 残る並列作業

各childは必ず絶対パスをapply_patchへ渡し、exec_commandのworkdirを毎回指定する。Set-Locationは次のツールに永続しない。以前のgenerator/map担当は誤ってmainへ相対パッチを書いた。Rootが事前clean/所有範囲を確認して保全し、mapの2ファイルは専用treeへ移して再開済み。

- /root/map_service rev2: D:/gitroot/danka.net-map-service、HEAD06040e3、branchfleet/map-service。実装完了凍結、まだmainへ回収していない。新MapService partial5files/MapContentDigest/8handlers/3tests。Root API/repo input snapshot SHA94E5A5222037791FBC17F957B9B1DDBB414CF397B1A563717DCD1EB8EB62E514、service review snapshot SHA0D033D234CFB432C5F30C6E1B349237A4E08DC7B0670F00D366A024A23E0B305。/root/workspace_ui_reviewが限定レビュー中。既出: Query.csにCommon using欠落、SaveDraftが承認済み非nullApprovalIdを常に拒否、監査afterが実際に無効化したVerificationIdを反映していない。Root修正/対象試験/公開切替rollback試験を追加して受け入れる。
- /root/deceased_ui_v1: D:/gitroot/danka.net-deceased-ui、HEAD06040e3。新Presentation/Deceased3filesとDeceasedEditorView2files完了凍結、未回収/未ビルド。Rootownedcommoninput SHA8AD867E2C1A7FF7271A574EB98F3273763BC59807DCDAC8D70C561943C5B1E0A。個人選択、法名、没日、複数世帯/関係者、admintrash。APIには故人専用aliasesがないので作っていない。RootはDI/Templatesを追加する。
- /root/burial_ui_v1: D:/gitroot/danka.net-burial-ui、HEAD06040e3。新Presentation/Burial/**とBurialEditorView2filesを実装中。Rootownedcommon+GetBurialSpace input SHA792A9E6EB7C783B07F672AC7C16051D52F86CB2FBFE6369BA90B448FAE20E51E。全員dotnet/build/restore/test/launchは禁止。Root統合確認だけ行う。

mainにはMap DTO/IMapRepository/SqliteMapRepository/transaction転送と、墓所GetBurialSpace exactqueryが未commitである。Mapの8requestはhandler未実装だとZEN0001になるため、専用map-service treeだけに置き、serviceと一緒に回収する。Rootの既存DTO/共通schema/DIをchildの旧版で上書きしない。

## 次に完了する作業

現在stageの人物/年忌UIをcommit/push。Mapserviceを回収・修正・focused検証、故人/墓所UIの回収・DI/Templates・少数統合試験。続けて地図編集UI/素材登録・安全背景/公開/案内PDF確定、関連からの墓所検索、地区/区分/代表者選択、管理者設定/利用者/監査、年忌CSV、自動backup、完全可搬export/importと隔離復旧を完成させる。全MVPはまだ未完了。

可搬方針案: backupは暗号化DB/全素材/包装鍵束を保持、通常exportは全30表/全版をJSONL等で出し資格情報/OS鍵包装を除外する。DatasetIdと業務IDを保持し、importは新KeyIdで素材再暗号化。既存AEADは64MiB上限なので標準ZipArchiveの各entryを保護し認証manifestで集合/名前/長さ/hashを束ねる案。まだ未実装。import後の資格情報再設定と履歴ID保持の契約を実装前に固定する。
