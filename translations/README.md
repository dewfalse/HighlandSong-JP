# translations/ — 翻訳ファイル（リポジトリには含めていません）

このフォルダの `*.txt`（`英語<TAB>日本語` の形式の翻訳ファイル）は、ゲームの英語の原文をそのまま含むため、
Git の管理対象から外しています（`.gitignore`）。手元で作業するときだけ、ここに置きます。

| ファイル | 内容 |
|---|---|
| `ink_lines.txt` | ink の原文一覧（1 つの文字列でできた行）。`tools/extract_ink_lines.py` で生成 |
| `ink_assembled.txt` | 組み立てられた完成形の文・正規表現ルール・部品。`tools/enumerate_ink_lines.py` で生成 |
| `csharp_strings.txt` | C# に直書きの英文（冒頭の詩・チュートリアル） |
| `names_and_rules.txt` | 話者名と、手書きの正規表現ルール・部品 |
| `ui_strings.txt` | C# に直書きの UI ラベルのうち、プラグインが訳すもの |
| `map_captions.txt` | 地図・リーフレットの画像に描かれた英文の訳（`map:スプライト名<TAB>字幕`） |

配布用 zip には、`tools/TranslationPacker` で英語の原文をハッシュ値（`h:0123456789abcdef`）に置き換えた形式で入れます。
プラグインはどちらの形式も読めます。

配布用のファイルから、原文つきの作業用ファイルを作り直す手順は [docs/DEVELOPMENT.md](../docs/DEVELOPMENT.md) の
「翻訳ファイルを手元に用意する」を見てください。
