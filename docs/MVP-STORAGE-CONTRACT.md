# 保存モデルとデータ移行

現行はスキーマ 3、検索キー 2。旧形式 1 と 2 は管理者が確認し、別世代で順に更新する。バックアップと可搬形式も元の形式で内容を検証してから現行形式へ進める。不明な形式を読み飛ばさない。列の追加、読み取り、移行と可搬形式の対応は `DankaDbContext`、`DatasetSchemaUpgrade`、`PortableTableCodec` と復旧試験を合わせて確認する。

台帳を開くたびにスキーマ、暗号設定とメタデータを確認する。全ページの検証は復旧・更新と保全の「整合性を点検」で行う。通常の接続は暗号化 WAL、`synchronous=NORMAL`、`cache_size=-32768` を使う。プロバイダーのプロセス共通プールは無効にし、同じ世代と有効なセッションでのみ待機接続を最大2本まで再利用する。ロック時は待機接続を閉じ、使用中の古い接続は戻り次第破棄する。鍵の解放条件は[状態モデル](../tests/properties/README.md)を参照。

共通Entity/SoftDeletableEntityはC#の共有プロパティだけで、継承用テーブルを作らない。部分日付は所有する表の接頭辞付き列へ保存し、独立日付表や主要関係のJSON化をしない。

Infrastructure.Storage.DankaDbContextは4領域のschemaを統合する。enumは既知文字列、FKはRESTRICT、部分一意索引、CHECK、原文列と派生検索キー、Revisionの競合制御を持つ。日付はEF owned valueとして親のRevisionを共有する。SaveChanges/Asyncは更新番号とUTC作成更新日時を設定し、日付だけの変更でも親のRevisionを増やす。

MapShapeの保存には、同じDbContextで期待Revisionを持つ下書きMapRevisionを取得しておくことを必須にする。図形だけの変更でも親Revisionを更新する。親を未取得のままの保存と、公開済みの図形変更は拒否する。GuideTemplateResourceも同じく親設定の競合tokenを必須にする。Applicationは画面で保持した期待Revisionと読み直した値の一致を検査し、保存層は取引中の二writer競合を拒否する。

実装したDB制約の範囲は、元データ設計のDB列と索引である。循環・同施設・有効な参照先、最後の管理者、公開版/確認済み規則の内容不変、現行の納骨種別と移動元の制約はApplicationの専用操作で実装する。UIへ直接DbContextを渡さない。schema試験のDB直接操作はApplication権限を通る製品機能の成功を意味しない。

暗号化DB上で部分日付/Unicode/多世帯往復、不正な実在日・未知enum・FK・故人重複、所有日付の追加/削除/競合、番号範囲、地図下書き一意/形状、監査失敗時の取引rollbackを検証した。日付共有Revisionの不一致を修正した。削除試験はEF側が先に拒否したため、DB自身のRESTRICTを検査する直接DELETEに変更した。通常製品の物理削除を許す変更ではない。

## 次に必要な処理

Applicationが認証済みセッション、入口/確定前の権限、同一OperationIdの照合、Revision、業務/監査/OperationReceipt/ContentChangeSequenceの同時確定を担う。Repository/Queryは必要な集合だけ取得する。すべての保存表・素材・版をexport/import対象一覧へ登録し、認証秘密は通常可搬から除く。importは保存時の日時・Revisionを勝手に採番し直さない専用経路を使用し、通常更新と分離する。

schemaVersion=1は開発中。実データや配布版の移行を実施したという主張ではない。既存の保存一式にEnsureCreatedを呼んで修復・上書きしない。初期化は新規隔離世代だけへ行い、既存を開く時はschema/鍵/整合性を検証してから利用する。

参照: https://learn.microsoft.com/en-us/ef/core/modeling/table-splitting （所有型の共有競合token）、https://learn.microsoft.com/en-us/ef/core/saving/concurrency 。実際のSQLite構成で検証している。
