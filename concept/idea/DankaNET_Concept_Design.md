# Danka.NET コンセプト設計書 (Concept & Architecture Design Document)

## 1. エグゼクティブサマリー

### 1.1 プロダクト概要
* **プロダクト名**: `Danka.NET` (ダンカ・ネット)
* **タグライン**: 伝統と最新の.NET技術を結ぶ、次世代寺院DX・檀家管理プラットフォーム
* **コアテクノロジー**: C# / .NET / WinUI 3 (Windows App SDK) / Entity Framework Core / SQLite / QuestPDF
* **設計思想**: クリーンアーキテクチャ（Clean Architecture）による高い保守性・テスタビリティと、ローカルスタンドアロンから将来のクラウドSaaS（Web API / Blazor）へのシームレスな移行性の両立。

### 1.2 開発背景と課題解決
多くの寺院・寺務所において、過去帳や檀家情報は「手書きの紙台帳」「旧来のレガシー専用ソフト（高額保守・更新停止）」「Excel管理（データ分散・外字崩れ）」に依存しています。
`Danka.NET` は、.NETの強力な型システムとモダンUI、オープンな技術スタックを活用し、以下の課題を解決します。

1. **データ保全とセキュリティ**: ローカルで完結するSQLite暗号化データベースによる安心運用。
2. **寺院固有業務の自動化**: 年忌（回忌）の自動計算、法要案内ハガキ・タックシール・過去帳の即時印刷。
3. **外字・旧字体（IVS）への完全対応**: 戒名・法名における異体字・サロゲートペアの確実な保存・描画。
4. **段階的進化の担保**: 初期はローカルPCで動作し、将来的にタブレット・Web・マルチテナントSaaSへコアロジックを1行も変えずに拡張可能。

---

## 2. システムアーキテクチャ設計

### 2.1 レイヤー構造と依存関係ルール
Clean Architectureに厳密に準拠し、外側の変更（UIフレームワークの変更、DBプロバイダの変更）が内側のビジネスルールに一切影響を与えない構造とします。

```
+-------------------------------------------------------------------------+
|                           Presentation Layer                            |
|  [DankaApp.UI.WinUI]  (WinUI 3, XAML, CommunityToolkit.Mvvm, Views)    |
|  (将来: DankaApp.Server.Api / DankaApp.UI.Blazor)                       |
+------------------------------------+------------------------------------+
                                     |
                                     v
+------------------------------------+------------------------------------+
|                         Infrastructure Layer                            |
|  [DankaApp.Infrastructure]                                              |
|  - Entity Framework Core (AppDbContext, SQLite / PostgreSQL / MSSQL)   |
|  - QuestPdfReportService (帳票・ハガキ・過去帳PDF出力)                    |
|  - LocalFileStorageService (バックアップ・エクスポート)                  |
+------------------------------------+------------------------------------+
                                     |
                                     v
+------------------------------------+------------------------------------+
|                          Application Layer                              |
|  [DankaApp.Application]                                                 |
|  - Use Cases / Query Handlers / Command Handlers                        |
|  - DTOs / ViewModels Interface Mapping                                  |
|  - Port Interfaces (IDankaRepository, IPdfReportService, etc.)          |
|  - TimeProvider, ICurrentTempleContext                                  |
+------------------------------------+------------------------------------+
                                     |
                                     v
+------------------------------------+------------------------------------+
|                            Domain Layer                                 |
|  [DankaApp.Domain] (純粋なC# / 外部依存ゼロ)                            |
|  - Entities: Household, Member, DeceasedRecord, GravePlot, Payment     |
|  - Value Objects: DharmaName, PostalAddress, JapaneseEraDate            |
|  - Domain Services: MemorialCalculator (年忌算出エンジン)                |
|  - Domain Exceptions                                                    |
+-------------------------------------------------------------------------+
```

### 2.2 プロジェクト構成一覧

| プロジェクト名 | 責務・含まれる要素 | 依存先 |
|---|---|---|
| `DankaApp.Domain` | POCOエンティティ、値オブジェクト、年忌計算アルゴリズム、ドメインルール | なし |
| `DankaApp.Application` | ユースケース実装、DTO、インターフェース定義（リポジトリ、PDF生成ポート） | `Domain` |
| `DankaApp.Infrastructure` | EF Core、SQLite設定、マイグレーション、QuestPDF実装、暗号化 | `Application`, `Domain` |
| `DankaApp.UI.WinUI` | WinUI 3 App、Views、ViewModels、NavigationService、DIコンテナ構成 | `Application`, `Infrastructure` |

---

## 3. ドメインモデリング & 寺院特有ロジック

### 3.1 主要エンティティ関係
寺院特有の「世帯（家）」「現存の施主・家族」「物故者（先祖・過去帳）」「墓地区画」「会計」をモデル化します。

```
+--------------------+ 1      * +--------------------+
|   DankaHousehold   |--------->|    FamilyMember    | (存命家族・連絡先)
|  (檀家世帯・○○家)   | 1      * +--------------------+
|                    |--------->|   DeceasedRecord   | (過去帳・物故者)
|                    | 1      * +--------------------+
|                    |--------->|    PaymentRecord   | (護持会費・布施)
+--------------------+
         | 1
         | 0..1
         v
+--------------------+
|     GravePlot      | (墓地・納骨堂区画)
+--------------------+
```

### 3.2 年忌（回忌）算出エンジン
命日（DeathDate）を基準とし、仏教の慣習である「数え年」形式で年忌該当年を即座に特定します。

* **回忌計算テーブル**:
  * 1周忌: 満1年後（没年 + 1）
  * 3回忌: 満2年後（没年 + 2）
  * 7回忌: 満6年後（没年 + 6）
  * 13回忌: 満12年後（没年 + 12）
  * 17回忌: 満16年後
  * 23回忌: 満22年後
  * 27回忌: 満26年後
  * 33回忌: 満32年後（※一般的な弔い上げ）
  * 50回忌: 満49年後、100回忌: 満99年後

### 3.3 外字・異体字セレクタ（IVS/IVD）対応
* 戒名や過去帳で頻出する異体字（「辻󠄀」「髙」「﨑」「齋」等）を完全に保持するため、データベース照合順序は UTF-8 / UTF-16 を厳守。
* 文字列操作は `string.Substring` を禁止し、`System.Text.Rune` および `System.Globalization.StringInfo` を使用してグリフクラスタ単位で処理。
* WinUI 3 UI および QuestPDF 帳票エンジンにおいて、IVS対応日本語フォント（例: Noto Sans/Serif CJK JP, IPAex明朝, モリサワ等）を指定。

---

## 4. 将来のクラウドSaaS展開への布石

スタンドアロン版からWeb API / SaaSへ移行する際、ドメイン層・アプリケーション層を一切書き換えないための抽象化を初期から組み込みます。

1. **マルチテナントContext (`ICurrentTempleContext`)**:
   * ローカル版では固定の `SingleTempleContext` をDI。
   * クラウド版では JWT Claims から `TempleId` を解決する `MultiTenantContext` に差し替え。
2. **データストレージの抽象化**:
   * ローカル版: `SqliteDbContext` (ローカルAppData内の .db ファイル)
   * クラウド版: `PostgreSqlDbContext` / `AzureSqlDbContext`
3. **帳票生成の非同期ストリーム化**:
   * ローカル版: ViewModelが `byte[]` を受け取り、一時ファイル生成または印刷ダイアログを起動。
   * Web版: Web API Controllerが `File(pdfBytes, "application/pdf")` でブラウザダウンロード。

---

## 5. UI/UX 設計方針 (WinUI 3 / Fluent Design)

* **デザインテーマ**: Windows 11 Fluent Design（Micaマテリアル、ダーク/ライトテーマ対応）。落ち着いた和のテイストを取り入れたアクセントカラー。
* **ナビゲーション構造 (NavigationView)**:
  * ⛩️ **ダッシュボード**: 今月の法要予定、今年度の年忌該当世帯数、会費納入状況
  * 👥 **檀家名簿**: 世帯検索、世帯主情報、家族構成、墓地位置管理
  * 📜 **過去帳 (物故者台帳)**: 戒名・没年月日・行年・続柄の検索・編集
  * 📅 **年忌案内・法要管理**: 指定年の回忌対象者自動リストアップ、案内送付ステータス管理
  * 🖨️ **帳票印刷**: 年忌案内ハガキ（官製/往復）、宛名タックシール、過去帳縦書き印刷
  * 💰 **護持会費・布施**: 年間会費の納入管理、領収書発行
  * ⚙️ **設定**: 寺院情報設定、バックアップ/復元、データエクスポート

---

## 6. 開発ロードマップ

```
+-------------------------------------------------------------------------+
| Phase 1: MVP (コア台帳 & 年忌エンジン)                                   |
| - ソリューション構成 (Clean Architecture)                               |
| - EF Core + SQLite ローカルDB構築                                       |
| - 檀家世帯・過去帳のCRUD画面 (WinUI 3)                                  |
| - 年忌（回忌）自動判定 & 対象者リスト抽出機能                           |
+------------------------------------+------------------------------------+
                                     |
                                     v
+-------------------------------------------------------------------------+
| Phase 2: 帳票印刷 & IVS外字対応                                         |
| - QuestPDF による年忌案内ハガキ生成エンジン                              |
| - 宛名タックシール印刷 (A4 12面/24面など各社規格対応)                   |
| - 過去帳の縦書きPDF出力                                                 |
| - IVS異体字入力・表示の最適化                                           |
+------------------------------------+------------------------------------+
                                     |
                                     v
+-------------------------------------------------------------------------+
| Phase 3: 財務・墓地・業務拡張                                            |
| - 護持会費・寄付金納入管理 & 未納者フォロー機能                         |
| - 墓地・納骨堂の区画マッピング管理                                       |
| - 法要スケジュールカレンダー連携                                        |
| - データベースのワンクリック暗号化バックアップ / CSVインポート           |
+------------------------------------+------------------------------------+
                                     |
                                     v
+-------------------------------------------------------------------------+
| Phase 4: クラウド同期 & Web/モバイル展開 (Future)                       |
| - ASP.NET Core Web API バックエンド構築                                  |
| - Blazor WebAssembly / .NET MAUI によるスマホ・タブレット対応           |
| - 複数寺族でのリアルタイムデータ同期・マルチテナントSaaS化               |
+-------------------------------------------------------------------------+
```

---

## 7. 技術スタック一覧

* **Language & Runtime**: C# 13 / .NET 9
* **Desktop UI**: WinUI 3 (Windows App SDK) / XAML
* **MVVM Framework**: CommunityToolkit.Mvvm
* **ORM & Database**: Entity Framework Core 9 / SQLite (Microsoft.Data.Sqlite) + SQLitePCLRaw (SQLCipher暗号化対応可)
* **Report & Document**: QuestPDF
* **Dependency Injection**: Microsoft.Extensions.Hosting / Microsoft.Extensions.DependencyInjection
* **Testing**: xUnit, FluentAssertions, Moq
