# 鍵と認証付き包装の実装契約

Root所有。2026-09-19。担当はInfrastructure/Protectionと対応試験だけ。DB・UI・Repository・バックアップファイルの実装は別作業とする。標準AesGcm、RandomNumberGenerator、CryptographicOperations、Windows DPAPI CurrentUserを使い、独自の暗号アルゴリズムやパスワードハッシュを作らない。

namespaceはDanka.NET.Infrastructure.Protection。public型は1ファイルずつ。ログ・例外・ToStringに秘密や元入力を入れない。APIや形式を変える必要があればRootへ返す。

## AuthenticatedEnvelope

static class。MaxPlaintextLength=64*1024*1024、Profile="aes256gcm-v1"。

- Encrypt(ReadOnlySpan<byte> plaintext, ReadOnlySpan<byte> key, ReadOnlySpan<byte> context):byte[]
- Decrypt(ReadOnlySpan<byte> envelope, ReadOnlySpan<byte> key, ReadOnlySpan<byte> context):byte[]

keyは32byte、contextは1..4096byte、本文は0..64MiB。形式はASCII magic DNETAE01（8byte）、ランダムnonce（12byte）、本文長（8byte unsigned little endian）、暗号文（本文長）、tag（16byte）。AADはヘッダー28byteとcontextをこの順に連結する。contextはファイルに自動保存しない。形式・版・長さ・上限・余剰を先に検査し、次に認証する。Decrypt失敗時は途中の平文バッファをzeroにする。切断、追記、改変、別context、誤鍵は成功しない。nonceは毎回新規生成。空本文も認証する。

この上限は単一素材・鍵包装用であり、大きいバックアップを丸ごとメモリへ載せるAPIとして使わない。ストリーミング包装は別契約で実装する。

## DatasetKeys

sealed class IDisposable。Create(Guid datasetId):DatasetKeys は空でないDatasetIdと新規KeyIdを持つ。DatabaseKey、AssetKey、BackupKeyは別々のRandomNumberGenerator生成32byteで、読取り専用Span<byte>として公開する。内部でのみ96byteへ直列化・復元できる。DatasetId:Guid、KeyId:Guidは公開。Disposeは冪等で内部鍵をzero、以後の鍵アクセスはObjectDisposedException。ToStringは型名だけにする。所有者が使用中にDisposeしない契約とし、別コンポーネントへ共有所有権を渡さない。

## WrappedKeyRingとCreatedKeyRing

WrappedKeyRingはsealed record、Version:int=1、DatasetId:Guid、KeyId:Guid、RecoveryWrappedPayload:byte[]、LocalProtectedPayload:byte[]。秘密の平文は含まない。JSON入出力可能な固定の値。ToStringは型名だけにする。認証前にVersion・ID・包装サイズを検査する。

CreatedKeyRingはsealed class、Keys:DatasetKeys、KeyRing:WrappedKeyRing、RecoveryCode:string。ToStringは型名だけにする。呼出元がKeysを所有しDisposeする。RecoveryCodeは初回表示のためだけに返し、保存・ログへ渡さない。

## KeyProtection

static class。

- Create(Guid datasetId):CreatedKeyRing。独立random32byte回復鍵を作る。RecoveryCodeは64桁の大文字hexを4桁ごとにハイフン区切り。回復鍵で96byte鍵束をAuthenticatedEnvelopeへ包装し、日常用にはDPAPI CurrentUserで別包装。DatasetId/KeyIdを両者の認証context/entropyへ束縛する。
- UnlockLocal(WrappedKeyRing ring):DatasetKeys。DPAPI CurrentUserから取り出して復元し、rawバッファはzero。
- UnlockRecovery(WrappedKeyRing ring,string recoveryCode):DatasetKeys。元PCのDPAPIを使わず回復鍵だけで復元する。入力はASCII hexとハイフン/空白だけを認め、復号した回復鍵とraw鍵束はzero。利用者パスワードを鍵へ流用しない。
- RewrapLocal(WrappedKeyRing ring,DatasetKeys keys):WrappedKeyRing。DatasetId/KeyId一致を検査し、回復包装を維持して現在Windows利用者の包装を作り直す。

context/entropyの正確な形式はUTF8の "Danka.NET/keyring/v1/" + DatasetId.ToString("D") + "/" + KeyId.ToString("D")。回復鍵は毎回新規でDB/素材/バックアップ鍵と共用しない。間違った回復コードを例外へ埋め込まない。最小機能として鍵ローテーションUIは今回の担当範囲外。

## 受入

既存xunitで用途・IDの混同、誤鍵、nonce差、全ヘッダー/本文/tag改変、切断/追記、上限、不正回復コード、同一OSでのDPAPI往復、ローカル包装を破損させても回復鍵のみで復元できること、再包装、Disposeを検証する。実際のWindowsDPAPIを通す。別PCはユーザーが受入条件から除外したため、同PCの隔離環境によるimport/exportの試験へ後続で接続する。これはバックアップ全体や認証/権限の完成を意味しない。

検証command_ref=protection-tests: RTK test tests/Danka.NET.Infrastructure.Tests/Danka.NET.Infrastructure.Tests.csproj -c Release --filter FullyQualifiedName~Protection --logger trx --results-directory artifacts/protection-tests。ログとSHA256、実行revision、exitcode、未終了commandを返す。
