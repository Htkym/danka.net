# 墓所案内PDF描画の実装契約

## 固定帳票と来訪者向け案内の区別

台帳の横書き・縦書き過去帳、年忌対象者一覧、宛名はがきと忌日表には `ExportLedgerPdf` が必要です。区画番号入りの「寺務内部用」地図は管理者専用の `ExportInternalMap` で出力します。来訪者用の案内には専用の `ExportVisitorGuide` と公開条件を使い、内部用の情報を渡しません。個人情報を含む帳票は保存先と対象を確認し、出力を監査します。権限の失効や対象の更新を検出したときは一時ファイルを公開しません。

必要な字形だけを埋め込み、欠字を検査します。用紙と印字位置は[利用範囲](V0.3-SCOPE.md)に沿って寺院の見本と照合します。以下は来訪者用の出力契約です。

Root所有。ユーザーのMIT/Apache 2.0/自作制約によりQuestPDFを不採用とし、PDFsharp Core 6.2.4（MIT）を採用する。試験はPdfPig 0.1.16（Apache 2.0）でPDF構造を検査する。DroidSansFallback.ttfはAOSP固定commitから取得したApache 2.0のフォント。assets/fonts/README.mdに由来・hashを記録済み。

Root固定API: Application/Maps/VisitorGuide、VisitorGuideShape、VisitorGuideBackground、IGuidePdfRenderer。public契約・project/deps/fontはRootだけが変更する。担当はInfrastructure/Pdfとtests/Infrastructure.Tests/Pdfだけを実装する。

## 描画

namespace Danka.NET.Infrastructure.Pdf。sealed class GuidePdfRenderer : IGuidePdfRenderer。引数なしconstructor、Render(VisitorGuide,CancellationToken):byte[]。必要なfontresolverは同namespaceのinternal型として分割し、OSフォント探索に依存しない。EmbeddedResource Danka.NET.Fonts.DroidSansFallback.ttfを読む。初回hashをREADMEの値と照合する。PDFsharpのfontresolverはプロセスで一度だけ設定し、並列初回でも競合しない。

固定A4横向き一頁。上部は「墓所案内」、説明は「赤い枠が目的の墓所です」、手動入口のラベルは「入口」。用紙余白、上部ラベルと地図枠を確保し、同一scaleで縦横比を保って全体図またはエリア拡大図を枠に配置する。位置を確認した入口や施設を表示できる。矩形、回転した矩形と多角形を淡いグレーで描き、選択図形だけ赤枠/薄い赤で強調する。区画番号、氏名、法名、住所、内部メモ、内部図名、利用者名はDTOに存在せず描画しない。

入口は任意のローカル点。矢印はstart/end両方が指定された場合だけ、明確な矢尻付きで描く。自動経路探索はしない。PNG背景がある場合はScale/Offsetでローカル座標へ配置し、地図枠でclipする。図形・強調・手動マークをその上に描く。

本文はUnicodeで埋込みフォントを使う。PDFのTitleは「墓所案内」、CreatorはDanka.NET、Author/Subject/Keywordsは空。任意のmetadataや添付物、JavaScript、隠しテキストを追加しない。ファイルを直接書かずbyte[]を返す。UseCaseが公開版/照合/背景承認/権限を検査し、取消・変更がないことを最終保存直前にも確認する部分は後続と明示する。

## 入力と境界

呼出し冒頭で形状一覧と背景バイト列をsnapshot化する。Canvas正有限、全図形は有効でCanvas内、IDは非空で一意、SelectedShapeIdは一覧にちょうど一つ必要。空一覧は出力しない。手動点は有限でCanvas内、矢印の片端だけは拒否。背景はPNG signature、64MiB以下、Scale正有限、Offset有限、デコード後の幅高さ正・合計16Mpixel以下。JPEGは素材処理でPNGへ安全化してから渡すので、このRendererはPNGのみ。独自PNGdecoderは作らずPDFsharpの既存decoderを使う。

入力エラーは個人情報やファイルpathを含まないArgumentException/InvalidDataException。取消tokenは開始前と返却前、重い処理区切りで検査する。利用者callbackは呼ばない。出力は新規PDFだけで、既存内部画面/PDFの取り込み機能は設けない。

## 検証

command_ref=pdf-tests: RTK test tests/Danka.NET.Infrastructure.Tests/Danka.NET.Infrastructure.Tests.csproj -c Release --filter FullyQualifiedName~Pdf --logger trx --results-directory artifacts/pdf-tests。ログはartifacts/pdf-tests.log。基本出力、背景あり/なし、手動入口/矢印、座標境界、選択不在、非有限、取消、並列初回を検証する。

PdfPigで圧縮ストリームからtextを読み、固定ラベル以外がないこと、1頁/A4横/埋込みfont/添付なし/metadataに任意入力がないことを確認する。PNGのtext等の補助chunkに架空の秘密を付けた入力でPDF画像へ混入しないことも検査する。公開承認の代用として画像中の可視個人情報を自動判定できるとは主張しない。検査APIが不足する場合はRootへ具体的に報告し、byte searchだけで構造検査の成功にしない。

生成例 artifacts/pdf-tests/visitor-guide.pdf を保持し、Rootの目視用に返す。レンダリングツール追加やブラウザ操作が必要ならRootが判断する。担当が未確定の実寺院見本との一致は未検証とする。

## 業務からの出力確定

2026-09-20: VisitorGuideServiceを追加。ExportVisitorGuideは対象の現公開版・図形・保存先と今回限りの入口/矢印を受け、案内内容を利用者が確認した指定を必要とする。背景は既定で使わず、明示した場合だけ正確な素材/配置に対する有効な承認を検査する。区画と図形の双方が確認済みで、区画に案内制限がないことを要求する。内部背景bytes・原名・台帳情報・内部図形IDはRendererへ渡さない。図形識別子は今回の描画用IDへ置換する。

最初にDB取引で状態を取得し、PDF描画は取引外で行う。利用者の指定先と同じフォルダーへ一時出力してflushした後、最終取引で公開pointer/版/区画/照合/背景承認と最新DB権限を読み直す。状態が一致した場合だけ、sessionの確定gateとDB writerを保持して上書きなしのFile.Moveを行う。取消、権限/状態変更、既存出力名との競合では自分の一時ファイルだけを除去する。ファイル出力は業務行を変更せず、業務用OperationReceiptを使わない。

正常出力と同名保全、出力中の公開版/区画確認/背景承認/権限/ロック変更に加え、削除共有を拒否する外部ハンドルへの保全を含む7試験が成功。独立再レビューの追加指摘なし。UIの出力確認、寺院見本と紙面の業務受入は別途必要。

一時ファイルはCREATE_NEWでGENERIC_WRITEとDELETE権限を持つハンドルを開き、書込み後も保持する。後から開く読取り側にも削除共有を要求し、拒否時は同じハンドルのFileDispositionInfoで削除予定を指定して閉じる。確定後は削除指定をせず閉じる。DeleteOnCloseフラグは成功時に解除できないため使わない。
