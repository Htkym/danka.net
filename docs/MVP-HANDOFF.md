# v0.1 MVP 再開メモ

2026-09-20更新。ゴールはDanka.NETのv0.1 MVP全体。基礎実装や一部の試験成功だけでcompleteにしない。現在のHEAD、status、実行中処理は再開時に確認する。ホストのgoal表示は直近の照会でpausedだった。状態の再開はホスト側で管理されるため、コード側でactiveへ変更したとは扱わない。

## ユーザー指定

- 正式名Danka.NET、solutionはdanka.net.slnx。
- PDFライブラリはMIT / Apache 2.0 / 自作。QuestPDFは使わない。
- 別PCは不要。同PC内の隔離環境へのimport/exportで原文・ID・関連・全地図版・素材・監査の一致を確認する。
- 寺院見本の確認担当は未定。架空fixtureで開発し、実寺院の確認済みとはしない。
- 検証とテストは最小限。変更箇所とデータ保全に直結する検査に絞り、全体テストの反復を避ける。主要機能を接続した区切りで通し確認する。
- Fleetを使用し、進捗と再開情報をrepoへ残す。検証済みソースのcommit/pushは許可済み。公開リリースは対象外。

## 現在の実装

- 名称統一、Zen.MVVM / Zendiatorの基盤、日付・検索・年忌・座標/UndoRedoの純粋Domain。
- 正規化30表のSQLite3MC暗号化DB、Revision、鍵束のDPAPI/独立回復経路、認証・役割・セッション・自動ロック。
- 共通WorkspaceExecutorによる業務・監査・OperationReceipt・変更連番の同時確定。DB内の最新権限、再送、取消、競合を検査。
- 世帯登録/編集/検索/代表者リンク/論理削除/復元。人物/故人のCRUDと別名検索は未実装。
- PDFsharp MIT、DroidSansFallback Apache。固定A4、固定日本語、実font埋込み、PNG付随text除去、重なりと文字端を検査。Windows標準PDFの描画画像も確認済み。背景の再符号化・承認・公開図からのDTO構築は未実装。
- SafeCsvWriterによる引用符、改行、数式安全化、原Unicode保持。
- EncryptedAssetStoreによる不変素材、AAD認証、両SHA/長さ、上書き拒否、一時ファイルの所有/後始末。
- WorkspaceBootstrapで明示的な新規作成と再読込。pointerは初期化・検査後だけ確定。未知schema/鍵/ID、不整合や既存データの上書きを拒否。
- LocalWorkspaceManagerが実行中処理を追跡し、終了後に鍵とファイルlockを破棄。標準DIへ接続。
- 作成・開く・ログイン・世帯保存/削除/検索のZendiator入口を追加し、WinUIの構成ルートを接続。入力フォームと業務画面はこれから。

## 直近の検証と修正

origin/mainは49949dcまでpush済み。3d6ef63の全体103件/ビルドは独立検証済みだったが、その後のreviewでRecoveryKeyId照合とInvalidDataException変換が指摘された。今回はそれらとsqlite_除外条件を修正。対象10件成功、固定8ファイルの独立レビューで指摘なし（artifacts/fleet-mvp/lifetime-review-snapshot.json）。Zendiatorの作成→ログイン→世帯保存→検索1件、既存画面4件も成功。全体テストは繰り返していない。

Windows鍵保護の試験は通常のユーザー環境で実行する。制限環境のdotnetはProgram Files側10.0.401、通常環境はLocalAppData側10.0.300だった。global.jsonは元の10.0.300を維持する。WinUI Releaseのテンプレート設定で有効だったtrimmingはWinRTのIL2104で失敗し、MVPの対象外の最適化として無効にした。ビルド結果はartifacts/fleet-mvp/winui-composition-build-2.logで確認する。

## 次の実装

ログイン/初期設定と世帯画面をZen.MVVMで接続する。人物・過去帳・年忌規則/候補・墓所/納骨堂・地図編集/公開/照合・安全な案内出力・管理者設定・自動バックアップ・完全import/exportと安全な世代切替を実装する。全MVPの受入は未完了。復旧や実データの安全を、現在のbyte保存やDB単体成功だけで完了扱いにしない。

## 根拠と保全

conceptの10原本は未追跡で変更/add/deleteしない。baselineはartifacts/fleet-mvp/baseline.json、SHA256 79055F4F5B9AA03F19F7377F2EB428FA5CDD7C4B738F1F1AB348BDD2A5FDB86E。詳細設計のconcept/v0.1/DankaNET_Development_Backlog.xlsxは実体がMarkdown。元の名前を変えない。

MVP-PLAN.md、MVP-ACCEPTANCE.md、MVP-TRANSACTIONS.md、MVP-WORKSPACE.md、MVP-ASSET-CONTRACT.mdを参照。子agentは終了済みでも新しいホストで残っているとは限らない。close APIなし。現環境はmain以外の書込みが制限されており、必要な外部worktree/Git/Windows実行はホストの承認経路を使う。
