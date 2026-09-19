# v0.1 MVP 再開メモ

goalはDanka.NETのv0.1 MVP全体でactive。名称統一や基礎実装だけでcompleteにしない。現在HEAD/status/各agentは再開時に読み直す。

## 最新のユーザー判断

正式名Danka.NET。PDFはMIT/Apache 2.0/自作の範囲で選ぶ。QuestPDFは採用しない。別PCは不要で、同PCの隔離環境でexport/importと復旧の整合性を検証すればよい。寺院見本確認担当は未定。実データ/回復鍵はリポジトリや会話に入れない。

## 進捗

- 名称統一f2a3827: solution=danka.net.slnx、projects/namespaces=Danka.NET.*。Rootのbuild/4単体/native5/UIA5項目/正常終了と独立review/verifyが成功。元WinUI package GUIDと過去raw証拠は保持。
- Domain15b7153: 部分日付、参考年齢、検索キー、年忌、矩形/座標/UndoRedoの純粋ロジック。21試験成功。worktree D:/gitroot/danka.net-domain のchildは完了し、Rootがcommit/fast-forward統合した。namespaceはCommon/Dates/Text/Memorial/Mapsへ分割をRoot承認済み。
- Root: SQLite3MC2.5.1の公式Windows x64 DLL/ライセンスを追加。実DB/WAL暗号化、EF FK/CHECK/Revision、BackupDatabaseの3試験成功。採用記録はADR-ENCRYPTED-SQLITE.md。鍵/素材/全体import/exportは後続。

## 所有と根拠

Rootはmain worktreeの唯一のwriter。child実装は別worktreeのみ。Domain子は終了。PDF MIT候補のResearcherはPDFsharp6.2.4/PdfPig0.1.9/AOSP Apacheフォントを提案した。Rootの採用検証待ち。固定revisionでreview/verifyを別agentへ依頼する。close APIがないためthreadを解放したとは報告しない。

基本・処理設計の実体はconcept/v0.1/DankaNET_Development_Backlog.xlsx（Markdown）。本当のExcelはconcept/DankaNET_Development_Backlog.xlsx。concept10ファイルは未追跡原本で変更/add/deleteしない。開始時hashはartifacts/fleet-mvp/baseline.json、SHA256 79055F4F5B9AA03F19F7377F2EB428FA5CDD7C4B738F1F1AB348BDD2A5FDB86E。

## 次

鍵包装をMVP-PROTECTION-CONTRACT.mdの固定契約で別worktree実装。Rootは正規化DBの業務モデル/Application取引を進める。PDFは新しいライセンス条件で決定する。MVP-PLAN.md/ACCEPTANCE.mdへ部分成功と未実施を分けて追記し、各区切りで検証・独立review・commit/pushする。全体の保存/権限/UI/PDF/保全/通し受入は未完成。

最新のRoot作業: 鍵包装の独立経路を修正し11試験成功。Domain.Recordsの30表、Storage/*SchemaとDbContext、schema7試験を追加しsolution49試験成功。MVP-STORAGE-CONTRACT.mdに実装境界と次のApplication/import経路を記した。固定commitはgitで確認する。前revision019985dは独立verify39成功、Domain再review3件解消、鍵包装1件を今回修正した。

## 現在の作業と次の依存

2026-09-19更新。保存基盤8c6dbafは独立review指摘なし/verify50成功。認証/セッションはRootがApplication/SecurityとInfrastructure/Securityへ実装、13+4追加でsolution67成功。MVP-AUTHENTICATION.mdを読む。現在の認証gatewayには実DBを渡すが、workspace初期化/切替/DI/UIへの接続は未実装。業務CRUDの入口と確定前にSessionLease/最新UserAccessを使う共通処理、業務・監査・受領証・変更連番の取引を次に実装する。

PDF子はD:/gitroot/danka.net-pdf、branchfleet/mvp-pdf、baseline3ae0fe7。mvp_protection_implを同じImplementerとして再利用しtaskmvp-pdf revision3で実行中。DroidSansFallbackにRootが変更済み。4試験は一度成功したが、Rootが変換overflow/入口ラベル端/画像stream・埋込みfontの構造検査/新規host並列初回の追加を要求した。mainとPDFworktreeでは共通fontcommitがcherry-pickされているため、子完了後Rootが子の許可source/testsだけcommitしてmainへ統合する。子へGit/依存/publicAPI変更は許可していない。

mainの原concept10ファイルは2026-09-19の再hashで変更0。追加の別PC/利用主体の質問は不要（ユーザーがimport/export代替とMIT/Apache/自作を指定済み）。実寺院の確認者は未定のまま。goalは全MVPでactiveを維持。

2026-09-19追記: PDF実装を0721583で統合。Rootが入口文字のbaseline配置を矩形TopLeftへ修正し、四隅の文字境界をPdfPigで検査。Windows.Data.Pdfで通常/右上入口の画像を実際に生成・目視確認した（artifacts/fleet-mvp/visitor-guide-native-final.png、visitor-guide-edge-native.png）。認証のCommitはinternal化し、通知callback例外を隔離。並列gatewayの失敗回数試験を追加し、solution74件成功・警告0（artifacts/fleet-mvp/auth-review-repro.log）。認証取引の共通実行器を次に実装し、DBの同一取引から最新の権限を取得する。UI/業務CRUD/素材保全/全体export/importは引き続き未完成。

ホストのget_goalは現時点でpausedを返した。過去のactive表記は現在のツール状態を示さない。ゴール自体は全MVPで未完了。再開状態はホスト側で管理され、update_goalではactiveへ変更できない。ユーザーの最新の条件指定に従って実装作業を継続している。

2026-09-19: CSV子revision2を71aec0bで統合（SafeCsvWriter、5件）。RootはWorkspaceExecutor/SqliteWorkspaceTransactionFactory/HouseholdServiceと11件の実DB試験を実装。PDF独立reviewの重なり指摘を選択区画の最終描画で修正し1件追加。solution91件成功・警告0。MVP-TRANSACTIONS.mdに保存境界と未実装を記録。新規追加のAcceptance属性を元試験仕様と照合して修正した。次は固定commitの独立review/verify、実workspaceの初期化/開く/DI、素材保存と業務画面。全MVPは未完了。

2026-09-19: origin/mainは49949dc（独立review指摘なし、verify91/build11成功）までpush済み。素材実装1538c5cを統合。RootはWorkspaceBootstrap/Handle/Manifest/SchemaValidatorと7試験を追加し、素材の障害注入をwatcher競合からinternal promotion delegateへ変更。solution103件成功・警告0。MVP-WORKSPACE.mdを参照。初期化/鍵/排他のprimitiveだけで、UI/DIへのライフサイクル接続と全体import/exportは未実装。次はこの固定revisionの独立review/verifyとWorkspaceの実行中処理追跡、Zendiator入口、ログイン・世帯画面。
