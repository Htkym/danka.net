# Reactor と Zendiator の統合仕様

Danka.NET Alpha 4（v0.2.0-alpha.4）は .NET 11 と C# 15 を使います。WinUI 3 のアプリと実機テストは `net11.0-windows10.0.26100.0`、ほかのプロジェクトは `net11.0` が対象です。Windows 上で .NET 11 SDK（11.0.100 以降の 11.0 系）、NuGet の依存パッケージ、WinApp CLI を使います。[ビルド手順](../README.ja.md)と[試用時の手順](V0.3-OPERATION-CHECK.md)を分けて記載しています。

## 構成と責務

| 層 | 実装と責務 |
|---|---|
| [UI](../src/Danka.NET.UI.WinUI) | `Program.cs` が `ReactorApp` を起動します。`Microsoft.UI.Reactor` と `Microsoft.UI.Reactor.Advanced` はともに `0.1.0-preview.19` です。Devtools は同じ版を Debug 構成だけに含めます。 |
| [Application](../src/Danka.NET.Application) | [ApplicationServices](../src/Danka.NET.Application/ApplicationServices.cs) で `AddZenValidation()` と `AddZendiator()` を呼びます。ZenValidation `0.3.0` で入力を検証し、Zendiator `2.2.0` が生成するルートで要求を処理します。認可、操作の重複防止、監査、保存と復旧を担当します。 |
| [Domain](../src/Danka.NET.Domain) | 家系図の関係と配置、歴史日付、年忌、区画図などの業務規則を定義します。UI への依存はありません。 |
| [Infrastructure](../src/Danka.NET.Infrastructure) | EF Core 11 と [SQLite3 Multiple Ciphers](ADR-ENCRYPTED-SQLITE.md) で台帳を保存します。世帯、親族、墓所などの検索条件には ZenPredicator `0.2.0` を使います。暗号化した素材、世代の切り替え、ファイルの出力も扱います。 |

Application と Infrastructure は ZenMapper `0.2.0` でデータを変換します。例えば [GenealogyMappingProfile](../src/Danka.NET.Application/Genealogy/KinshipLinkInput.cs) は続柄の記録から編集用の値と詳細を作ります。[AppUser](../src/Danka.NET.Domain/Records/AppUser.cs) の認証情報には `[MapSensitive]` を付けています。

WinUI の2プロジェクトでは、Reactor が参照する `System.Drawing.Common` を 11.0.1 に指定しています。実機テストではカバレッジ計測が参照する `Microsoft.Extensions.DependencyModel` も 11.0.1 に揃えています。

`WorkspaceRuntime` はウィンドウ単位でサービスとスコープを所有し、`IZendiator`、セッション、保存先、ファイル選択、未保存の確認をコンポーネントに渡します。自動バックアップは別のスコープで実行します。アプリの起動後と定期確認時、バックアップ設定を保存した直後に、実行時期の判定を Application に依頼します。

[RouteTests](../tests/Danka.NET.Application.Tests/RouteTests.cs) は公開要求と生成された `SendAsync` の引数を型ごとに照合します。[家系図の入力検証](../tests/Danka.NET.Application.Tests/GenealogyTests.cs)では Zendiator.Testing `2.2.0` を使い、不正な関係を保存しようとしたときに台帳を開かないことを確かめます。実際のサービス解決と台帳操作は [ZendiatorWorkspaceFlowTests](../tests/Danka.NET.Infrastructure.Tests/Storage/ZendiatorWorkspaceFlowTests.cs) で確認します。

## 画面と操作

認証ハブで保存先の作成、再開、形式更新、復旧、回復コードの確認、ログインを扱います。ログイン後は Windows 標準のタイトルバーに寺院名を表示します。その下のツールバーに横断検索、自動保存とバックアップの状態、利用者、ロック操作をまとめています。管理者だけが「バックアップ」と「設定」を開けます。

| 領域 | 操作とデータの扱い | 主な検証先 |
|---|---|---|
| 名簿・家系図 | 「世帯一覧」「家系図」「全人物」を切り替えます。新規の世帯・代表者・家族は `RegisterHouseholdBundle` でまとめて保存します。管理者の [CSV 取込](CSV-IMPORT.md)でも、続柄を入力しただけでは親子や配偶者の関係を確定しません。 | `RosterDraftTests`、`HouseholdServiceTests`、`PeopleServiceTests`、`FamilyTreeTests`、`GenealogyTests` |
| 過去帳・年忌 | 原記載と精度を保ち、不明な月日を補いません。和暦の換算候補には根拠と人による確認が必要です。本人を選ぶと氏名と所属世帯が表示されます。生前戒名・法名の履歴を引き継ぎ、逝去、代表者の交代、納骨をまとめて登録できます。 | `DateInputTests`、`MemorialServiceTests`、`MemorialCsvServiceTests` |
| 表作成 | 入力担当と管理者が左のメニューまたは「過去帳・年忌」の「表作成」から表を選びます。「年忌対象者一覧」からは対象年を引き継いで年回表を開きます。人選や設定を変えると右の紙面が更新されます。 | `TableRosterTests`、`TableExportServiceTests`、`Test-Registration.ps1` |
| 墓所・区画図 | 施設・階層・対象区画を台帳、図面、台帳と図面を並べるで共有します。位牌の配置を納骨と分けて保存します。名義承継・返還・分骨・改葬は元の記録を参照します。管理者の誤記訂正とは異なる操作です。 | `BurialFormTests`、`BurialServiceTests`、`MapGeometryTests`、`MapServiceTests` |
| バックアップ | 暗号化バックアップ、移行用ファイルの作成、保存先と残す回数の設定、実行履歴とエラーを扱います。復旧は認証ハブから行います。 | `WorkspaceMaintenanceTests`、`WorkspaceBackupRetentionTests`、`WorkspaceRestoreTests` |
| 設定 | 「基本設定」で台帳と端末の設定を区別します。「操作履歴」は期間、操作した人、対象で絞り込めます。利用者、寺院名、地区、区分もここで管理します。 | `OperationsTests`、`AdminSecurityServiceTests`、`DirectorySettingsTests` |

[共通 UI 部品](../src/Danka.NET.UI.WinUI/DankaUI.cs)が入力欄、状態表示、ツールバーを提供します。検索と `EntityLookupPicker` の待ち時間は150ミリ秒です。[RecordTable](../src/Danka.NET.UI.WinUI/RecordTable.cs) は行の識別子で選択を扱い、Advanced の `DataGrid` に表示分のデータを渡します。並べ替えや仮想化で行番号が変わっても、同じ記録を開けます。

入力欄は WinUI の [TextChanging](https://learn.microsoft.com/en-us/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.controls.textbox.textchanging) で下書きを更新します。自動バックアップの状態などが再描画されても、直前に消した内容が戻らないようにするためです。選択先の記録をフォームに読み込む間は入力の通知を外します。再描画前に複数の欄へ入力された場合は、対象の記録を確かめ、最新の下書きに各欄の変更を順に反映します。図形、背景、案内矢印の座標も同じように扱います。

ウィンドウの初期サイズは作業領域内で最大 1360 × 880 DIP です。幅 1280 DIP 以上では左ナビゲーションを展開し、狭くなると短いラベルに切り替えます。幅 1024 DIP 未満では詳細ペインを一覧に重ねます。詳細ペインは 440 DIP を基準にウィンドウ幅の半分まで広げられ、スクロールしても保存欄は下部に残ります。詳細ペインは縦方向にスクロールし、関連先のリンクを折り返します。一覧は横方向にもスクロールできます。

`Ctrl+K` は権限を確認した1回の読取で4種類の候補を探し、選んだ ID で対象領域へ移動します。詳細ペインは別の Reactor ホストで入力を処理します。一覧の再利用は認証セッション、検索条件と `ContentChangeSequence` に従います。墓所を初めて開くときは、権限を確認して施設・階層・区画とデータの更新番号を一緒に読み取ります。前に開いた一覧へ戻るときは更新番号を再確認し、データが変わっていれば読み直します。端末の `preferences.json` に画面配置、右ペインの幅、表ごとの列幅とソート順、列の表示・非表示と順序、自動保存の設定を残します。複数の年忌設定を引き継いでいる場合は、選択した設定も記憶します。

## スキーマ v5 と端末ごとの設定

[旧版からの移行](../site/content/はじめに/06-upgrade.md)では元の台帳を残し、別のコピーを更新します。v1〜v4 の参照スキーマには旧列と旧列挙値の制約を残します。v5 の世帯では世帯名と世帯番号から検索キーを再計算し、代表者の読みは人物から取得します。仏数は過去帳の有効な関連件数を使い、手入力値があれば0も含めて優先します。

世帯一覧は [RecordTable](../src/Danka.NET.UI.WinUI/RecordTable.cs) が列の表示順と非表示の設定を読み、最初の表示列に展開操作を付けます。維持費と仏数は金額や人数で並べます。列を隠しても台帳の値は変わりません。

## 年忌と表作成

新規作成時と移行時に、設定のない台帳には標準の年忌と忌日の設定が入ります。入力担当と管理者が回忌数を選び、一周忌は没年の翌年、三回忌以降は `没年 + (回忌数 − 1)` で算定します。

[表のテンプレート](../site/content/ふだんの操作/11-tables.md)は、対象者の選び方、出力項目、配置と用紙をまとめて台帳に保存します。年回表、自由人選の縦書き表、月別の祥月命日表、世帯一覧表を用意し、別の構図は複製して編集できます。PDF の書体は Windows にある日本語対応の TrueType フォントから選びます。別の端末に移した場合や収録字が足りない場合は、代わりの書体と出力結果をプレビューで確認してください。

## 家系図と名前の照合

スキーマ v4 以降、親子と配偶者の関係を [KinshipLink](../src/Danka.NET.Domain/Records/KinshipLink.cs) として保存します。[形式の更新](../src/Danka.NET.Infrastructure/Storage/DatasetSchemaUpgrade.cs)と、既存の続柄から得た候補の確定は別の操作です。

1. `GetFamilyTree` で選んだ世帯の人とつながりを取得します。別世帯の親族は利用者が表示を選んだときに加えます。
2. 利用者が選んだ関係を `SaveKinship` で保存します。[FamilyTreeGraph](../src/Danka.NET.Domain/Genealogy/FamilyTreeGraph.cs) が重複、親子と配偶者の矛盾、先祖へ戻る親子関係などを検査します。新しく親族を加えるときは、人物の作成とつながりの保存を一括で行います。
3. [FamilyTreeLayout](../src/Danka.NET.Domain/Genealogy/FamilyTreeLayout.cs) が世代ときょうだいの順番から人物の枠と線を配置します。まだつないでいない人も図の下に並べます。

名簿、過去帳、横断検索、納骨の候補では、氏名または俗名と戒名・法名を並べ、利用者が同姓同名の候補を見分けられるようにします。[家系図の PDF](../site/content/ふだんの操作/10-family-tree.md) は、世帯番号と備考を載せる寺務控えと、これらを省く檀家お渡し用を区別します。どちらも個人情報を含みます。

## 自動保存と操作履歴

既存記録は入力が止まって約1.5秒後か、入力欄を離れるときに保存します。日本語の変換中や必須項目がそろわない間は送信を待ちます。自動保存中も編集欄は有効です。完了後にセッション、対象、入力の版を照合し、保存中に進んだ入力は残して次の保存に使います。行選択の変更や終了時にも、保存できなかった入力をそのまま破棄しないようにします。

操作履歴には更新した人、対象、日時、変更内容が残ります。同じ人が同じ記録を60秒以内に続けて自動保存した場合、最初の変更前と最後の変更後を一つにまとめます。新規登録、削除、権限変更、図面の公開は明示操作です。

## ロック、終了、保存失敗の扱い

- `UseSession` が認証の変化を受け取ると、遷移先を消去してセッションごとに画面を組み直します。ロック時には作業画面を外して検索と画像の読み込みを取り消します。無操作ロックの60秒前から残り時間を表示します。ロックすると未保存の入力は失われます。
- `UseProtectedQuery` と [SessionGuard](../src/Danka.NET.UI.WinUI/Logic/SessionGuard.cs) は実行前に権限を確認します。非同期処理の完了後にも、画面の寿命とセッションが有効かを確認します。破棄が必要な結果を失効後に受け取った場合はその場で解放します。
- `UseIdempotentMutation` は入力と版が同じ間、操作 ID を保持します。人物の別名、所属、過去帳の関連先、年忌の設定も内容で比較します。保存に失敗したら入力を残し、同じ ID で再試行できます。重複や競合は [Application の保存処理](MVP-TRANSACTIONS.md) でも検査します。
- `UseUnsavedGuard` は、画面を離れる前に保存、破棄、取消を確認します。保存できないときは保存を選べません。`UseClosingGuard` は終了を一度止め、確認と後処理が終わってからウィンドウを閉じます。確認中は二重の保存や遷移を防ぎます。キャンセルしたときは、元の入力欄が同じウィンドウに残り、入力できる場合に限ってフォーカスを戻します。処理中に手動でロックするときも、未保存の入力があれば破棄の確認を求めます。
- [ログインの省略](MVP-AUTHENTICATION.md#ログインの省略)は PC のアプリ設定です。複数のウィンドウが設定を更新するときは、設定ファイルの書き込みを排他制御します。自動ログインの直前に設定を読み直し、解除や読み込み失敗の後はパスワード入力に戻ります。

## 図面と来訪者向け出力

図面の形式は v3 です。外枠と、日常的に移動する区画・位牌を別の編集モードで扱います。図形ごとに役割、階層、ラベル、固定状態、表示の種類を保存します。位牌の表書き、家名、内部メモは来訪者用に出力しません。図面の自動保存先は下書きです。来訪者用の案内には管理者が公開した図を使います。

`CanvasAnimatedControl` は、カメラ、図形、色、表示範囲のスナップショットを使って、更新時に描画します。背景、図形順、文字レイアウトと空間索引を再利用します。ポインターと描画には同じ DIP 座標を使います。[MapGeometry](../src/Danka.NET.UI.WinUI/Logic/MapGeometry.cs) で図面と表示座標を変換し、選択、8方向のサイズ変更、スナップ、元に戻す操作とやり直しに使います。図形ごとに `MapShape_` と識別子を組み合わせ、右ペインの仮想化リストからも選択できます。

[背景の読み込み](../src/Danka.NET.UI.WinUI/Maps/BurialWorkspace.MapMedia.cs)は `CreateMapResourcesAsync` で行います。GPU 用画像を生成したら、例外時も `finally` で復号済みのバイト列を消去します。読み込み中に版や背景が変わった場合は結果を破棄します。画面の破棄時に読み込みを取り消してリソースを解放し、デバイス再作成時には素材を再取得します。

来訪者用の背景は管理者が原寸を確認して承認します。公開時の内容と、現在も有効な承認の版を分けて扱います。失効した承認や内部用の画像は案内 PDF に使えません。施設・区画の確認状態、案内制限、掲載する情報の検査は Application が担当します。[出力と代替運用の条件](V0.3-SCOPE.md)も参照してください。

## 検証の対応

| 検証方法 | 確認する範囲 |
|---|---|
| `dotnet test danka.net.slnx -c Release -m:1` | ドメイン規則、要求のルート、権限、保存と監査、暗号化、復旧ジャーナル、[UI ロジック](../tests/Danka.NET.UI.Tests) |
| [家系図の配置と関係](../tests/Danka.NET.Domain.Tests/FamilyTreeTests.cs)、[親族の保存](../tests/Danka.NET.Infrastructure.Tests/Storage/GenealogyTests.cs) | CsCheck による世代順、枠の重なり、線の経路と循環の検査。親族の一括登録、別世帯の表示、関係を外した後の人物の保持 |
| [Test-NativeAdapters.ps1](../scripts/Test-NativeAdapters.ps1) | パッケージ内での入力と全消去、関連先の折り返し、歴史日付の年と月の連続入力、500行の仮想化、並べ替えと絞り込み後の件数、Win2D の再描画、PNG と JPEG の変換 |
| [Test-Ui.ps1](../scripts/Test-Ui.ps1) `-ExerciseDemo -JapaneseIme` | 架空の台帳を作成し、マウスとキーボードによる候補選択、入力欄ごとの IME 切り替えと長文確定、終了取消後の入力とフォーカス、世帯一覧の列設定、年忌 CSV、年回表、位牌の配置、区画図の公開、閲覧者の制限、2種類の別フォルダーへの復旧を確認 |
| [動作確認手順](V0.3-OPERATION-CHECK.md) | 実際の表示倍率、テーマ、キー操作、氏名と戒名・法名の照合、家系図の向きと2種類の PDF、内部用と来訪者用の背景、案内 PDF、原本と帳票の照合 |
| [Build.ps1](../site/Build.ps1) | LithoSharp `6.3.0` で使い方ガイドをビルドし、`verify-dist` で配布用ファイルとリンクを確認 |

UI Automation の集計は検査時に表示された対話要素が対象です。別の画面でも表示されるボタンは各画面で検査します。OS のウィンドウメニューと仮想化でまだ生成されていない行は集計に含めません。展開用の三角印はテキストとして公開されるため、世帯行の ID に `-Expand` を付けて直接操作します。

Reactor のプレビュー版を更新する際は、仮想化された行の展開、件数の日本語表示と読み上げ、並べ替え後の行 ID、画面切り替え後のフォーカスと UI Automation の親子関係を再確認してください。メイン画面で要素を再利用すると、バックアップ画面のボタンが、非表示の家系図の子として UI Automation に残ることがあります。メイン画面では要素の再利用を無効にし、詳細ペインの独立したホストでは有効にしています。入力欄と表のイベントはマウント時に購読し、取り外すときに解除します。

[受入台帳](MVP-ACCEPTANCE.md)と `docs/verification/` の日付付き記録は、それぞれの実施時点の範囲を示します。開発側の自動試験が通っても、寺院担当者による実見本の照合や実データの受入は別途必要です。
