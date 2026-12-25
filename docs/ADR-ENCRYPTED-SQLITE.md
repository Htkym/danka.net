# 暗号化SQLiteの採用記録

## .NET 11 移行後の構成

2026年12月25日、`Microsoft.EntityFrameworkCore.Sqlite.Core` を 11.0.1 に更新しました。SQLite3 Multiple Ciphers の DLL と動的プロバイダーは引き続き下記のものを使います。

生年月日や死亡日など、所有者と同じ行に保存する歴史日付には EF Core の既定の所有関係を使います。別のテーブルの行を参照する外部キーは `ON DELETE RESTRICT` とし、[スキーマテスト](../tests/Danka.NET.Infrastructure.Tests/DatasetSchemaTests.cs) で SQLite の定義と参照先の削除拒否を確認します。

## 採用時の記録

2026-09-19。Windows x64でSQLite3 Multiple Ciphers 2.5.1（SQLite 3.53.4）を採用する。MITライセンス。EF Core 10.0.12のSqlite.CoreとSQLitePCLRaw.provider.dynamic_cdecl 3.0.5で接続し、標準SQLiteの同梱bundleを使わない。

公式配布: https://github.com/utelle/SQLite3MultipleCiphers/releases/tag/v2.5.1

配布zip `sqlite3mc-2.5.1-sqlite-3.53.4-win64.zip` のSHA256は公式SHA256SUMSと一致した。

- zip: 858C4F2E9E262CACA06E6C4FAFEE62D13DD90C21B649B047F17992BF0402981E
- zip内 dll/sqlite3mc_x64.dll: 5030DECC6D914539E3B9B7E28AA4F6DE1E7161DAC6FD4B21EB02E6754D9B175E
- リポジトリ内: native/sqlite3mc/win-x64/danka_sqlite3mc.dll。公式MITのLICENSEを隣接保持する。

ロード直前にDLLのハッシュを照合する。署名の検証を行ったという主張ではない。鍵はrandom256bitを `raw:` 形式で渡す。暗号profileは `sqlite3mc-2.5.1-chacha20-raw256-v1`。接続はpoolなし、FK有効、拡張ロード禁止、trusted_schema=OFF、temp_store=MEMORY、synchronous=FULL。日常用鍵はDPAPI CurrentUserで保護し、元OS環境に依存しない回復包装を別に持つ。

架空データで実DB/WAL/SHMの非平文、誤鍵・鍵なし拒否、Unicode再読込、FK/CHECK/楽観競合、BackupDatabaseの暗号化スナップショットを試験した。3件成功。証拠は artifacts/fleet-mvp/sqlite-probe-final-2.txt と同名結果フォルダー。初回の試験用物理読取が共有モード不足で失敗したため修正し、nativeのhmac_checkが文字列を返す点を試験で明示変換した。製品側の失敗を隠す除外はしていない。

素材・鍵・完全バックアップ・import/exportの統合は後続。Windows ARM64や寺院の実PCでの導入はまだ検証していない。ユーザー指示により別PCの実機試験は完了条件から除き、同PCの隔離環境でのimport/export往復を必須にする。
