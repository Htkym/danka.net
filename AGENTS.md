# 作業フォルダー

Fleetのworktree、一時ファイル、検証資料は、このリポジトリの`artifacts/fleet-mvp/`内に置く。`D:/gitroot`直下に追加の作業フォルダーを作らない。

元から未追跡の`concept/`10ファイルは変更・削除・stageしない。並列作業でもdotnetのbuild/test/restoreはRootだけが逐次実行する。Zen.MVVMの参照先出力を共有しているためである。
