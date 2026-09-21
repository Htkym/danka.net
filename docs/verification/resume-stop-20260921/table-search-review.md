# table-search-review rev1

結論: 修正が必要です。固定対象は `b240da1bd70629f165bb303ceccac584a64add46`、入力マニフェストは `8C1702D59D59E0A015ED5AC00312E427F11EDFB86E21BB95910F1B08D1E879EB` で、記載された6ファイルの SHA-256 はすべて一致しました。比較元の revision/diff は指定されていないため、固定 revision の契約レビューとして実施しています。

## Findings

### Medium: AppUser で除外した認証状態が AuditEvent から再び出力される

- 場所: `src/Danka.NET.Infrastructure/Storage/PortableTableCodec.cs:16-19,58,127-145,385`、補助根拠 `src/Danka.NET.Infrastructure/Security/SqliteAuthenticationGateway.cs:48-71`
- 期待: CredentialHash、FailedAttemptCount、LockoutUntilUtc など、可搬形式から除外すると定義した認証情報・認証状態は、別テーブルの JSON にも含まれないこと。
- 実際: `AppUserSecretColumns` は AppUser 行だけに適用されます。認証の成功・失敗で追加される AuditEvent の `BeforeAfterJson` には `FailedAttemptCount` と `LockoutUntilUtc` が入り、AuditEvent は全列をそのまま `data/auditevent.jsonl` へ書き出します。
- 再現条件: 既知利用者に対して認証成功または認証失敗を1回発生させ、その後に AuditEvent の portable JSONL を出力すると、利用者 ID、認証結果、失敗回数、ロックアウト期限が残ります。AppUser JSONL に同じ列がないことだけを確認しても防げません。
- 影響: パスワードハッシュ自体は出ませんが、明示的に除外した認証状態と認証履歴が可搬物へ漏れます。可搬物を受け取る主体に不要なセキュリティ情報を渡すため Medium とします。
- 既存の防御: `PortableTableCodecTests.cs:43-44` は AppUser JSONL のみを検査します。認証 AuditEvent を作成して AuditEvent JSONL を検査する防御はありません。

### Medium: GUID と時刻の論理型を検証せず、後から EF が読めない行を commit できる

- 場所: `src/Danka.NET.Infrastructure/Storage/PortableTableCodec.cs:298-311,337-356`、補助根拠 `src/Danka.NET.Infrastructure/Storage/DatasetSchema.cs:76-84`
- 期待: 固定 portable-v1 の ID と timestamp は、それぞれ有効な GUID と厳密な UTC DateTimeOffset 表現だけを受け入れ、異常値は caller の transaction を commit する前に拒否すること。
- 実際: codec は SQLite の物理型だけを見ます。GUID と DateTimeOffset はどちらも `TEXT` なので、`"not-a-guid"` や `"yesterday"` も `ReadJsonValue` を通過します。GUID の DB 制約は empty GUID との不一致だけで、時刻の書式制約はありません。外部キーの両側に同じ不正文字列を置けば FK も満たせますが、その後 EF が Guid または DateTimeOffset へ変換すると materialize に失敗します。
- 再現条件: exporter が生成した完全な Person 行で `Id` を `not-a-guid`、`CreatedAtUtc` を `yesterday` に置換し、caller-owned transaction 内で import して commit します。現行の primitive JSON type と SQLite TEXT 制約は満たすため、codec 自身は拒否しません。
- 影響: 互換性不良または既に論理破損した認証済み archive を復元すると、復元成功後のデータセットを通常の EF 経路で開けなくなります。archive の暗号学的完全性は、値の論理型を保証しません。
- 既存の防御: enum、revision、FK などの DB 制約は一部を拒否します。GUID 書式と DateTimeOffset 書式の防御、および対応するテストはありません。この反例は静的に確認し、実行再現は割り当ての build/test 禁止に従い未実施です。

### Medium: 30テーブル往復という受入条件を現在のテストが立証しない

- 場所: `tests/Danka.NET.Infrastructure.Tests/Storage/PortableTableCodecTests.cs:16-69`
- 期待: 30テーブルすべてについて、代表的な非既定値を持つ行を同一の deferred-FK transaction で往復し、ID、外部キー、revision、CreatedAtUtc/UpdatedAtUtc と業務時刻、raw Unicode、BLOB/REAL/INTEGER/TEXT/NULL を照合すること。
- 実際: inventory の30件と列一覧は全テーブルで検査しますが、データ行を export/import するのは Person と AppUser の各1行だけです。復元後に照合するのは Person の ID、Unicode 名、日付原文と AppUser の基本属性・置換認証状態で、FK、revision、通常 timestamp、複合キー、BLOB/REAL、循環 FK は照合していません。
- 反例: MapDocument と MapRevision の循環参照、MapShape の複合キー、AuditEvent.Sequence、AssetDescriptor の BLOB/長さ、各 timestamp のいずれかを codec または schema 側で壊しても、現行2テストは inventory の列名が残る限り成功し得ます。
- 影響: 復元はデータ完全性への影響が大きく、既存の限定テスト成功を全30表の復旧証明として扱えません。実装は共通 codec を使うため重複テストは不要ですが、少なくとも全テーブルを含む1つの代表データセットによる往復が必要です。
- 既存の防御: `ReadSchemasAsync` の列集合一致と物理型検査は schema drift を早期拒否します。これは実データの値、参照、時刻を往復できる証明にはなりません。

### Low: 検索テスト名が保証する「voided relations」に voided interment が含まれていない

- 場所: `tests/Danka.NET.Infrastructure.Tests/Storage/BurialServiceTests.cs:16-43`、対象実装 `src/Danka.NET.Infrastructure/Storage/SqliteBurialRepository.Search.cs:21-30`
- 期待: current の BurialRight と IntermentRecord だけが氏名検索へ寄与し、どちらの Voided 行からも墓所が返らないこと。
- 実際: テストは Voided BurialRight の保持者だけを negative case にします。Voided IntermentRecord は作られないため、実装行30から `record.Status == CurrentRecordStatus.Current` が欠落してもこのテストは成功します。
- 反例: current interment とは別の墓所に、同じ故人を参照する Voided interment だけを置き、故人名で検索します。期待は0件ですが、status predicate の回帰があるとその墓所が返ります。
- 影響: 現行実装の predicate は正しく、確認した範囲に現在の検索欠陥はありません。将来の退行を検知できない限定的なテスト欠落なので Low とします。
- 既存の防御: 実装は Person/alias/household/deceased と soft-delete を確認し、BurialRight と IntermentRecord の両方で Current を要求しています。並び順は CodeKey、BurialSiteId、NumberingScopeNodeId、Id で安定し、Skip/Take まで IQueryable のまま server query になります。呼び出し側は `skip >= 0`、`1 <= take <= 100` を検証します。

## 確認できた契約

- portable-v1 は固定30テーブルを列挙し、実 DB のテーブル集合・列集合・SQLite 物理型が一致しない場合に拒否します。
- JSONL は1行8 MiBまで、strict UTF-8、空行・欠落列・重複列・未知列・未知パス・JSON primitive type 不一致を拒否します。値は固定 schema から生成した INSERT の parameter にのみ設定されます。
- AppUser の6認証列は AppUser JSONL と schema columns から除外され、import 時に使用不能 hash、初期 profile/security version、Unix epoch、失敗0、lockout null に置き換わります。ただし Finding 1 の AuditEvent 経路が残ります。
- `ImportTableAsync` は EF entity を再生成せず raw SQLite 行を挿入し、自ら transaction を開始・commit・rollback しません。caller は空の適合 schema 上で1つの transaction を所有し、最初に `PRAGMA defer_foreign_keys = ON` を設定し、全テーブル import 後だけ commit する必要があります。部分失敗時の rollback、既存 seed 行との競合、管理者の新 password 設定も restore service 側の責任です。完全な restore 配線が未実装であること自体は codec の局所欠陥として数えていません。
- 関連検索は live Person、live alias、current DharmaName、live Household と link、live Deceased と link をたどり、current BurialRight/IntermentRecord だけを対象にします。検索値は `SearchText.Normalize` 後に EF query の parameter となります。

## Evidence and limits

- 読み取り対象: 固定マニフェスト6ファイル、`BurialService` の入力・paging 制約、関連 domain/schema、認証 AuditEvent 生成、既存の限定検証ログ。
- 現在の turn では build/test/native 実行、restore 配線、Git 操作、ネットワーク操作を行っていません。指定制約のため再現結果は静的コード証拠で、現在 revision の実行確認は unverified です。
- 既存ログ `docs/verification/pause-20260921/portable-table-test-4.log` は2テスト成功・警告0を示しますが、コマンド全文と全30表データ往復は含みません。過去の `artifacts/fleet-mvp/related-space-search-test-1.log` は修正前の失敗で、現在ファイルの成否には使っていません。
- 修正後は、認証 AuditEvent を含む portable export、論理型異常、30表代表データ往復、voided interment の focused tests を追加し、この影響範囲を再レビューする必要があります。

## Commands

すべて exit code 0: `Get-Content`、`rg`、`Get-FileHash` による読み取りと SHA-256 照合。ソース、テスト、設定は変更していません。
