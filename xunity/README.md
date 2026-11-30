# xunity/ — XUnity.AutoTranslator 用の UI の辞書（リポジトリには含めていません）

メニューやダイアログなど、固定の UI の文字を XUnity.AutoTranslator で置き換えるための辞書
（`HighlandSongJP_UI.txt`、XUnity の `英語=日本語` 形式）を手元で置くフォルダです。
ゲームの英語の文字列を含むため、Git の管理対象から外しています（`.gitignore`）。

配置先はゲームフォルダの `BepInEx\Translation\ja\Text\`（`scripts/deploy.ps1` と `scripts/make_release.ps1` がコピーします）。
配布用 zip に入っているもの（`GameFolder\BepInEx\Translation\ja\Text\HighlandSongJP_UI.txt`）を、このフォルダにコピーして使えます。

注意: ゲームが「表示中の文字列と英語」を毎フレーム比べるラベル（時計の時間帯、地図画面の照準の案内など）は
ここに載せないこと。XUnity が表示後に書き換えると比較が毎回食い違い、ラベルが作り直され続けます。
そういうラベルはプラグインのトランスパイラで訳します（`src/Patches/UiPatches.cs`）。
