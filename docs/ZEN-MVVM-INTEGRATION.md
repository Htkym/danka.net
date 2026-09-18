# Zen.MVVM の導入と再開メモ

2026-09-19。今回の範囲は既存計画の P1-01 に相当する UI / Application の基盤導入。v0.1 MVP の完成を意味しない。
全体の進捗は `D:/gitroot/zen.mvvm/docs/PLAN.md`、再開情報は同 `HANDOFF.md` にある。

## 構成

- Zen.MVVM がプロパティ、通知、購読、コマンド、画面寿命を担当する。
- Danka.Presentation の ViewModel は Application の型付き要求を Zendiator に渡す。
- Danka.Application が利用可否を判断する。WinUI や Zen.MVVM へ依存しない。
- 標準 DI がサービスの寿命を所有する。ViewModel が共有サービスを破棄しない。
- Domain / Infrastructure の業務実装は今回増やさない。元計画の四層境界は維持する。

現段階の Application は利用準備状態の照会のみを提供する。保存、保護、復旧が未実装のため業務利用は常に不可と返す。
世帯・過去帳・年忌・墓所・地図・PDF・保全の各業務を、実装済みや利用可能とは表示しない。

## 維持する受入条件

- 失敗や容量不足時は成功表示をせず入力を保持し、再試行できること。
- 実行中の二重起動を防ぎ、取消・終了・例外を実際の完了まで追跡すること。
- 権限やロックによる拒否は Application 側でも行うこと。UI の有効無効だけを認可にしないこと。
- 未保存入力を無断保存せず、再認証後に戻せること。競合を自動上書きしないこと。
- 原表記・部分日付・多対多の関係・監査・論理削除と復元を維持すること。
- 公開地図を下書きから分離し、来訪者用出力へ個人情報を漏らさないこと。
- 完全書出しと同時点バックアップ、隔離検証後の復旧、最後の回復可能コピーの保持を実装・試験すること。
- 診断に個人情報や鍵を出さず、外部AI・クラウドへ自動送信しないこと。

根拠は `concept/DankaNET_Development_Plan.md` と `concept/v0.1/` のデータ設計・試験仕様。既存の未追跡 `concept/` は変更しない。

## 状況

- Zen.MVVM private リポジトリ作成済み。コアの初期6テストは成功。生成器を並列実装中、コアは独立レビュー中。
- Danka Application/Presentation とfocused testsを追加。Releaseテスト3件成功。実際のZendiator経由の準備照会、Application境界の障害/取消/重複要求を検証。
- WinApp CLI 0.5.0を検出。ユーザーの「更新していいよ」によりwingetで0.6.1へ更新し、版と作成コマンドを確認済み。Developer Modeは有効、SDK10.0.300導入済み。
- 公式winuiテンプレートでDanka.UI.WinUIを作成し、初期画面と生成VMの接続を実装。テンプレート既定の不要なsystemAIModels権限を削除。
- コア独立レビューのAsyncCommand再入/ExecutionTask上書き、State終端後更新、初期購読再入、SerialDisposable競合を修正。Zen側の全28テスト成功、生成器の追加診断レビュー指摘を並列修正中。
- WinUI Debug x64 build成功（warnings 0）、winapp run --debug-outputで実起動。状態表示、再確認ボタンの有効状態と操作をUIAで確認。Darkのスクリーンショットに見切れ/重なりなし。
- Zen.WinUIアダプタの導入、画面寿命、性能比較、最終独立レビュー、最終commit/pushは未完了。今回の初期画面の確認は、Light/HighContrastやDanka業務機能全体の受入ではない。

## 検証コマンド

```powershell
& "$HOME/.agents/skills/rtk-dotnet-verify/scripts/Invoke-RtkDotNet.ps1" -Action test -Arguments 'tests/Danka.Presentation.Tests/Danka.Presentation.Tests.csproj','-c','Release'
```

Zenのソースは既定で隣接する `../zen.mvvm` を参照する。別の配置は `-p:ZenMvvmRoot=<path>` で指定する。
最終統合時に参照コミットと再現手順を記録する。
