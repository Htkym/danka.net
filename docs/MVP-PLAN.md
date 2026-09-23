# Danka.NET v0.1 MVP 実装計画

2026-09-19開始。新しいgoalの完了条件はv0.1 MVP全体であり、以前のZen.MVVM導入完了とは分ける。名称はユーザー確認によりDanka.NET。solutionはdanka.net.slnx、製品project/namespaceはDanka.NET.*。

## 根拠と範囲

2026-09-19の追加指示を原資料より優先する。PDFライブラリはMIT・Apache 2.0・自作だけとし、利用主体や売上条件があるQuestPDF候補を取り下げる。別PCはないため、同PCの隔離環境でのデータexport/importと整合性検査で復旧受入を行う。寺院見本の確認担当は未定。実照合を実施済みとは記録しない。

- 正本: concept/DankaNET_Development_Plan.md、concept/DankaNET_Development_Backlog.xlsx。
- 詳細: concept/v0.1/DankaNET_v0.1_Data_Design.md、DankaNET_v0.1_Test_Spec.md。
- 基本・処理設計の実体は concept/v0.1/DankaNET_Development_Backlog.xlsx。拡張子はxlsxだが内容はMarkdownの「Danka.NET v0.1 設計書」。原資料の名前・内容は改変しない。
- 原資料10ファイルは開始時に未追跡。baselineは artifacts/fleet-mvp/baseline.json、SHA256 79055F4F5B9AA03F19F7377F2EB428FA5CDD7C4B738F1F1AB348BDD2A5FDB86E。元ファイルをadd/deleteしない。
- 全84ケースを追跡する。自動試験、Windows実機、寺院見本の照合、利用者受入を別々に記録し、未実施を成功にしない。
- 対象: 登録→過去帳と複数家→年忌→墓所/納骨堂→公開地図→安全な案内PDF→再起動→隔離環境へのimport/export。保存・認証/権限・監査・暗号化・自動バックアップ・完全可搬書出しを含む。
- 年忌案内/宛名/縦書き過去帳PDF、分骨/移動/承継業務、会費、3D、多角形製品機能等の後続機能は追加しない。

## 進捗

| 作業 | 完了条件 | 状態 |
|---|---|---|
| 名称統一 | solution/project/namespace/XAML/DI/scripts整合、既存試験と起動成功 | 完了、build/4単体/5実UI/起動・UIA5項目成功 |
| P0-01 範囲固定 | 元要件・16作業・84ケースを対応付け | 独立調査と84ケース台帳作成済み |
| P0-02 見本台帳 | 実見本と架空fixtureを区別、未提供を記録 | 寺院見本確認担当は未定。開発は架空データのみ |
| P0-03 描画/PDF/文字 | 座標・PDF・字形・利用条件の試作とADR | PDFsharp MITとApacheフォントを採用。PDF構造とWindows実描画を検証。寺院見本は未確認 |
| P0-04 保護/復旧/導入 | 実暗号化SQLite、WAL/素材、回復鍵、隔離import/export | DB/WAL・素材暗号化、独立回復鍵、初期化/再読込、全30表の往復を検証。切替journal/所有記録/完了印を実装し、3段階×新規/置換の強制終了・別process再読込6件成功。実電源断・媒体故障は未実測 |
| P0-05 着手判断 | 開発可能範囲と実データ不可条件を明示 | 既存設計と今回の指示により架空データ実装を進める。実データ受入は未判定 |
| P1-01 四層/テスト | Domain/Application/Infrastructure/Presentation/WinUIの依存境界 | 4層とWinUI/Zen.MVVM/Zendiatorの基盤を検証。業務UIの接続は後続 |
| P1-02 保存・保護 | 実DB制約、Revision、監査/OperationReceipt同時確定、認証・権限 | 30表/DB制約/鍵包装/認証とセッション、業務・監査・受領証の同時確定を検証。利用者管理・監査履歴画面と保存済み自動ロック時間を接続し、限定backend/UI試験と独立レビューを実施。管理画面のnative実操作は未確認 |
| P1-03 世帯・人物 | 原文、別名、検索、代表者・多対多、再読込 | 人物CRUD・別名・複数世帯の画面を統合。実保存と再試行・切替を検証し、実UIで作成/保存を確認。地区/区分/所属人物の代表者選択、絞込、寺院名と基本項目の設定を接続。世帯詳細から家族・故人・墓所の逆引き一覧と直接移動を追加し、対象3件、独立レビュー、WinUI build成功。nativeの新導線は未操作 |
| P1-04 過去帳 | 部分日付、法名、年齢、多世帯・関係者 | 入力UIと保存/削除/復元を統合。原年齢と別に確認済みの完全な生没年月日から参考満年齢を表示し、限定3件成功。WinUIビルド成功。追加画面の実操作は未確認 |
| P1-05 年忌 | 確認済み規則版、候補・根拠・要確認、CSV | 全候補/算定不能CSV、内容連番・最終権限検査、個人情報確認と画面からの保存を実装。backend2件・UI1件成功、限定レビュー完了 |
| P1-06 墓所 | 階層・番号範囲、状態分離、現在使用者/納骨の初期登録・訂正 | 業務UI、未保存確認、結果不明時の同一操作再試行を統合。対象試験とreview4を完了。氏名・世帯・法名・関係者検索の追加1件成功、独立レビューは後続 |
| P1-07 地図 | ローカル座標、画像/白紙、矩形、Undo/Redo、版/公開分離 | 保存/照合/承認/公開、画像codecを検証。背景API直呼び時の編集guardと障害3経路を限定確認。照合一覧で図形なしと所在未確認を分け、紐付け有無の対象1件成功。全画像確認ダイアログのnative実操作は未確認 |
| P1-08 検索 | 名前/関係/区画から公開図、強調・一覧連動 | 関連区画から公開図候補・公開版・図形強調へ進み、選択図形から区画台帳へ戻る。差替え済み候補、未保存取消、区画再確認を限定試験で確認。独立レビューにHigh/Medium指摘なし。WinUI Releaseビルド成功。native実操作と合意件数での性能測定は未確認 |
| P1-09 案内PDF | 公開・照合・背景承認、安全DTOと確定前再検査 | 出力時の再検査7件に加えPreview API1件成功、限定レビュー完了。確認ダイアログと画像/PDF画面を接続しビルド成功、実操作は未確認 |
| P1-10 保全 | 一貫バックアップ、完全可搬形式、隔離検証・安全世代切替 | writer、全体復旧/importと画面を接続。全30表・UI・native backup保存を確認。T-SAFE-13のjournal/完了印と中断復帰、portable新codeの公開前確認を実装し限定試験・独立review・WinUI build成功。MaintenanceRun連動、自動backupと保持世代整理、管理者設定/履歴を追加。限定試験とnativeのログイン前/lock中自動保存・保持1世代・正常終了を確認（maintenance-20260922） |
| P1-11 通し受入 | 84ケースと追加指示、現在のWindows環境、隔離import/export、見本状況 | 受入台帳84ケースを維持し、隔離先へのbackup/portable復旧、WinUIの架空ログインと管理・空地図画面を限定確認。開発PCへ自己完結MSIXを導入・更新し、架空の保存記録の再起動後保持を確認。寺院見本・利用担当者の通し操作、合意対象PCのオフライン導入、性能条件、旧スキーマを伴う実アプリ更新は未受入。別PC復旧は不要、寺院見本担当は未定 |

## 固定する実装境界

2026-09-20のユーザー指定により、検証とテストは最小限にする。変更箇所とデータ保全に直結する試験に絞り、同じ全体テストを区切りごとに反復しない。主要な業務がつながった時点で必要な通し確認を行う。独立レビューも変更した境界に限定する。未実施の受入を成功扱いにはしない。

DomainはUI/EF/PDFに依存しない。Applicationの要求はZendiatorを通し、UIはDbContext/鍵を扱わない。Zen.MVVMはUIの通知/コマンド/寿命。標準DIが所有と再利用を管理する。
親設計のモジュール別Repository/Queryで必要な集合を読み、全DBを万能JSONに閉じ込めたり、全件ロードを前提にしない。
原文/検索キー/計算結果、人物/世帯/故人/納骨/図形/版を分ける。Unknownを空きや仮日付に変換しない。
業務/監査/受領証/変更連番を一括確定する。操作入口と確定直前に権限を検査し、取消や競合で成功表示しない。
通常可搬書出しは認証秘密を除外する。復旧バックアップは保護された認証情報を保持し、平文鍵を同梱しない。
公開リリースは今回のgoal外。ライセンス購入や有料契約が必要なら具体的な条件を示して確認する。

## 実行記録

- 2026-09-19: 新goalをactiveで登録。予算指定なし。前のZen.MVVM goalとは分離。
- 2026-09-19: Fleet Explorerをドメイン、安全/保存、地図/PDFの3領域へ並列割当。原資料を読み、84試験と不変条件を抽出。Rootが名称統一を実装。
- 2026-09-19: 名称変更前4試験成功。変更後Release build errors0/warnings0、4試験成功。native5試験成功（MSTest衛星リソース由来のPRI警告3件、エラー0）。

- 2026-09-19: 名称f2a3827の独立review/verify成功。Domain15b7153を統合、日付/検索/年忌/地図の純粋ロジック21試験成功。暗号化DB/WAL/EF制約/snapshot3試験成功。DB業務/UI/CSV/PDF/完全復旧は未完成。
- 2026-09-19: PDFのMIT/Apache 2.0/自作制約、別PCからimport/exportへ受入変更、見本担当未定をユーザーが指定。QuestPDFは取り下げた。

## 2026-09-19 保存基盤の更新

Domainレビューの3件を019985dで修正し、24試験成功。鍵包装1b706eeを統合し8試験成功。その後、包装の一方が欠落した場合に健全な他方も拒否する問題を修正し11試験成功。DPAPIと回復包装を独立に検査する。

保存モデル30表とEF制約、部分日付の共有Revisionを実装。schemaの7試験が成功し、全solutionは49試験成功・警告0。証拠はartifacts/fleet-mvp/schema-integrated.log、SHA256 C22DA821842006BE8CEEDEF9BBABE6E27ABFCA9430221A8FEE39EE8BD9389E68。まだApplication権限・同時監査・業務CRUD・UIの完成ではない。固定revisionの独立review/verify後に次へ接続する。

- 2026-09-19: 8c6dbafで地図集約の競合保護を修正。独立reviewは指摘なし、独立verifyは50試験/build警告0。旧cafe9dfには追跡列挙中の変更で失敗があり、8c6dbafで修正してから検証した。
- 2026-09-19: PDFsharp6.2.4/PdfPig0.1.16へ変更。DroidSansJapaneseはcmap互換性で試作失敗し、同じApache 2.0のDroidSansFallbackへ変更。PDF描画の子実装をレビュー修正中。
- 2026-09-19: セッション13/実DB認証4を追加。solution67試験成功、警告0。証拠artifacts/fleet-mvp/auth-integrated.log、SHA256 01B2A74097653F61718E420C448C68EDEE711CE768683E635C84D40196CA1308。認証UI、通常業務操作、完全import/exportは未完成。
- 2026-09-19: 原資料concept10ファイルのSHA256が開始時と一致することを再確認（変更0）。

2026-09-19: PDFsharpによる固定A4案内PDFを統合。固定日本語、実埋込みfont、PNGメタデータ除去、座標端を試験し、Windows標準PDF描画の画像で確認した。PDF出力の業務権限・素材承認・公開版選択は未接続。認証の通知例外隔離・確定検査のinternal化を追加し、solution74件成功。最新UserAccessをDBの同一取引から取得する業務実行器は次の実装対象。

2026-09-19: Applicationの共通WorkspaceExecutorと実SQLite取引、世帯の登録/編集/検索/削除/復元を追加。MVP-TRANSACTIONS.mdを参照。取引・世帯11件、PDFの重なり1件、CSV安全化5件を追加しsolution91件成功（artifacts/fleet-mvp/household-integrated.log）。PDFの選択区画を最後に描く修正をWindows.Data.Pdfの実画像でも確認した。世帯の人物別名検索とUI接続、その他業務の統合は未完成。

2026-09-19: 世帯保存49949dcは独立レビュー指摘なし、独立91試験/11projectビルド・警告0で受け入れ、origin/mainへpush済み。次の初期化・再読込7件と素材暗号保存5件を統合し、solution103件成功・警告0（artifacts/fleet-mvp/workspace-assets-integrated.log）。素材の最終配置失敗は内部の小さな障害注入点で再現し、時刻やwatcherの配送順に依存しない試験へ変更した。原concept10ファイルはhash変更0。

2026-09-20: 保存先の鍵ID不一致・不正鍵束の例外分類・schema除外条件を修正。LocalWorkspaceManagerが開始済み処理を追跡し終了後に鍵とlockを解放する。対象10件成功、8ファイルの独立限定レビューで追加指摘なし。Zendiator経由の作成/ログイン/世帯保存/検索1件と既存画面4件が成功。ユーザー指定どおり全体テストは反復していない。WinUI構成ルートへInfrastructureを接続し、未対応のtrim公開をMVPの対象から外した。業務入力フォームと全体import/exportは後続。

2026-09-20: 人物/故人CRUDと関連・別名・部分日付を追加し3件成功。墓所/階層/区画/現在使用者・納骨の初期登録と訂正を追加し2件成功、訂正権限修正後の対象1件も成功。両境界の独立再レビューに指摘なし。年忌UseCaseと新しい初期設定/世帯UIを統合中。最新状態はMVP-HANDOFF.md。全MVPの完了ではない。
