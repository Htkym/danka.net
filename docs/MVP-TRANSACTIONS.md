# 業務保存の共通処理

Applicationのinternal WorkspaceExecutorを業務操作の保存境界とする。画面からRoleや最新UserAccessを受け取らない。AuthenticationSessionからleaseを取得し、SQLiteの同一取引がDBの利用者を読み直して入口と確定前に検査する。書込みの BEGIN IMMEDIATE は読取り前に writer を予約し、別の役割更新や同じOperationIdの書込みと直列化する。確定時はSessionのlock内で短い同期SaveChanges/commitを行う。

`ReadAsync` は `BEGIN DEFERRED` の読取トランザクションを使い、追跡不要の一覧は `AsNoTracking` と一覧用の投影で取得する。スナップショットを閉じた後もセッションと最新権限を照合する。ロック後や別の利用者に切り替わった後の結果は返さない。画像の復号・検査をデータベースのトランザクションから分離し、版や参照が変わったら結果を破棄する。

既知の要求DTOを最初のawaitより前にJSONで複製し、SHA-256の要求digestを計算する。原文のUTF-16は複製より先に検査する。キー・パスワードを含むDTOをこの経路へ渡さない。資格情報変更は [認証とセッション](MVP-AUTHENTICATION.md)の専用処理を使う。

同じOperationId・操作者・操作種類・digestの場合は、後の更新でRevisionが進んでいても元の結果を返す。一つでも異なれば拒否する。業務変更・監査・OperationReceipt・ContentChangeSequenceを一つの取引で確定し、例外・取消時は全てrollbackする。空の監査では確定できない。DTOの処理結果は保存対象のID・Revision・変更連番を含み、個人情報を受領証へ複製しない。

世帯は登録、編集、検索、単体取得、管理者による理由付き論理削除・復元を実装した。原文字列と検索キーを分離し、検索は最大100件ずつ取得する。地区・区分・代表者は有効な参照を検査する。代表者に必要な世帯リンクは同じ取引で追加する。有効な人物・故人・墓所の関連が残る世帯の削除は止める。無変更の再保存でも返却RevisionとDBのRevisionを一致させる。

一覧の取得も取引用のファクトリを使うため、書き込みの予約をともなう。長い帳票は読み取り用スナップショットを分ける。世帯、人物、故人の検索・登録・更新と権限確認は [Reactor と Zendiator の統合仕様](REACTOR-INTEGRATION.md) を参照。

実暗号化DBの11件で原文往復、再送、別内容/別操作者の拒否、古いRevision、代表者リンク、削除/復元、役割拒否、監査失敗rollback、取得待ち中の権限変更、ロック取消、監査欠落、提出後の入力変更を検査した。UIの入力保持・ロック画面・保存成功表示はまだ検証していない。
