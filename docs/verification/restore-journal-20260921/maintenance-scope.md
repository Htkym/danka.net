# maintenance-scope

対象は T-SAFE-13 のジャーナル復旧ではなく、その後に残る保全履歴と自動バックアップです。以下は `febbc042ba46f3809088f8d5a05faf40ff55563f` を基準に、現作業ツリーを読取り調査した結果です。実装仕様は Root が決める前提であり、この文書は変更案ではありません。

## 要件から確定する境界

- 自動バックアップは、閲覧者セッションや画面ロック中でも **System** として保存済みデータだけを保全し、手動エクスポート権限を与えてはならない（`concept/v0.1/DankaNET_v0.1_Test_Spec.md:90`、T-AUTH-08）。
- 保存対象は DB、資産、履歴、設定を同一点でそろえたスナップショットである（同:171、T-SAFE-04）。停止中、未設定、未実行、失敗、直近成功を区別し、失敗したジョブで再試行が無限に増殖してはならない（同:172、T-SAFE-05）。
- 新しい出力を検証して確定するまでは、既存の成功バックアップを消さない。世代削除は成功確定後だけに行い、最後の復旧可能なコピーを消さない（同:173-174、T-SAFE-06/07）。
- `MaintenanceRun` は実行履歴で、成功履歴だけでは `ContentChangeSequence` を増やさない。監査シーケンスはスナップショットが含む監査終端を示す（`concept/v0.1/DankaNET_v0.1_Data_Design.md:379,383`）。

T-SAFE-13 のジャーナル、ポインタ更新、復旧開始時の整合性は Root の別スコープです。ここでその試験や状態機械を重複して増やしません。

## 現在再利用できる実装

|既存の境界|行|使う理由と制約|
|---|---:|---|
|`MaintenanceRun`|`src/Danka.NET.Domain/Records/MaintenanceRun.cs:3-12`|Kind、TriggerKind、SnapshotSequence、時刻、Status、出力参照、エラーを既に保持できる。担当者列はないため、自動実行の主体は監査側で System と表す。|
|`ProtectionSettings`|`src/Danka.NET.Domain/Records/ProtectionSettings.cs:3-11`|`BackupTarget`、間隔、保持件数を永続化する場所である。`LastRecoveryVerifiedAtUtc` は復旧鍵の検証時刻であり、バックアップ最終成功時刻に転用しない。|
|設定制約|`src/Danka.NET.Infrastructure/Storage/SystemSchema.cs:26`|間隔は 1–1440 分、保持件数は 1–1000 と既に制限される。未設定は `BackupTarget == null` で表現できる。|
|手動バックアップ|`src/Danka.NET.Application/Storage/WorkspaceProtectionService.cs:9-12,23-42`|`BackupAsync` は `Permission.BackupOrRestore` とセッションの Capture/Commit を必須にする。自動実行でこの経路をそのまま呼ぶと T-AUTH-08 に反するため、アーカイブ出力部分だけを再利用する。|
|出力と確定|`src/Danka.NET.Infrastructure/Storage/WorkspaceArchiveWriter.cs:18-19,26-30,62,99-101,173-190`|`StageBackupAsync` はスナップショット、書込み、読戻し検証を終えてから staged output を返す。`Complete` 前に世代削除や成功履歴を確定しない。既存の宛先検証は単一の `.dankabackup` ファイルを受け取るため、設定値をディレクトリにするかファイルにするかは未決定である。|
|同一点スナップショット|`src/Danka.NET.Infrastructure/Storage/WorkspaceSnapshot.cs:20-23,32-70`|SQLite backup、コミット済み ContentSequence、Audit 最大 Sequence、資産、復旧鍵リングを取得する。自動保全はこの経路を使い、別の列挙で DB と資産を組み立て直さない。|
|通常の書込み確定|`src/Danka.NET.Infrastructure/Storage/SqliteWorkspaceTransaction.cs:30-41`|この `Commit` は ContentChangeSequence を増やし、監査と Receipt を同時に追加する。MaintenanceRun 成功だけには使えない。履歴専用の小さい DB 更新経路が必要である。|
|開いているワークスペースの寿命|`src/Danka.NET.Infrastructure/Storage/LocalWorkspaceManager.cs:23,128-133`|`IsOpen` と `UseWorkspaceAsync` を用いて、開いている世代だけで writer を実行できる。停止中にスケジュールを再開したり、閉じた DB を直接開いたりしない。|

## 最小の実装スコープ

### 必要な公開境界

ホストが呼び出す公開境界は、`RunDueBackupAsync` のように「一回だけ期限判定して実行する」メソッドと、その結果だけで足ります。周期タイマーや新しいジョブフレームワークを公開 API にしないでください。結果は少なくとも `Succeeded`、`NotConfigured`、`NotDue`、`WorkspaceClosed`、`Failed` を区別する必要があります。これにより、T-SAFE-05 の表示・起動時判定とテストが、`MaintenanceRun` の成功行だけに依存しません。

実装は `TimeProvider` と既存の `IWorkspaceArchiveWriter.StageBackupAsync` を使い、ホストのタイマーまたは起動フックが一回ずつ呼びます。同一プロセスの重複 tick は、サービス内部の最小の排他で防ぎます。公開リポジトリ、汎用 scheduler、追加依存は不要です。

`BackupTarget` は現時点で文字列しかなく、writer は単一出力ファイルを要求します。保持世代を成立させるため、Root は設定値が「検証済みの出力ディレクトリ」なのか「単一ファイル名」なのかを固定する必要があります。前者なら各 run が一意な `.dankabackup` 名を作れます。後者では既存 writer が上書きを許さないため、世代保持は成立しません。この表現は調査範囲では未知です。

同様に、Data Design は保持期間も P0 で決めるとする一方、現行設定には件数しかありません（`concept/v0.1/DankaNET_v0.1_Data_Design.md:375`）。今回を件数保持に限定するか、期間設定を追加するかは Root の仕様決定が必要です。最終成功は `MaintenanceRun` の `Succeeded` 行から求め、Recovery の検証時刻は使いません。

### 実行と永続化の順序

1. `BackupTarget`、ワークスペースの open 状態、期限を確認する。未設定・未期限・停止中は成功行を追加せず、呼出結果で区別する。
2. 実行する場合だけ、`Kind=Backup`、`TriggerKind=Scheduled` または `Startup`、`Status=Running` の `MaintenanceRun` を作る。開始時に読んだ sequence と、writer が返す実際の `SnapshotContentSequence` が異なり得るため、確定時には後者を保存する。
3. `StageBackupAsync` の verified staged output を得る。失敗・取消・最終 rename 失敗では `Failed` に更新し、過去の成功ファイルも保持世代も変更しない。
4. `Complete` の成功後に `Succeeded` と output reference を永続化し、その後でだけ保持件数を適用する。削除候補はアプリが作った確定済みバックアップだけに限定し、削除後にも少なくとも一つ成功世代が残ることを確認する。

MaintenanceRun の開始・成功・失敗更新は、`SqliteWorkspaceTransaction.Commit` を通さない小さい履歴専用経路にします。理由は同メソッドが必ず ContentChangeSequence を増やすためです（`SqliteWorkspaceTransaction.cs:36-38`）。この経路は `MaintenanceRun` と必要な監査だけを同じ SQLite transaction で更新し、business revision や `OperationReceipt` を生成しません。

### System 監査とシーケンス

自動バックアップに監査を残す場合、`ActorKind.System`、`ActorUserId=null` とし、対象の設定値、復旧コード、鍵、宛先の秘密部分を監査本文に入れません。`SqliteAuthenticationGateway` の System actor 使用例は `src/Danka.NET.Infrastructure/Storage/SqliteAuthenticationGateway.cs:65-68` にあります。

監査行を作るなら、その Audit Sequence は通常どおり増えてよい一方、MaintenanceRun 成功だけで ContentChangeSequence を増やしてはなりません。スナップショット側は writer が読む Audit 最大値を保持するため、成功監査をアーカイブ確定後に書くと当該バックアップには含まれません。この順序を仕様として受け入れるか、監査を開始時に書くかは Root が決める必要があります。いずれも新しい監査行自身を理由に次回バックアップを期限前に実行してはいけません。

## 少数の焦点試験

既存の writer の出力失敗・取消の基本挙動は `tests/Danka.NET.Infrastructure.Tests/Storage/WorkspaceArchiveWriterTests.cs:21-76` にあるため、codec 試験を作り直しません。追加は次の三つにまとめられます。

1. `WorkspaceMaintenanceTests` の期限到来ケース: 閲覧者またはロック相当の session でも System trigger が実行され、保存済みのスナップショットが出力される。`MaintenanceRun` は `Succeeded`、実際の snapshot sequence、出力参照を持ち、ContentChangeSequence は増えない。手動 `BackupOrRestore` permission は要求しない。
2. 同じ fixture の失敗と保持ケース: 既存成功世代を一つ用意し、書込み・検証・最終確定の各失敗を注入する。run は `Failed`、旧ファイルは残り、保持削除は起きない。新しい verified success の後だけ件数を適用し、最後の成功コピーを残す。
3. 判定ケース: target 未設定、未期限、ワークスペース停止中、外部 target 切断をそれぞれ結果で区別する。成功履歴を偽造せず、再開時には一度だけ実行できる。起動 trigger も同じ判定経路を使う。

T-SAFE-13 の途中停止と世代ポインタの試験は Root の journal 試験で担保し、この三試験には追加しません。

## 未確定事項

- `BackupTarget` の物理的意味、世代名の規則、保持期間の設定値は現行モデルから確定できない。
- スケジューラがどの host lifecycle で起動・停止するか、外部 target の切断をどの例外分類で UI に示すかは調査対象外である。
- 今回はビルド、テスト、restore、native 実行を行っていない。実行成功は主張しない。

## 調査記録

- task: `maintenance-scope`
- revision: `1`、run: `resume-full-20260921`
- 基準 SHA: `febbc042ba46f3809088f8d5a05faf40ff55563f`（依頼値。Git 操作は禁止のため未検証）
- 読取り SHA-256:
  - `MaintenanceRun.cs` `45985661564D40A232118D1D0FEFA3F60ABC3C2EAFEC51F79A03B62895A3E015`
  - `ProtectionSettings.cs` `BF80A6D48731386319270A0D19EDF16D52BFC27F5B780A0303A5E8E41E7E39AE`
  - `WorkspaceProtectionService.cs` `46131EC55D22FE214FFB50B584C4A55DDD6F74D8ACB1BE31A4B9456B28D1B5C6`
  - `WorkspaceArchiveWriter.cs` `7A5EFC009CD4C37D7433395767C1F4C1311E1697728C20E863E3CB24DE3FDC6D`
  - `SqliteWorkspaceTransaction.cs` `E7E769142273F8D6289A0E5B903D7F7E09C61F8AF0A8A4C9A28319F1427F44AF`
  - `WorkspaceSnapshot.cs` `726A5D8E4A69147778D4D1CBED131E7C2311ADC1EA160A2B09CDBE384C59922E`
- 変更したパス: `artifacts/fleet-mvp/resume-full-20260921/maintenance-scope.md` のみ。
