# Zen.MVVM の導入と再開メモ

2026-09-19。今回の範囲は既存計画の P1-01 に相当する UI / Application の基盤導入。v0.1 MVP の完成を意味しない。
全体の進捗は Zen.MVVM の `docs/PLAN.md`、再開情報は同 `docs/HANDOFF.md` に記録する。

## 構成

- Zen.MVVM がプロパティ、通知、購読、コマンド、画面寿命、Frame接続を担当する。
- Danka.Presentation の ViewModel は Application の型付き要求を Zendiator 0.2.0 に渡す。
- Danka.Application が利用可否を判断する。WinUI や Zen.MVVM へ依存しない。
- 標準 DI がサービスの寿命を所有する。画面のscopeが共有サービスを勝手に破棄しない。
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

根拠は `concept/DankaNET_Development_Plan.md` と `concept/v0.1/` のデータ設計・試験仕様。既存の未追跡 `concept/` は変更しない。開始時SHA256はZenの `docs/danka-baseline.json`。

## 現在の検証と残作業

Zenはコア・生成器53件が成功し、固定コミットe995b2fを独立レビュー/再検証中。DankaのPresentation3件と初期UIA5項目は成功済み。
現在のScreen/Frame接続後の実アプリは、最終build・実起動・UIAの再確認が必要。
WinUIアダプタの実機試験4件は成功し、Dispatcher、履歴/移動拒否、ページ生成失敗時の復旧、異なる型のDialog間の直列化/取消/失敗を確認した。

WinApp CLIはユーザー承認を受け0.6.1へ更新した。Developer Mode有効、SDK10.0.300。Microsoft公式テンプレートから作成したアプリには不要なsystemAIModels権限を含めない。
実機テストはMSTest.Sdk4.4.1/MTPのself-hostを使う。winappがパッケージ登録とデバッガ付き起動を担当する。

比較ハーネスは `benchmarks/Zen.MVVM.Comparison`。予備実行の生データは `artifacts/benchmarks/initial` に保持し、比較の結論には用いない。
測定条件に関する4件のレビュー指摘を修正し、最終実行と再レビューを進める。最終結果はdocs配下へ保存する。

最終commit/pushと参照するZenコミットの固定は残作業。公開配布やリリースは今回行わない。

## 検証コマンド

```powershell
dotnet test tests/Danka.Presentation.Tests/Danka.Presentation.Tests.csproj -c Release
./scripts/Test-NativeAdapters.ps1
winapp run src/Danka.UI.WinUI/Danka.UI.WinUI.csproj --debug-output --arch x64
./scripts/Test-Ui.ps1 -AppPid <起動出力のPID>
```

Zenのソースは既定で隣接する `../zen.mvvm` を参照する。別の配置は `-p:ZenMvvmRoot=<path>` で指定する。
Light/HighContrastやDanka業務機能全体の受入は、今回のDark初期画面の確認に含まれない。
