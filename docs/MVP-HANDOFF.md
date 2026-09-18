# v0.1 MVP 再開メモ

goalはDanka.NETのv0.1 MVP全体。まず名称統一を実施し、その後も全MVPへ進める。途中の土台完成をgoal completeにしない。

現HEADは6027341、名称統一の未commit差分がある。solutionはdanka.net.slnx、project/namespaceはDanka.NET.*へ変更。Rootがmain worktree唯一のwriter。3 Explorerは読取り終了、うち安全/PDFの2名は公式技術調査へ継続割当。close APIはない。

単体baseline4→rename後4、Release build成功。WinUI native5成功、実アプリPID20052もUIA5項目と正常終了成功。docs/MVP-PLAN.mdが進捗正本。

基本・処理設計はconcept/v0.1/DankaNET_Development_Backlog.xlsxの中身（Markdown）。本当のExcelはconcept/DankaNET_Development_Backlog.xlsx。concept10ファイルは未追跡原本で変更しない。過去のdocs/verificationとbenchmarksは旧名称の実測証拠なので名前置換しない。

保護/PDF採用はP0 ADRで実証して固定する。別PC・寺院見本・利用者受入を匿名fixture成功で代替しない。利用主体/対象PC/別PC/確認担当をasync質問中。回答待ちで独立実装を止めない。

次: アプリの名称変更起動/操作確認、rename commitと独立確認、84ケースの実行台帳、Domainモデル/純粋ロジックと実暗号化DBのP0試作を別worktreeで並列実装。公共API/依存/共通設定はRootが固定して引き渡す。
