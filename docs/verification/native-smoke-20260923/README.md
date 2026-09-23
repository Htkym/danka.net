# 架空保存先でのWinUI限定操作

2026-09-23。既存の架空データを`artifacts/fleet-mvp/native-final-20260923/workspace`へコピーし、Release x64を`winapp run`で開いた。試験用の管理者でログインし、世帯画面、利用者と監査画面、空の墓地区画図画面へ移動した。管理画面の利用者一覧と登録欄を目視確認し、地図の「台帳の区画を開く」ボタンが区画未選択では無効であることをUI Automationで確認した。自動バックアップの成功表示を確認して通常の閉じる操作で終了した。開発用loose packageの登録は維持されている。

保存・編集、区画と図形の実データ往復、案内PDF、隔離書出し・取込、IME・表示拡大、対象PCでのMSIX導入は今回操作していない。これらの受入合格とは扱わない。画面画像は`artifacts/fleet-mvp/native-final-20260923/admin.png`と`map.png`。
