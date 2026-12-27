# Reactor と Zendiator の統合仕様

Danka.NET は .NET 11 と C# 15 を使います。WinUI 3 のアプリと実機テストは `net11.0-windows10.0.26100.0`、ほかのプロジェクトは `net11.0` が対象です。Windows 上で .NET 11 SDK（11.0.100 以降の 11.0 系）、NuGet の依存パッケージ、WinApp CLI を使います。[ビルド手順](../README.ja.md)と[試用時の手順](V0.3-OPERATION-CHECK.md)を分けて記載しています。

## 構成と責務

| 層 | 実装と責務 |
|---|---|
| [UI](../src/Danka.NET.UI.WinUI) | `Program.cs` が `ReactorApp` を起動します。`Microsoft.UI.Reactor` と `Microsoft.UI.Reactor.Advanced` はともに `0.1.0-preview.18` です。Devtools は Debug 構成だけに含めます。 |
| [Application](../src/Danka.NET.Application) | `ApplicationServices.AddDankaApplication` で `AddZendiator()` を呼び、`[Handler]` を付けた処理を Zendiator `2.0.0` がコンパイル時に登録します。認可、操作の重複防止、監査、保存と復旧を担当します。 |
| [Domain](../src/Danka.NET.Domain) | 歴史日付、年忌、区画図などの業務規則を定義します。UI への依存はありません。 |
| [Infrastructure](../src/Danka.NET.Infrastructure) | EF Core 11 と [SQLite3 Multiple Ciphers](ADR-ENCRYPTED-SQLITE.md) で台帳を保存し、暗号化した素材、世代の切り替え、ファイルの出力を扱います。 |

WinUI の2プロジェクトでは、Reactor が参照する `System.Drawing.Common` を 11.0.1 に指定しています。実機テストではカバレッジ計測が参照する `Microsoft.Extensions.DependencyModel` も 11.0.1 に揃えています。

`WorkspaceRuntime` はウィンドウ単位でサービスとスコープを所有し、`IZendiator`、セッション、保存先、ファイル選択、未保存の確認をコンポーネントに渡します。自動バックアップは別のスコープで実行します。アプリの起動後と定期確認時、保全設定を保存した直後に、実行時期の判定を Application に依頼します。

結果を返すコマンドが35件、結果を返さない `OpenWorkspace` と `UpgradeWorkspace` が2件、クエリが23件あります。[RouteTests](../tests/Danka.NET.Application.Tests/RouteTests.cs) は公開要求と生成された `SendAsync` の引数を型ごとに照合します。実際のサービス解決と台帳操作は [ZendiatorWorkspaceFlowTests](../tests/Danka.NET.Infrastructure.Tests/Storage/ZendiatorWorkspaceFlowTests.cs) で確認します。

## 画面と操作

認証ハブで保存先の作成、再開、形式更新、復旧、回復コードの確認、ログインを扱います。ログイン後は寺院名、保存先、自動バックアップの状態、利用者、ロック操作をタイトルバーに表示します。管理者だけが「保全・持出し」と「管理・監査」を開けます。

| 領域 | 操作とデータの扱い | 主な検証先 |
|---|---|---|
| 名簿 | 世帯から家族・故人・墓所を展開できます。新規の世帯・代表者・家族は `RegisterHouseholdBundle` でまとめて保存します。既存の人を結び付ける操作や、管理者の [CSV 取込](CSV-IMPORT.md)もあります。 | `RosterDraftTests`、`HouseholdServiceTests`、`PeopleServiceTests` |
| 過去帳・年忌 | 和暦の換算候補には根拠と人による確認が必要です。原記載と精度を保ち、不明な月日を補いません。年忌候補と忌日表には別々の確定規則を使います。生前法名の履歴を引き継ぎ、逝去、代表者の交代、納骨をまとめて登録できます。 | `DateInputTests`、`MemorialServiceTests`、`MemorialCsvServiceTests` |
| 墓所・区画図 | 施設・階層・対象区画を台帳、図面、分割照合で共有します。名義承継・返還・分骨・改葬は元の記録を参照します。管理者の誤記訂正とは異なる操作です。 | `BurialFormTests`、`BurialServiceTests`、`MapGeometryTests`、`MapServiceTests` |
| 保全・持出し | 暗号化バックアップ、可搬形式の書き出し、保存先と保持件数の設定、実行履歴とエラーを扱います。復旧は認証ハブから行います。 | `WorkspaceMaintenanceTests`、`WorkspaceBackupRetentionTests`、`WorkspaceRestoreTests` |
| 管理・監査 | 条件で絞り込んだ監査記録の変更内容を JSON で表示します。利用者、寺院名、地区、区分もここで管理します。 | `OperationsTests`、`AdminSecurityServiceTests`、`DirectorySettingsTests` |

[共通 UI 部品](../src/Danka.NET.UI.WinUI/DankaUI.cs)が入力欄、状態表示、ツールバーを提供します。検索と `EntityLookupPicker` の待ち時間は150ミリ秒です。[RecordTable](../src/Danka.NET.UI.WinUI/RecordTable.cs) は行の識別子で選択を扱い、Advanced の `DataGrid` に表示分のデータを渡します。並べ替えや仮想化で行番号が変わっても、同じ記録を開けます。

入力欄は WinUI の [TextChanging](https://learn.microsoft.com/en-us/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.controls.textbox.textchanging) で下書きを更新します。自動バックアップの状態などが再描画されても、直前に消した内容が戻らないようにするためです。選択先の記録をフォームに読み込む間は入力の通知を外します。再描画前に複数の欄へ入力された場合は、対象の記録を確かめ、最新の下書きに各欄の変更を順に反映します。図形、背景、案内矢印の座標も同じように扱います。

ウィンドウの初期サイズは作業領域内で最大 1360 × 880 DIP です。幅 1280 DIP 以上では左ナビゲーションを展開し、狭くなると短いラベルに切り替えます。幅 1024 DIP 未満では詳細ペインを一覧に重ねます。詳細ペインは 440 DIP を基準にウィンドウ幅の半分まで広げられ、スクロールしても保存欄は下部に残ります。詳細ペインは縦方向にスクロールし、関連先のリンクを折り返します。一覧は横方向にもスクロールできます。

`Ctrl+K` は権限を確認した1回の読取で4種類の候補を探し、選んだ ID で対象領域へ移動します。詳細ペインは別の Reactor ホストで入力を処理します。一覧の再利用は認証セッション、検索条件と `ContentChangeSequence` に従います。墓所を初めて開くときは、権限を確認して施設・階層・区画とデータの更新番号を一緒に読み取ります。前に開いた一覧へ戻るときは更新番号を再確認し、データが変わっていれば読み直します。端末の `preferences.json` に画面配置、右ペインの幅、表ごとの列幅とソート順、選択した規則版を保存します。

## ロック、終了、保存失敗の扱い

- `UseSession` が認証の変化を受け取ると、遷移先を消去してセッションごとに画面を組み直します。ロック時には作業画面を外して検索と画像の読み込みを取り消します。無操作ロックの60秒前から残り時間を表示します。ロックすると未保存の入力は失われます。
- `UseProtectedQuery` と [SessionGuard](../src/Danka.NET.UI.WinUI/Logic/SessionGuard.cs) は実行前に権限を確認します。非同期処理の完了後にも、画面の寿命とセッションが有効かを確認します。破棄が必要な結果を失効後に受け取った場合はその場で解放します。
- `UseIdempotentMutation` は入力と版が同じ間、操作 ID を保持します。人物の別名、所属、過去帳の関連先、年忌規則の項目も内容で比較します。保存に失敗したら入力と理由を残し、同じ ID で再試行できます。重複や競合は [Application の保存処理](MVP-TRANSACTIONS.md) でも検査します。
- `UseUnsavedGuard` は、画面を離れる前に保存、破棄、取消を確認します。保存できないときは保存を選べません。`UseClosingGuard` は終了を一度止め、確認と後処理が終わってからウィンドウを閉じます。確認中は二重の保存や遷移を防ぎます。キャンセルしたときは、元の入力欄が同じウィンドウに残り、入力できる場合に限ってフォーカスを戻します。処理中に手動でロックするときも、未保存の入力があれば破棄の確認を求めます。
- [ログインの省略](MVP-AUTHENTICATION.md#ログインの省略)は PC のアプリ設定です。複数のウィンドウが設定を更新するときは、設定ファイルの書き込みを排他制御します。自動ログインの直前に設定を読み直し、解除や読み込み失敗の後はパスワード入力に戻ります。

## 図面と来訪者向け出力

`CanvasAnimatedControl` は、カメラ、図形、色、表示範囲のスナップショットを使って、更新時に描画します。背景、図形順、文字レイアウトと空間索引を再利用します。ポインターと描画には同じ DIP 座標を使います。[MapGeometry](../src/Danka.NET.UI.WinUI/Logic/MapGeometry.cs) で図面と表示座標を変換し、選択、8方向のサイズ変更、スナップ、元に戻す操作とやり直しに使います。図形ごとに `MapShape_` と識別子を組み合わせ、右ペインの仮想化リストからも選択できます。

[背景の読み込み](../src/Danka.NET.UI.WinUI/Maps/BurialWorkspace.MapMedia.cs)は `CreateMapResourcesAsync` で行います。GPU 用画像を生成したら、例外時も `finally` で復号済みのバイト列を消去します。読み込み中に版や背景が変わった場合は結果を破棄します。画面の破棄時に読み込みを取り消してリソースを解放し、デバイス再作成時には素材を再取得します。

来訪者用の背景は管理者が原寸を確認して承認します。公開時の内容と、現在も有効な承認の版を分けて扱います。失効した承認や内部用の画像は案内 PDF に使えません。施設・区画の確認状態、案内制限、掲載する情報の検査は Application が担当します。[出力と代替運用の条件](V0.3-SCOPE.md)も参照してください。

## 検証の対応

| 検証方法 | 確認する範囲 |
|---|---|
| `dotnet test danka.net.slnx -c Release -m:1` | ドメイン規則、要求のルート、権限、保存と監査、暗号化、復旧ジャーナル、[UI ロジック](../tests/Danka.NET.UI.Tests) |
| [Test-NativeAdapters.ps1](../scripts/Test-NativeAdapters.ps1) | パッケージ内での入力と全消去、関連先の折り返し、歴史日付の年と月の連続入力、500行の仮想化、並べ替えと絞り込み後の件数、Win2D の再描画、PNG と JPEG の変換 |
| [Test-Ui.ps1](../scripts/Test-Ui.ps1) `-ExerciseDemo -JapaneseIme` | 架空の台帳を作成し、5領域の操作、識別子、IME の長文確定、終了取消後の入力とフォーカス、年忌 CSV、区画図の公開、閲覧者の制限、2種類の別フォルダーへの復旧を確認 |
| [動作確認手順](V0.3-OPERATION-CHECK.md) | 実際の表示倍率、テーマ、キー操作、内部用と来訪者用の背景、案内 PDF、利用者の判断が必要な記載と帳票の照合 |

UI Automation の集計は検査時に表示された対話要素が対象です。別の画面でも表示されるボタンは各画面で検査します。OS のウィンドウメニューと仮想化でまだ生成されていない行は集計に含めません。展開用の三角印はテキストとして公開されるため、世帯行の ID に `-Expand` を付けて直接操作します。

Reactor のプレビュー版を更新する際は、仮想化された行の展開、件数の日本語表示と読み上げ、並べ替え後の行 ID、画面切り替え後のフォーカスと UI Automation の親子関係を再確認してください。ルートと詳細の両ホストで要素の再利用を有効にしています。入力欄と表のイベントはマウント時に購読し、取り外すときに解除します。

[受入台帳](MVP-ACCEPTANCE.md)と `docs/verification/` の日付付き記録は、それぞれの実施時点の範囲を示します。開発側の自動試験が通っても、寺院担当者による実見本の照合や実データの受入は別途必要です。
