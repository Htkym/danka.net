# Zen.MVVM の導入と再開メモ

2026-09-19。今回の範囲は既存計画の P1-01 に相当する UI / Application の基盤導入。v0.1 MVP の完成を意味しない。
全体の進捗は Zen.MVVM の `docs/PLAN.md`、再開情報は同 `docs/HANDOFF.md` に記録する。

## 構成

- Zen.MVVM がプロパティ、通知、購読、コマンド、画面寿命、Frame接続を担当する。
- Danka.NET.Presentation の ViewModel は Application の型付き要求を Zendiator 0.2.0 に渡す。
- Danka.NET.Application が利用可否を判断する。WinUI や Zen.MVVM へ依存しない。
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

## 完了した導入と検証

2026-09-19に基盤導入を完了した。Zenの検証コードは `d92dfe67953679a652eb129d41ab04c66810d1d9`、Dankaの検証コードは `c0dfb87855a2d933f271b121e6eab21f9a9e01f7`。以後の完了記録は文書と証跡のみ。

- Zenコア44件・生成器12件、Danka Presentation4件が成功した。取消/実行中の重複抑止/画面無効化と再有効化/失敗後の再試行を含む。
- 実WinUIアダプタ5件が成功した。Dispatcher、Frame履歴/移動拒否/生成失敗復旧、Dialogの直列化/取消/失敗/正常完了と取消の競合を検証した。
- 導入後のDanka実アプリをデバッガ付きで起動し、UIA5項目と正常終了を確認した。Darkの画像に見切れ・重なりはなかった。
- 独立ReviewerのHigh/Mediumの指摘を修正し、固定ソースを再レビュー/再検証した。未解決のHigh/Mediumはない。
- 性能比較は全候補の出力件数/合計が一致し、7測定を完了した。[結果と再現条件](PERFORMANCE.md)に生データと入力ハッシュを保存した。
- 元からあるconceptの10ファイルは、導入前後のSHA256が一致した。今回のcommitには含めない。

[Presentation試験](verification/2026-09-19/final-danka-test.txt)、[実WinUI試験](verification/2026-09-19/native.xml)、[UIA結果](verification/2026-09-19/ui-results.json)、[画面](verification/2026-09-19/ui.png)を保存した。

WinApp CLIはユーザー承認を受け0.6.1へ更新した。Developer Mode有効、SDK10.0.300。Microsoft公式テンプレートから作成したアプリに不要なsystemAIModels権限は含めていない。
実機テストはMSTest.Sdk4.4.1/MTPのself-hostを使用し、winappがパッケージ登録とデバッガ付き起動を担当する。

両リポジトリはprivate。公開配布やリリースは行わない。業務/保護/復旧機能の実装とその受入は元計画の後続作業として残る。

## 検証コマンド

```powershell
dotnet test tests/Danka.NET.Presentation.Tests/Danka.NET.Presentation.Tests.csproj -c Release
./scripts/Test-NativeAdapters.ps1
winapp run src/Danka.NET.UI.WinUI/Danka.NET.UI.WinUI.csproj --debug-output --arch x64
./scripts/Test-Ui.ps1 -AppPid <起動出力のPID>
```

Zenのソースは既定で隣接する `../zen.mvvm` を参照する。検証した参照コミットは上記のd92dfe6。新規clone時はREADMEの手順でそのコミットを取得する。別の配置は `-p:ZenMvvmRoot=<path>` で指定できるが、別コミットを使う場合は改めて検証する。
Light/HighContrastやDanka業務機能全体の受入は、今回のDark初期画面の確認に含まれない。
