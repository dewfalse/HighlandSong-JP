# サードパーティーのソフトウェア

配布用 zip の `GameFolder\` には、MOD を動かすために次のソフトウェアを同梱しています。
どれも下の「入手元」にある公式の配布 zip の中身を、改変せずにそのまま入れています
（ゲームフォルダの直下に置かれる BepInEx の `changelog.txt` だけは入れていません）。
ライセンスの全文は、配布用 zip とこのリポジトリの `licenses\` フォルダにあります。

## BepInEx 5.4.23.5

- 入手元: https://github.com/BepInEx/BepInEx/releases/tag/v5.4.23.5 （`BepInEx_win_x64_5.4.23.5.zip`）
- SHA-256: `82f9878551030f54657792c0740d9d51a09500eeae1fba21106b0c441e6732c4`

| 同梱ファイル | ソフトウェア | ライセンス（`licenses\` のファイル） | ソースコード |
|---|---|---|---|
| `BepInEx\core\BepInEx.dll`, `BepInEx.Preloader.dll`（と同名の `.xml`） | BepInEx 5.4.23.5 | GNU LGPL 2.1（`BepInEx-LICENSE.txt`） | https://github.com/BepInEx/BepInEx/tree/v5.4.23.5 |
| `winhttp.dll`, `doorstop_config.ini`, `.doorstop_version` | UnityDoorstop 4.5.0 | GNU LGPL 2.1（`UnityDoorstop-LICENSE.txt`） | https://github.com/NeighTools/UnityDoorstop |
| `BepInEx\core\0Harmony.dll`（と `.xml`） | HarmonyX 2.9.0 | MIT（`HarmonyX-LICENSE.txt`） | https://github.com/BepInEx/HarmonyX |
| `BepInEx\core\BepInEx.Harmony.dll`（と `.xml`）, `HarmonyXInterop.dll`, `0Harmony20.dll` | BepInEx.Harmony（古い Harmony を使う MOD との互換用。Harmony 2.0 を含む） | MIT（`BepInEx.Harmony-LICENSE.txt`）、Harmony は MIT（`Harmony-LICENSE.txt`） | https://github.com/BepInEx/BepInEx.Harmony 、https://github.com/pardeike/Harmony |
| `BepInEx\core\MonoMod.Utils.dll`, `MonoMod.RuntimeDetour.dll`（と `.xml`） | MonoMod 22.01.29.01 | MIT（`MonoMod-LICENSE.txt`） | https://github.com/MonoMod/MonoMod |
| `BepInEx\core\Mono.Cecil.dll`, `Mono.Cecil.Mdb.dll`, `Mono.Cecil.Pdb.dll`, `Mono.Cecil.Rocks.dll` | Mono.Cecil 0.10.4 | MIT（`Mono.Cecil-LICENSE.txt`） | https://github.com/jbevain/cecil |

BepInEx と UnityDoorstop（LGPL 2.1）は改変していません。ソースコードは上の入手元で公開されています。
このMODのプラグインは BepInEx の公開されている機能だけを使う別のプログラムなので、
BepInEx を別の版（同じ BepInEx 5 系）に置き換えて使うこともできます。

## XUnity.AutoTranslator 5.6.1

- 入手元: https://github.com/bbepis/XUnity.AutoTranslator/releases/tag/v5.6.1 （`XUnity.AutoTranslator-BepInEx-5.6.1.zip`）
- SHA-256: `fbb7d1bbe2c7cc168da6dccbc500fb74786a85a548f52495c8a1592ac46407f5`

| 同梱ファイル | ソフトウェア | ライセンス（`licenses\` のファイル） | ソースコード |
|---|---|---|---|
| `BepInEx\core\XUnity.Common.dll`、`BepInEx\plugins\XUnity.AutoTranslator\`（`Translators\` を含む）、`BepInEx\plugins\XUnity.ResourceRedirector\`、`BepInEx\plugins\README (AutoTranslator).md` | XUnity.AutoTranslator 5.6.1（XUnity.Common 1.0.4、XUnity.ResourceRedirector 2.1.0 を含む） | MIT（`XUnity.AutoTranslator-LICENSE.txt`） | https://github.com/bbepis/XUnity.AutoTranslator |
| `BepInEx\plugins\XUnity.AutoTranslator\ExIni.dll` | ExIni 1.0.2.1 | MIT（`ExIni-LICENSE.txt`） | https://github.com/usagirei/ExIni |
| `BepInEx\plugins\XUnity.AutoTranslator\Translators\FullNET\Newtonsoft.Json.dll` | Json.NET 13.0.1 | MIT（`Newtonsoft.Json-LICENSE.txt`） | https://github.com/JamesNK/Newtonsoft.Json |

`BepInEx\config\AutoTranslatorConfig.ini` は、このMOD用に用意した XUnity.AutoTranslator の設定です
（翻訳先を日本語にし、機械翻訳サービスを使わない設定）。
`Translators\` の機械翻訳用のファイルは公式の配布物に含まれているものですが、この設定では使いません。

## フォント（同梱していません）

日本語の表示には、プレイヤーの Windows に入っている日本語フォントを、ゲームの実行中にだけ読み込んで使います
（UD デジタル 教科書体 → 游ゴシック → メイリオ → MS ゴシックの順に探します）。
フォントのファイルは配布物に含まず、ゲームのフォルダなどに書き出すこともありません。

## このMOD

`BepInEx\plugins\HighlandSongJP\`（プラグイン `HighlandSongJP.dll` と翻訳データ）は、このMODの作者によるもので、
MIT ライセンスです（`LICENSE.txt`）。

## ゲーム本体

「A Highland Song」の著作権は inkle Ltd. に帰属します。このMODは非公式のファンメイドで、inkle とは関係ありません。
配布物にゲームのファイル（プログラム、画像、音声、文章）は含みません。
翻訳データには英語の原文を入れず、原文を正規化した文字列のハッシュ値（FNV-1a 64 ビット）をキーにしています。
ただし、文の形で照合する正規表現ルールには、文の型を表す英語の断片が含まれます。
