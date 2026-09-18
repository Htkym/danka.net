# 墓所案内の固定文字に使うフォント

DroidSansFallback.ttf。Apache License 2.0。元配布のNOTICE（Apache本文を含む）とMODULE_LICENSE_APACHE2を保持する。フォントの改変はしていない。

- 取得元: https://android.googlesource.com/platform/frameworks/base/+/56a2301c7a1169a0692cadaeb48b9a6385d700f5/data/fonts/
- commit: 56a2301c7a1169a0692cadaeb48b9a6385d700f5
- font blob: 2b75113962a47a66274144a4fa0d6ae52b5d7db7
- SHA256: 05D71B179EF97B82CF1BB91CEF290C600A510F77F39B4964359E3EF88378C79D
- 取得日: 2026-09-19。Gitilesのformat=TEXTをBase64復号して保存。

固定ラベルの描画用であり、任意の寺院の外字・異体字・IVS・縦書きへの対応を保証しない。原文は別にUnicodeのまま保持する。案内PDFに氏名・法名を出力しない。

初期候補DroidSansJapanese.ttfはcmapがformat12だけで、PDFsharp6.2.4のXFont生成時に失敗した。DroidSansFallback.ttfは同じ固定commit/ライセンスで、BMP用format4と補助面用format12を持つことをバイナリ表から確認した。固定ラベルのPDF実生成は担当の再試験で確認する。
