# Domainの初回実装契約

Rootが所有するAPI契約。namespaceはDanka.NET.Domain配下のCommon、Dates、Text、Memorial、Mapsとする（Root承認済み）。依存は.NET標準のみ。既存conceptのv0.1 Data Design/基本処理設計/Test Specを意味の正本にする。新機能やDB/UI/PDF実装をここへ入れない。1 public type/enumにつき1ファイルを基本にする。

## 日付と検索

- DomainIssue(string Code, string Field, string Message): sealed record。診断に入力原文や秘密を埋め込まない。
- DomainValidationException(IReadOnlyList<DomainIssue> issues): sealed exception、Issues読取り専用。固定の一般メッセージを使用。
- DatePrecision: Unknown, Year, YearMonth, FullDate。
- CalendarKind: Gregorian, JapaneseEra, Lunisolar, Other, Unknown。
- GregorianBasis: None, ExplicitGregorian, HumanConfirmedConversion。
- VerificationStatus: Unverified, Confirmed, NeedsReview。
- HistoricalDate: sealed record、引数なしで初期化可能なinitプロパティ RawText:string?, SourceCalendar:CalendarKind=Unknown, GregorianYear:int?, Month:int?, Day:int?, Precision:DatePrecision=Unknown, GregorianBasis:GregorianBasis=None, VerificationStatus:VerificationStatus=Unverified, VerifiedByUserId:Guid?, VerifiedAtUtc:DateTimeOffset?, BasisNoteRaw:string?。
- HistoricalDate.Validate(): IReadOnlyList<DomainIssue>。未知enumも拒否。精度と成分、年1..9999、実在日、暦と根拠、換算時の確認者/確認日時/根拠を検証。Unknownは成分なしで原文を保持できる。未確認の明示西暦は保存可能だが年忌で要確認。GetDateOrNull(): DateOnly?は構造が有効なFullDateのときだけ値を返す。エラーを隠して仮日付を作らない。
- AgeResult(int? Years,string? UnavailableReason): sealed record。
- AgeCalculator.Calculate(HistoricalDate? birth,HistoricalDate death): static、AgeResult。確認済み完全日付から参考満年齢だけ。原文は変更しない。欠落/不完全/未確認/逆転は理由とnull。閏日生の扱いを日本の法的年齢規則として断定しない（通常の誕生日比較による参考値）。
- SearchText.Normalize(string? value): static string。Version const int=1。nullは空文字、Trim/FormKC/ToUpperInvariant/ひらがな→カタカナを検索キーだけへ適用。元文字列は触らず、異体字・IVSを削除しない。不正UTF16はVALIDATION_FAILED。区画番号にはこの強い正規化を転用せず別の番号規則へ渡す。

## 年忌計算

- RuleSetStatus: Draft, Confirmed, Retired。LeapDayPolicy: NeedsReview, February28, March01。
- MemorialRuleItemSnapshot(Guid Id,string ItemCode,string Label,int YearOffset,int SortOrder,bool IsEnabled): sealed record。
- MemorialRuleSnapshot(Guid Id,int Version,int EffectiveFromTargetYear,int? EffectiveToTargetYear,RuleSetStatus Status,LeapDayPolicy LeapDayPolicy,Guid? ConfirmedByUserId,DateTimeOffset? ConfirmedAtUtc,IReadOnlyList<MemorialRuleItemSnapshot> Items): sealed record。Validate():IReadOnlyList<DomainIssue>。加算年1..9998、ID/codeの一意性、適用範囲、Confirmed時の確認者/時刻、未知enumを検査。
- RelatedHousehold(Guid Id,string DisplayName): sealed record。
- MemorialInput(Guid DeceasedRecordId,string SecularName,string? DharmaName,HistoricalDate DeathDate,IReadOnlyList<RelatedHousehold> Households): sealed record。
- DateResolution: Exact, YearOnly, YearMonthOnly, LeapDayNeedsReview。
- MemorialCandidate(Guid DeceasedRecordId,Guid RuleItemId,string SecularName,string? DharmaName,IReadOnlyList<RelatedHousehold> Households,string MemorialLabel,int DeathYear,int YearOffset,DateOnly? TheoreticalDate,DateResolution DateResolution,IReadOnlyList<string> ReviewReasons): sealed record。
- UnresolvedMemorial(Guid DeceasedRecordId,IReadOnlyList<string> Reasons): sealed record。
- MemorialCandidateBatch(int TargetYear,Guid RuleSetId,int RuleVersion,long InputContentSequence,DateTimeOffset GeneratedAtUtc,IReadOnlyList<MemorialCandidate> Candidates,IReadOnlyList<UnresolvedMemorial> UnresolvedRecords): sealed record。
- MemorialCalculator.Calculate(int targetYear,MemorialRuleSnapshot rule,IEnumerable<MemorialInput> input,long inputContentSequence,DateTimeOffset generatedAtUtc): static、MemorialCandidateBatch。不正な規則/範囲/未確定はDomainValidationException。指定版だけで計算し暗黙版選択なし。没年+offset=対象年。HouseholdsはIDでdistinct安定順、故人×項目で一意。入力に同一故人が重複するのは曖昧な別データを黙って落とさず拒否。没年不明/不正日付/範囲外の理由はUnresolvedRecordsへ残す。部分日付/未確認/閏日はReviewReasonsを付ける。明示確認済み閏日ポリシーのみ2/28または3/1を作る。利用者コードの例外や列挙失敗を成功扱いしない。時刻は引数で決定。

## 地図の純粋操作

- MapPoint(double X,double Y): readonly record struct。
- MapRectangle(double X,double Y,double Width,double Height): readonly record struct。Validate(double canvasWidth,double canvasHeight):IReadOnlyList<DomainIssue>。全値有限、寸法正、x/y非負、キャンバス内、座標加算overflowも拒否。
- MapViewport(double Zoom,MapPoint Pan): readonly record struct。ToScreen(MapPoint local):MapPoint、ToLocal(MapPoint screen):MapPoint。finite/Zoom>0、overflow拒否、DIP変換のみ。永続形状を変更しない。
- MapShapeDraft(Guid ShapeId,MapRectangle Bounds,Guid? BurialSpaceId,Guid? VerificationRecordId,int ZIndex): sealed record。
- MapEditHistory(double canvasWidth,double canvasHeight,IEnumerable<MapShapeDraft> initial): sealed class。Current:IReadOnlyList<MapShapeDraft>、CanUndo/CanRedo:bool、Apply(IEnumerable<MapShapeDraft> next):void、Undo():bool、Redo():bool、Duplicate(Guid sourceId,Guid newId,MapPoint offset):void。
- 入力コレクションはsnapshot化し、呼出元やCurrentのcastで履歴を改変できないようにする。Applyはドラッグ完了時等に一度呼ぶ契約。座標/ID/同版の区画重複を検証してから一括変更。形状/リンク変更のVerificationRecordIdは失効させる。Undo/Redoでは確認状態も一緒に戻す。Duplicateは新ID・未リンク・未確認。失敗時に現状態/Undo/Redoを変更しない。新編集はRedo消去。同内容は無用な履歴を追加しない。再起動後のUndo永続化は不要。

## 検証

既存xunitを使い、T-LED-03/06/07/08/09、T-MEM-01〜07の純粋部分、T-MAP-02〜07/09の純粋部分をTrait("Acceptance",ID)で対応付ける。範囲外/未確認/閏日/原文Unicode/入力再入やコレクション変更など意味のある境界値を含む。Domain単体成功でDB/UI/実見本の総合受入を完了にしない。

RTK経由で tests/Danka.NET.Domain.Tests/Danka.NET.Domain.Tests.csproj -c Release を実行する。共有solution/project/deps/configは変更しない。
