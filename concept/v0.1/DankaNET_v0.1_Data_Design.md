# Danka.NET v0.1 データ設計書
## 論理モデル・保存制約・可搬形式

| 項目 | 内容 |
|---|---|
| 文書版 | Design 0.1.0-draft.1／2026年9月16日 |
| 親設計 | [Danka.NET v0.1 設計書](DankaNET_v0.1_Design.md) |
| 対象 | P1-02〜P1-10。P0で採用DB・暗号化構成を検証する |
| 性格 | Plan §7〜8の具体化案。以下のテーブル・項目名は本設計による提案 |
| 非対象 | 実行済みDDL、生成済みマイグレーション、既存実装から抽出したERではない |

本書の型・制約は論理契約を示す。実際のEF Coreマッピング、SQL、暗号化製品の接続設定はP0決定後に作成・試験する。全項目に将来機能を詰め込まず、v0.1で必要な情報と、後から破壊しない識別・関連を定義する。

---

## 1. 共通規約

### 1.1 型・Null・版

| 表記 | 論理型／SQLite保存案 | 規約 |
|---|---|---|
| `Id` | GUID／TEXT | アプリ側で生成する安定ID。文字列表現を統一。復旧・書出しで変更しない |
| `Id?` | GUIDまたはnull／TEXT | 空文字をnullの代わりに使わない |
| `Text` | Unicode文字列／TEXT | 原表記は保持。表示前の切詰めは文字境界を守る |
| `Text?` | 文字列またはnull | 原資料の空欄と不明の意味を必要な診断と分ける |
| `Int` | 符号付整数／INTEGER | 年、連番、版。範囲を検証 |
| `Real` | 有限浮動小数／REAL | 地図用。NaN、無限大は不可。金銭には転用しない |
| `Bool` | 真偽／INTEGER 0・1 | 業務上の不明をfalseで代用しない |
| `UtcInstant` | UTC日時／固定書式TEXT | 作成・更新・監査の時刻。業務日付と分離 |
| `LocalDate` | 西暦年月日／ISO形式TEXT | 確定した日付だけに使用。部分日付は専用成分 |
| `Enum` | 既知の文字列／TEXT | 数値の順序へ依存しない。未知値は復旧検査で拒否 |
| `Json` | 形式版を持つJSON／TEXT | 監査差分等の限定用途。主要な業務関連をJSON内だけに埋めない |

通常の単独テーブルは`Id`を主キーとする。全DBを一つのDatasetとし、各行へ将来用TenantIdを追加しない。書出しの各ファイルはマニフェストのDatasetIdに所属する。

可変行は原則`CreatedAtUtc`、`UpdatedAtUtc`、`Revision >= 1`を持つ。集約内の行は親集約のRevisionで一括制御してよい。論理削除する表には`IsDeleted`、`DeletedAtUtc?`、`DeletedByUserId?`、`DeleteReason?`を持つ。下記でStatusを定義した履歴・版・保護系は、そのStatusを用い、汎用IsDeletedを重ねない。

すべての外部キーは参照先を検査し、原則`RESTRICT`で扱う。論理削除は外部キー制約では防げないため、有効な参照先かをApplicationでも検査する。主キー・元IDを更新して番号変更や訂正を表現しない。

### 1.2 業務識別と表示値

世帯名・人名・区画番号を主キーにしない。区画の番号は番号範囲内だけで一意とし、別墓地・別エリアの同番号を許容する。原文と検索用キーは別列に持つ。

検索キーの初期案は、前後空白、全半角、英字の大小、読みのひらがな／カタカナを検索専用にそろえる方式とする。元の名前を別字体に置換しない。キー規則を`SearchNormalizationVersion`として保持し、再構築可能にする。区画番号は先頭ゼロや区切り文字を勝手に除去せず、番号体系の最終規則をU05で確認する。

### 1.3 不変条件の実装箇所

| 不変条件 | DB | Domain／Application |
|---|---|---|
| 必須列・FK・重複関連・番号範囲内一意 | NOT NULL、FK、UNIQUE | 保存前に利用者向け診断も行う |
| 部分日付の組合せ・正当な実在日 | CHECK可能な範囲 | 暦・精度・換算根拠を検査 |
| 有限座標・図形寸法・キャンバス内 | CHECK可能な範囲 | 非有限値・変換を検査 |
| 同じ施設、階層循環、公開版変更禁止 | FKだけでは不足 | 集約の専用操作・トランザクションで強制 |
| 更新競合 | RevisionをWHERE条件に使う | 0行更新を競合として返す |
| 役割・現在関係の訂正制限 | DBだけに任せない | 全ユースケースで検査 |
| 素材・DB・出力の一貫性 | DBのみでは不足 | 保存プロトコル・マニフェスト・復旧試験 |

SQLの並行制御・マイグレーションは親設計の[T3]を参照し、SQL Serverのrowversion等を前提にしない。

---

## 2. 全体の関係

```text
Household <─ PersonHouseholdLink ─> Person ─0..1─ DeceasedRecord
                                         │          ├─ DeceasedHouseholdLink ─> Household
                                         │          └─ DeceasedPersonLink ────> Person
                                         └─ DharmaNameRecord

BurialSite ─> LocationNode（省略可能な木）─> BurialSpace
                                                   ├─ BurialRight ─> Household / Person
                                                   └─ IntermentRecord ─> DeceasedRecord

MapDocument ─> MapRevision ─> MapShape ─> BurialSpace
                      ├─ 背景AssetDescriptor
                      ├─ 来訪者背景Approval
                      └─ 図形に結び付くMapVerificationRecord

MemorialRuleSet ─> MemorialRuleItem
年忌候補 = 規則版 × 過去帳入力から算定するDTO（予約・請求ではない）
```

Personは生存家族・故人・使用者等で共有する。故人を世帯ごとに複製しない。DeceasedHouseholdLinkは故人と家の関係、DeceasedPersonLinkは故人と個別関係者・施主の関係であり、PersonHouseholdLinkとは意味が異なる。これらから複雑な家系図や案内先業務を自動生成しない。

---

## 3. 名簿・過去帳

### 3.1 Household／世帯（論理削除）

| 列 | 型 | 用途・制約 |
|---|---|---|
| Id | Id | 主キー |
| DisplayNameRaw | Text | 家の表示名。必須 |
| ReadingRaw／SearchKey | Text?／Text | 読み原文／派生検索キー |
| PostalCodeRaw／AddressRaw／PhoneRaw | Text? | 数値化しない |
| DistrictId／CategoryId | Id? | BasicLookupの地区／区分を参照 |
| RepresentativePersonId | Id? | 最小の代表者。PersonHouseholdLinkとの一致を同時保存で検証 |
| NoteRaw | Text? | 内部メモ。案内PDFへ出さない |

家族・故人・墓所の一覧を逆参照で表示する。家の代表者と別送付先等の一般化は未回答A04/A05として残す。代表者を設定するトランザクションでは人物と世帯リンクも有効でなければならない。

### 3.2 Person／人物（論理削除）

| 列 | 型 | 用途・制約 |
|---|---|---|
| Id | Id | 主キー |
| NameRaw | Text | 氏名原文。空欄なら登録不可。氏名不明は確認済みの管理表示名を明示入力 |
| ReadingRaw／SearchKey | Text?／Text | 読みと検索専用キー |
| PostalCodeRaw／AddressRaw／PhoneRaw | Text? | 最小の本人連絡先 |
| BirthDate_* | HistoricalDate（任意） | 年齢参考算出に使う。必須にしない |
| NoteRaw | Text? | 内部メモ |

故人であることは有効なDeceasedRecordとの関連から判断し、独立したIsDeceasedフラグと二重管理しない。既存人物を故人として登録するときは同じPersonIdを使用する。

### 3.3 PersonSearchAlias／旧姓・検索別名（論理削除）

| 列 | 型 | 用途・制約 |
|---|---|---|
| PersonId | Id | Person参照 |
| Kind | Enum | FormerSurname / SearchAlias |
| TextRaw／ReadingRaw | Text／Text? | 原文と読み |
| SearchKey | Text | 派生検索値 |

A02に必要な検索別名であり、A03の改姓・住所の業務履歴を再現するものではない。重複別名は警告または同一組合せの登録を拒否し、自動人物統合はしない。

### 3.4 PersonHouseholdLink／人物と世帯（論理削除）

`PersonId:Id`、`HouseholdId:Id`、`RelationshipRaw:Text?`、`NoteRaw:Text?`。有効な`(PersonId, HouseholdId)`を一意とする。続柄は家に対する原表記であり、必須の父母スロットや家系推定にはしない。

### 3.5 DeceasedRecord／過去帳（論理削除）

| 列 | 型 | 用途・制約 |
|---|---|---|
| Id | Id | 主キー |
| PersonId | Id | 一意。人物との1対0..1。削除後も別過去帳の新規作成より復元を優先 |
| SecularNameRaw／SecularReadingRaw | Text／Text? | 過去帳上の俗名・読み。人物表示名と異なる原記載を保持 |
| SecularSearchKey | Text | 俗名・読みから生成する検索専用キー。原記載とは別 |
| DeathDate_* | HistoricalDate | 原文・部分日付・根拠。詳しくは3.8 |
| RecordedAgeLabel | Text? | 行年・享年などの原表記名 |
| RecordedAgeText | Text? | 「八十一」「不詳」等をそのまま保持 |
| NoteRaw | Text? | 故人に関する内部メモ |

参考年齢は保存原文を上書きしない算出DTOとする。初期案は、確認済みの完全な生年月日・没年月日から「参考満年齢」を表示する。数え年・宗派固有の換算は確認なく付加しない。算出不能・生没順逆転なら理由を表示する。

### 3.6 DeceasedHouseholdLink／故人と世帯（論理削除）

`DeceasedRecordId:Id`、`HouseholdId:Id`、`RelationshipRaw:Text?`、`NoteRaw:Text?`。有効な組合せを一意とし、故人一人に複数の家を登録できる。B05の中心関係であり、Personの現在所属から自動生成・削除しない。

### 3.7 DeceasedPersonLink／個別関係者、DharmaNameRecord／法名

| 表 | 主な列 | 制約・v0.1の境界 |
|---|---|---|
| DeceasedPersonLink | DeceasedRecordId、RelatedPersonId、RelationshipRaw、RoleLabelRaw、NoteRaw | 同じ人物との関連を重複させない。役割原文を保存するだけで送付・法要業務を追加しない |
| DharmaNameRecord | PersonId、NameRaw、ReadingRaw、SearchKey、Status（Current/Voided）、CorrectionOfId? | Personに関連付ける。v0.1は有効な過去帳を持つ人物に現在法名を登録するUIのみ |

法名の訂正は監査へ残す。生前法名や専用の名前変遷UIはv0.3。人物に法名を関連付けることで、その段階でも人物IDを付け替えない。現在の法名レコードは一人物につき最大一つとする初期案で、追加の種類分けはB06の設計で判断する。

### 3.8 HistoricalDate／部分日付の値オブジェクト

所有表に接頭辞付き列として保存する。独立した「日付マスター」は作らない。

| フィールド | 型 | 意味 |
|---|---|---|
| RawText | Text? | 原記載。旧暦・和暦・日付不詳も保持 |
| SourceCalendar | Enum | Gregorian / JapaneseEra / Lunisolar / Other / Unknown |
| GregorianYear／Month／Day | Int? | 明示的に入力または人が照合した西暦成分 |
| Precision | Enum | Unknown / Year / YearMonth / FullDate |
| GregorianBasis | Enum | None / ExplicitGregorian / HumanConfirmedConversion |
| VerificationStatus | Enum | Unverified / Confirmed / NeedsReview |
| VerifiedByUserId／VerifiedAtUtc | Id?／UtcInstant? | 確認情報 |
| BasisNoteRaw | Text? | 換算・照合の根拠。内部用 |

| 精度 | 許可する西暦成分 | 計算 |
|---|---|---|
| Unknown | 年月日すべてnull | 年忌算定不能 |
| Year | 年のみ | 候補年を示せる。具体日なし |
| YearMonth | 年・月 | 候補年を示せる。具体日なし |
| FullDate | 年・月・日が有効な実在日 | 確認・閏日規則に応じて具体日を示せる |

日だけ、月日だけ等の原資料はRawTextに保存し、v0.1の算定成分として不正な組合せを作らない。Unknownでも原文の保存は可能。SourceCalendarが旧暦等で西暦成分を併記するときはHumanConfirmedConversionと確認情報を要求する。自動変換を実装済みとしない。

---

## 4. 年忌規則・算定結果

### 4.1 MemorialRuleSet／規則版

| 列 | 型 | 用途・制約 |
|---|---|---|
| Id／RuleSetCode／Version | Id／Text／Int | 識別。Code＋Versionを一意にする |
| NameRaw | Text | 管理用の規則名 |
| EffectiveFromTargetYear／EffectiveToTargetYear | Int／Int? | 候補を作る対象年への適用範囲 |
| Status | Enum | Draft / Confirmed / Retired |
| LeapDayPolicy | Enum | NeedsReview / February28 / March01 |
| ConfirmedByUserId／ConfirmedAtUtc | Id?／UtcInstant? | Confirmed時は必須 |
| ConfirmationNoteRaw | Text? | 確認した例・根拠の参照 |

Confirmed後は内容・規則項目を編集せず、新Versionを作る。廃止は新規計算での利用停止であり、過去の規則を削除することではない。対象年に複数版が合致しても黙って最新を採用せず、選択されたRuleSetIdを入力とする。

### 4.2 MemorialRuleItem／規則項目

`RuleSetId:Id`、`ItemCode:Text`、`Label:Text`、`YearOffset:Int`、`SortOrder:Int`、`IsEnabled:Bool`。Codeはセット内で一意。YearOffsetは正の整数で、算定対象の年範囲に収まることを検査する。表示名から数値を推測しない。

### 4.3 MemorialCandidateBatch／非永続DTO

| フィールド | 用途 |
|---|---|
| TargetYear、RuleSetId、RuleVersion | 計算条件 |
| InputContentSequence、GeneratedAtUtc | 入力スナップショットの識別 |
| Candidates | 故人ID、規則項目ID、関係世帯ID一覧、候補名、没年・加算年・根拠 |
| TheoreticalDate?、DateResolution | 日付確定／不詳／閏日要確認 |
| ReviewReasons | 原資料・換算・確認の診断コード |
| UnresolvedRecords | 西暦年不明等で計算できない故人と理由 |

候補画面はスナップショットのDTOを保持する。永続的な案内・法要・請求の表は作らない。入力変更連番が変わったら再計算・再確認する。候補一件の一意性は`(DeceasedRecordId, RuleSetId, RuleItemId, TargetYear)`で表す。

---

## 5. 墓所・納骨堂・現在関係

### 5.1 BurialSite／施設、LocationNode／階層

| 表 | 主な列 | 制約 |
|---|---|---|
| BurialSite | Id、NameRaw、Kind（Cemetery/Columbarium/Combined）、NoteRaw | 一寺院内の複数施設。名称を唯一識別子にしない |
| LocationNode | Id、BurialSiteId、ParentId?、Kind、CodeRaw?、NameRaw、SortOrder | 同施設内の木。循環禁止。親を辿った施設が一致 |

LocationNode.KindはRoot / Area / Building / Floor / Room / Shelf / Tierを初期値とする。各施設に一つのRootを作り、番号範囲のnullをなくす。必要な階層だけ登録し、ない階・部屋を「0」「不明」のダミー階層にしない。墓所の最終位置はBurialSpaceで表す。

階層の作成・名称修正は提供する。子や区画を持つ階層の削除・別親への再配置はv0.1の通常操作で行わず、必要性を範囲変更として判断する。番号範囲や公開図の意味を黙って変更しないための制約である。

### 5.2 BurialSpace／区画（論理削除）

| 列 | 型 | 用途・制約 |
|---|---|---|
| Id | Id | 台帳の安定ID。図形IDとは別 |
| BurialSiteId | Id | 所属施設 |
| NumberingScopeNodeId | Id | 同施設のLocationNode。必須 |
| CodeRaw／CodeKey | Text／Text | 区画番号原文／重複判定用キー |
| Kind | Enum | GravePlot / ColumbariumSlot / CollectiveSpace |
| UsageStatus | Enum | Unknown / Vacant / InUse |
| CheckStatus | Enum | Unverified / Confirmed / NeedsReview |
| CheckReasonRaw／CheckedByUserId／CheckedAtUtc | Text?／Id?／UtcInstant? | 現在の台帳・所在確認 |
| RestrictionStatus | Enum | None / Restricted / Unknown |
| RestrictionNoteRaw | Text? | 工事等。使用状況とは別 |
| NoteRaw | Text? | 内部メモ |

番号は`(BurialSiteId, NumberingScopeNodeId, CodeKey)`を一意とする。論理削除後も番号を無条件に別区画へ再利用せず、復元または明示的な訂正を選ぶ。空き・使用中は手動の業務状態で、図形未登録・未紐付け・料金から算出しない。

現在使用者／納骨記録が存在するのにVacantにする変更は拒否する。Unknownなら確認待ちとして保存可能で、アプリが自動的にInUseへ書き換えない。利用者が矛盾を確認して状態を修正する。

### 5.3 BurialRight／現在使用者の初期記録

| 列 | 型 | 用途・制約 |
|---|---|---|
| Id／BurialSpaceId | Id／Id | 区画への独立関係 |
| HouseholdId／HolderPersonId | Id?／Id? | 少なくとも一方必須。非檀家のPersonだけの使用者も可能 |
| ContactPersonId／ContactNoteRaw | Id?／Text? | H02に必要な最小連絡先 |
| EntryKind | Enum | Baseline / Correction |
| KnownSince_* | HistoricalDate（任意） | 分かっている開始原記載。登録日時で代用しない |
| Status | Enum | Current / Voided |
| CorrectsRecordId／CorrectionReason | Id?／Text? | 訂正の前記録と理由 |

世帯一つに複数墓所を関連付けられる。利用者や世帯のIdが同じでも墓所が違えば別関係。墓所に実際の承継が起きた場合はv0.2の対象であり、Baselineの上書きで代用しない。

### 5.4 IntermentRecord／現在納骨先の初期記録

| 列 | 型 | 用途・制約 |
|---|---|---|
| Id | Id | 主キー |
| DeceasedRecordId／BurialSpaceId | Id／Id | 故人と納骨先 |
| EntryKind | Enum | Baseline / Correction |
| IntermentDate_* | HistoricalDate（任意） | 既知の納骨日原記載。未記入可 |
| Status | Enum | Current / Voided |
| CorrectsRecordId／CorrectionReason | Id?／Text? | 記載訂正の関係 |
| NoteRaw | Text? | 内部メモ |

有効な同一`(DeceasedRecordId, BurialSpaceId)`を重複登録しない。**DBにDeceasedRecordId単独の一意制約を置かない**。将来の分骨・複数納骨先を保持できるためのモデル境界である。

一方v0.1の登録UseCaseは、既に別の現在納骨先がある故人へ二つ目を登録する操作を拒否する。DBが将来の関係を表せることを、v0.1で分骨業務が使えることと同一視しない。複数現在納骨先のDBレベル試験は架空fixtureで行い、通常UIの範囲外と表示する。

---

## 6. 地図・素材・確認

### 6.1 MapDocument／地図文書

| 列 | 型 | 用途 |
|---|---|---|
| Id／BurialSiteId | Id／Id | 地図文書と所属施設 |
| InternalNameRaw | Text | 内部の図名。来訪者出力へ自動流用しない |
| PublishedRevisionId | Id? | 同文書の現公開版 |
| Status | Enum | Active / Archived |

PublishedRevisionIdが指す版の所属文書・Status一致をApplicationの公開トランザクションで検証する。DB初期生成では参照の循環を扱える作成順にする。

### 6.2 MapRevision／地図版

| 列 | 型 | 用途・制約 |
|---|---|---|
| Id／MapDocumentId／Version | Id／Id／Int | 文書内Version一意 |
| BaseRevisionId | Id? | 下書きの複製元 |
| Status | Enum | Draft / Published / Superseded |
| SchemaVersion | Text | 地図の保存形式版 |
| ContentDigest | Text | 正規化した背景・配置・形状・リンク等の内容ハッシュ |
| CanvasWidth／CanvasHeight | Real／Real | 正のローカル寸法 |
| CoordinateUnit | Enum | LocalUnit。測量単位ではない |
| InternalBackgroundAssetId | Id? | 暗号化した内部表示用素材 |
| InternalBackgroundScale／OffsetX／OffsetY | Real | 画像→地図の変換。v0.1の回転なし |
| VisitorBackgroundAssetId／VisitorBackgroundApprovalId | Id?／Id? | 来訪者用の別素材と承認 |
| VisitorBackgroundScale／OffsetX／OffsetY | Real | 安全化素材を同じ座標へ合わせる変換 |
| PublicationNoteRaw | Text? | 内部確認待ちを残す理由等 |
| PublishedByUserId／PublishedAtUtc | Id?／UtcInstant? | 公開操作の記録 |
| Revision | Int | 下書き集約の競合制御 |

同文書のDraftは最大一つ、Publishedも最大一つとする。公開後は図形・座標・背景・リンクを変更しない。状態メタデータをSupersededへ移す操作だけを認める。正規化した内容ハッシュを記録し、旧版の内容不変を検査できるようにする。

### 6.3 MapShape／図形

| 列 | 型 | 用途・制約 |
|---|---|---|
| MapRevisionId＋ShapeId | Id＋Id | 複合主キー。ShapeIdは文書内の論理同一性を保持 |
| ShapeKind | Enum | v0.1はRectangleのみ |
| X／Y／Width／Height | Real | ローカル座標、幅・高さは正 |
| RotationDegrees | Real | v0.1では0固定。回転UIなし |
| BurialSpaceId | Id? | 同施設の区画リンク。未紐付けはnull |
| VerificationRecordId | Id? | 内容と照合済みかを示す確認記録 |
| DisplayOrder | Int | 重なりの描画順 |

有効な`(MapRevisionId, BurialSpaceId)`をBurialSpaceIdがnullでない行について一意にする。ShapeIdを複製するのは版複製時のみ。図形の複製操作は新ID・リンクなし・照合なしで作る。

親のCanvas内に矩形が収まることを初期案とする。境界外の入力を黙って切り捨てず、検証エラーまたはプレビュー中の制限として示す。公開版を持つ文書のCanvas変更は形状再配置を伴わず、必要なら別下書きで再照合する。

### 6.4 MapVerificationRecord／照合根拠（追記）

`Id`、`MapDocumentId`、`SourceRevisionId`、`ShapeId`、`BurialSpaceId`、`ContentDigest`、`Result(Confirmed/NeedsReview)`、`CheckedByUserId`、`CheckedAtUtc`、`ReasonRaw?`。

ContentDigestには図形種別・ローカル形状・区画ID・内部背景の素材ハッシュ／配置・Canvasを含める。図形または背景を変えると一致しなくなる。下書き複製で内容が同じなら同じ確認根拠を参照できる。新たに確認したことにはしない。

図形はあるが未紐付け、台帳はあるが図がない等の一覧は、現データから生成する診断DTOとする。公開時に残した例外理由はMapRevisionのPublicationNoteRawと監査へ保存する。大きな汎用課題管理システムは作らない。

### 6.5 AssetDescriptor／素材（不変）

| 列 | 型 | 用途 |
|---|---|---|
| Id／StorageObjectId | Id／Text | 内部識別と中立な保存ファイル名 |
| Kind | Enum | OriginalImage / InternalMapImage / VisitorMapImage / TemplateResource |
| DerivativeOfAssetId | Id? | 元素材。元画像自体の上書きは禁止 |
| OriginalFileNameRaw | Text? | 内部メタデータ。来訪者PDFの添付・名前にしない |
| MediaType | Text | 実際に検査した形式 |
| PlaintextSha256／CiphertextSha256 | Text／Text | 内容検証。元名ではなくハッシュで素材を特定 |
| PlaintextLength／StoredLength | Int／Int | 実測長。マニフェストの過大・欠落検査 |
| WidthPx／HeightPx | Int? | 画像の画素寸法 |
| CryptoProfileId／KeyId | Text／Text | 保護方式の識別子。秘密そのものではない |
| MetadataPolicy | Enum | PreservedInternal / ReencodedWithoutMetadata |

記録は最終素材ファイルが検証・確定した後に保存する。全ての保持版・論理削除が参照する素材をバックアップ対象にする。元画像は内部保存、来訪者背景は再エンコード等で別素材にし、後者だけを出力できる。

### 6.6 VisitorBackgroundApproval／来訪者背景承認

`Id`、`MapDocumentId`、`AssetId`、`PlaintextSha256`、`PlacementDigest`、`Status(Approved/Revoked)`、`ApprovedByUserId`、`ApprovedAtUtc`、`ReviewNoteRaw?`。

管理者が個人情報なし・位置対応を確認した正確な素材と配置に対して承認する。元画像の「承認済み」フラグを継承しない。画像、配置または承認状態が変われば利用不可とする。承認の撤回は監査し、過去PDFの利用者による複製を遡って消せるとは扱わない。

---

## 7. 設定・利用者・監査・ジョブ

| 表 | 主な列 | 規約 |
|---|---|---|
| DatasetMetadata | DatasetId、SchemaVersion、TempleNameRaw、ContentChangeSequence、SearchNormalizationVersion | DB内に一行。実データセットの同一性を復旧で保持 |
| BasicLookup | Id、Kind（District/HouseholdCategory）、Code、LabelRaw、SortOrder、IsActive | v0.1で必要な地区・区分だけ。参照中は削除せず無効化 |
| AppUser | Id、LoginName、DisplayNameRaw、Role、Status、CredentialHash、CredentialProfileVersion、FailedAttemptState、CredentialUpdatedAtUtc | 一意LoginName。有効な管理者最低一人。通常可搬形式へ秘密を出さない |
| ProtectionSettings | BackupTarget、IntervalPolicy、RetentionPolicy、AutoLockPolicy、RecoveryKeyId、LastRecoveryVerifiedAtUtc | 数値・保存場所はP0で確定。回復鍵そのものを保存しない |
| GuideTemplateSettings | TemplateId、TemplateVersion、PageProfile、FixedLabelProfile、ResourceAssetIds | 固定一様式の設定。自由レイアウトや一般帳票を作らない |
| AuditEvent | Id、Sequence、ActorUserId?、ActorKind、OccurredAtUtc、OperationId、EntityType、EntityId、Action、Reason、BeforeAfterJson | 追記のみ。認証秘密を含めない。業務変更と同時確定 |
| OperationReceipt | OperationId、ActorUserId、OperationKind、RequestDigest、ResultReferenceJson、CommittedAtUtc | 再実行防止。内容違いの同じOperationIdは拒否 |
| MaintenanceRun | Id、Kind、TriggerKind、SnapshotSequence、StartedAtUtc、FinishedAtUtc?、Status、OutputReference、ErrorCode? | バックアップ・復旧・書出しの実行記録。記録変更だけで無限再保存しない |

AppUserの物理的な認証ストアをDB内に置くかはADR-03で固定する。上表は論理項目であり、暗号化DBを開く前のOS鍵保護とアプリ認証の順序はP0で実証する。認証前にDBを開く構成でも、認証前の画面／UseCaseが台帳を取得できないことを必須とする。

AuditEventのSequenceはスナップショットの監査終端を特定する。ContentChangeSequenceは業務・設定等の保護すべき変更で増やすが、MaintenanceRunの成功記録だけでは増やさない。年忌の結果が古くなったかはこの粗い連番で安全側に判定する。将来の細分化をMVP必須にしない。

### 7.1 インデックス・制約の最低限

| 制約・インデックス | 対象 |
|---|---|
| 人物・俗名・読み・旧姓検索 | Person.SearchKey、DeceasedRecord.SecularSearchKey、DharmaNameRecord.SearchKey、PersonSearchAlias.SearchKey |
| 世帯の絞込み | Householdの地区・区分・検索キー |
| 関連の重複防止 | PersonHouseholdLink、DeceasedHouseholdLink、DeceasedPersonLinkの有効組合せ |
| 一人物一過去帳 | DeceasedRecord.PersonId |
| 納骨堂探索 | LocationNode(BurialSiteId, ParentId, SortOrder)、BurialSpace.NumberingScopeNodeId |
| 区画番号 | BurialSpace(BurialSiteId, NumberingScopeNodeId, CodeKey) |
| 現在関係の探索 | BurialRightのHouseholdId/HolderPersonId/BurialSpaceId、IntermentRecordのDeceasedRecordId/BurialSpaceId |
| 地図版 | MapRevision(MapDocumentId, Version)、同文書のDraft/Publishedの最大一件 |
| 図形 | MapShape(MapRevisionId, ShapeId)、同版の非null BurialSpaceId一意 |
| 監査 | AuditEvent(EntityType, EntityId, Sequence)、OperationId |
| 二重処理 | OperationReceipt.OperationId |

部分一致検索が通常の索引でどの程度効くかは実測する。v0.1で外部検索サービスや複雑な全文検索エンジンを前提にしない。FK検査が実接続で有効であることを統合試験する。

---

## 8. 可搬形式・バックアップ形式

### 8.1 形式の区別

| 形式案 | 用途 | 版 |
|---|---|---|
| `.dankabackup` | 復旧用の保護された一式 | `BackupFormatVersion`をアプリ版・DB版と別管理 |
| `.dankaexport` | JSON・CSV・素材等を保護した可搬一式 | `PortableFormatVersion`を別管理 |
| 明示許可されたフォルダー出力 | 可搬一式を直接読める形で取り出す | 同じPortableFormatVersion |

拡張子と形式名は本設計の案で、暗号包装の確定仕様ではない。暗号化方式・パラメーター・認証対象メタデータ・独立復号の手順をADR-06で定義してから「v1」を確定する。未確定の暗号形式を互換保証しない。

保護された一式は、秘密を含まない外形ヘッダーと、認証付きで保護した本体を持つ。外形は形式、暗号プロファイル、鍵ID、必要なアルゴリズムパラメーターを含む。回復鍵の平文を含めない。SHA-256だけを暗号学的な真正性の保証にせず、採用プロファイルの認証も必須とする。

### 8.2 復号後のバックアップ構造案

```text
manifest.json
payload/database/data.db
payload/assets/<asset-id>.bin
payload/keyring/recovery-wrapped-keyset
payload/runtime/compatibility.json
payload/templates/<resource-id>
```

DB・素材の暗号化を解除せず保存する方式を初期候補とする。復旧に必要な鍵束は回復情報で開ける包装済み表現とし、元PCのDPAPI形式だけに依存させない。互換性ファイルはアプリ版・DBスキーマ・暗号DB実装と版・地図形式・テンプレート版を含める。

### 8.3 可搬エクスポートの構造案

```text
manifest.json
README.ja.md
schema/portable-v1.json
data/households.jsonl
data/persons.jsonl
data/person-search-aliases.jsonl
data/person-household-links.jsonl
data/deceased-records.jsonl
data/deceased-household-links.jsonl
data/deceased-person-links.jsonl
data/dharma-names.jsonl
data/burial-sites.jsonl
data/location-nodes.jsonl
data/burial-spaces.jsonl
data/burial-rights.jsonl
data/interments.jsonl
data/memorial-rule-sets.jsonl
data/memorial-rule-items.jsonl
data/map-documents.jsonl
data/map-revisions.jsonl
data/map-shapes.jsonl
data/map-verifications.jsonl
data/visitor-background-approvals.jsonl
data/assets.jsonl
data/users-public-metadata.jsonl
data/audit-events.jsonl
data/operation-receipts.jsonl
data/maintenance-runs.jsonl
settings/dataset.json
settings/basic-lookups.json
settings/protection-policy.json
settings/guide-template.json
assets/<asset-id>.<validated-extension>
csv/households.csv
csv/deceased-records.csv
csv/burial-spaces.csv
```

上記は論理配置で、最終スキーマに採用した**全保存表・全保持素材を出力対象一覧で網羅**する。記載のない表が実装で増えたら対象追加または除外理由が必要である。暗号化されたDB・素材から読める原文と素材を可搬本体へ出し、可搬一式自体の保護と分ける。

PersonSearchAlias、BasicLookup、GuideTemplateSettings等も上記に含める。実装で保存情報を増やした場合は、この一覧とマニフェストを同時に更新する。認証秘密・暗号鍵・OS資格情報は除外し、その除外をマニフェストに明記する。監査上の利用者を解決するID・表示名・役割・停止状態は残す。

元ファイル名はメタデータに保存してよいが、ファイルの物理名には使わない。素材は各版で保持している原資料と派生物を含める。テンプレートで利用したフォントの識別名・版・取得条件は記録するが、再配布できるか不明なフォントを無条件同梱しない。

### 8.4 マニフェスト必須項目

| フィールド | 内容 |
|---|---|
| kind、formatVersion | Backup / PortableExportと形式版 |
| datasetId、createdAtUtc | 対象データセット・作成日時 |
| applicationVersion、databaseSchemaVersion | アプリとDBの対応 |
| mapSchemaVersion、templateVersions、cryptoProfileId | 地図・様式・保護方式 |
| snapshotContentSequence、snapshotAuditSequence | 対象時点 |
| entities | 表／種別ごとの全件・有効・論理削除／状態別件数 |
| files | 相対パス、用途、長さ、SHA-256、素材ID、関連ID |
| retainedRevisions | 公開・下書き・過去版のIDと対応 |
| omittedSecrets | 除外した認証・鍵項目の一覧 |
| completenessStatus | Complete以外は正式な完全書出しとして確定しない |

CSV/JSONの「取り出せる」は、アプリ外で仕様を確認できること、同版の検証ツールで関係と地図を再構成できることで試験する。通常の他社データ取込み画面をMVPへ追加しない。

### 8.5 地図行のJSON例

次は架空の単一図形の例であり、実際の完全エクスポートではない。全体スキーマでは参照先文書・版・区画・素材も必須となる。

```json
{
  "schemaVersion": "map-v1-draft",
  "mapDocumentId": "10000000-0000-4000-8000-000000000001",
  "mapRevisionId": "20000000-0000-4000-8000-000000000001",
  "shapeId": "30000000-0000-4000-8000-000000000001",
  "shapeKind": "Rectangle",
  "coordinateUnit": "LocalUnit",
  "x": 120.0,
  "y": 80.0,
  "width": 40.0,
  "height": 60.0,
  "rotationDegrees": 0.0,
  "burialSpaceId": "40000000-0000-4000-8000-000000000001",
  "verificationRecordId": null
}
```

同じShapeIdが異なるMapRevisionIdに現れるのは版の継承を表す。JSONから再構成してもShapeIdとBurialSpaceIdの区別を保つ。

### 8.6 年忌候補CSV

列の初期案は、`TargetYear`、`RuleSetId`、`RuleVersion`、`InputContentSequence`、`DeceasedRecordId`、`SecularName`、`DharmaName`、`RelatedHouseholdIds`、`RelatedHouseholdLabels`、`MemorialLabel`、`DeathYear`、`YearOffset`、`TheoreticalDate`、`DateResolution`、`ReviewReasons`とする。

UTF-8とし、日本語版Excelでの確認用出力はBOM付き・引用符と改行の規則を明記する。CSVを開く表計算ソフトで文字列が数式として評価されることを防ぐため、先頭の数式・制御文字を検査し、対象フィールドには読取用の安全化を行う。元文字列はJSON正本に保持する。安全化済みCSVを原文の完全な往復形式と扱わない。

候補内の複数世帯は安定した順序で表現する。読みやすい連結表示とは別に関連IDを残し、区切りを含む名前でもCSV構造が壊れないことを試験する。年忌CSVは来訪者向けではなく内部情報を含むため、保存権限と持出し警告を適用する。

### 8.7 復旧・検証の順序

外形ヘッダー検査→暗号認証→マニフェスト検査→ファイル数／実サイズ／展開先の検査→ハッシュ照合→対応DBスキーマと整合性→FK・図形・版・素材参照→件数照合→現用切替、の順で行う。

上限値はP0で決めてコードに設定し、マニフェストの自己申告だけを信用しない。絶対パス、`..`、同一パス重複、リンク、想定外の実行ファイルや未知スキーマを拒否する。書出しに含まれる任意SQLを実行せず、アプリ側の確認済みマイグレーションだけを使用する。

---

## 9. マイグレーションと非目標

最初のマイグレーションは台帳・保全の最低限から作り、P1-03以降で必要な表を追加する。スキーマ変更と対応書出し・復旧テストは同じ作業票で更新する。架空データ専用DBと実データDBの識別を保持し、開発用シードを実データへ自動注入しない。

将来の分骨、承継、法要、入金等の表はv0.1で一括作成しない。今回残す拡張境界は、安定ID、Personへの法名関連、故人・世帯・墓所の関係分離、IntermentRecordの独立性、地図の版と図形の分離である。未実装機能用の架空業務データや万能なJSON欄でその場しのぎにしない。

**出典：** 親設計付録Aの[P1]第5・7・8・10章、[P2]P1-02〜P1-10、および機能対応表。DB・並行制御に関する外部制約は親設計[T1]〜[T4]。本書の具体的なスキーマ・列・保存形式は設計提案であり、P0または実装試験の完了を示すものではない。
