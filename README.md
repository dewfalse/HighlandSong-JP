# A Highland Song 日本語化MOD（HighlandSong-JP）

inkle のアドベンチャー「[A Highland Song](https://store.steampowered.com/app/1240060/)」（Steam 版）を
日本語で遊べるようにする、非公式のファンメイド日本語化MODです。BepInEx 5 のプラグインとして動きます。

- 台詞、ナレーション、選択肢、日誌（ポーズメニュー）、持ち物、山の名前、時計、休憩の画面、チュートリアル、メニューを日本語化
- 台詞は日本語の文節単位で並べ、行の長さをそろえて改行（このゲームの台詞表示は 1 単語ずつ並べる仕組みのため、表示部分を日本語向けに置き換えています）
- 英語が描かれた地図・手紙・リーフレットの画像を見ているあいだ、日本語訳の字幕を表示（**F8** で切り替え）
- 日本語フォントは、プレイヤーの Windows に入っているフォントをゲームの実行中に読み込んで使います（同梱しません）
- ゲームのファイルは書き換えません

> [!NOTE]
> v0.1.x は試験公開版です。訳はひととおり入っていますが下訳の段階で、不自然な訳や英語のまま表示される文があります。

## 遊び方（プレイヤー向け）

1. [Releases](../../releases) から最新の `HighlandSong-JP-v*.zip` をダウンロードして展開します。
2. ゲームを終了した状態で `install.bat` をダブルクリックします。
   ゲームのフォルダは Steam の設定（別のドライブに追加したライブラリも含む）から自動で探します。
3. Steam からゲームを起動します。

詳しい手順、手動でのインストール、アンインストール、うまくいかないときの対処は
[INSTALL.txt](INSTALL.txt)（zip の中では `README.txt`）を見てください。

### 動作環境

- Windows 10 / 11（64ビット）、Steam 版 A Highland Song（バージョン 1.2.3、Steam のビルド 14317561 で確認）
- Windows の日本語フォント（UD デジタル 教科書体、游ゴシック、メイリオ、MS ゴシックのどれか）

## 翻訳データについて

このリポジトリには、翻訳データ（訳文のファイル）を含めていません。
翻訳データはゲームの英語の文を照合のキーにしているため、配布用 zip にだけ、英語の原文の代わりに
原文のハッシュ値をキーにした形式で入れています（プラグインは表示しようとする英文のハッシュ値で訳を引きます）。

翻訳や開発に参加する場合は、[docs/DEVELOPMENT.md](docs/DEVELOPMENT.md) の
「翻訳ファイルを手元に用意する」の手順で、配布用 zip と手元のゲームから原文つきの作業用ファイルを作れます。
誤訳や英語のまま残った文は、画面写真や `BepInEx\plugins\HighlandSongJP\untranslated.txt` と一緒に
Issues で知らせてもらえると助かります。

## しくみ

| 対象 | 方法 |
|---|---|
| ink（物語スクリプト）の文: 台詞・ナレーション・選択肢・日誌・山の名前など | ゲームが組み立てた英文 1 文を、表示の前（`InkStylingUtility.ProcessText`）に辞書で日本語に置き換える |
| 台詞・字幕の表示 | 日本語は文節単位で並べ、行の長さをそろえて改行する（`AnimatedTextView.Setup`） |
| C# に直接書かれた文（チュートリアル、時計、休憩の画面、日誌の見出しなど） | 表示の直前の訳、またはメソッド内の英語の文字列を訳に差し替えるパッチ |
| 地図・リーフレットの画像 | 画像は変えず、見ているあいだ日本語訳の字幕パネルを重ねる |
| メニューなど固定の UI | XUnity.AutoTranslator の辞書で置き換える |
| フォント | Windows の日本語フォントから実行時に TextMeshPro の SDF フォントを作り、フォールバックに登録する |

詳しくは [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md) を見てください。

## フォルダ構成

| パス | 内容 |
|---|---|
| `src/` | プラグイン本体（C#、.NET Framework 4.6.2） |
| `src/Text/` | Unity に依存しない日本語処理（文節分割・行分割・翻訳辞書） |
| `src/Patches/` | ゲームへのパッチ（HarmonyX） |
| `tests/` | `src/Text/` のテスト（`dotnet run --project tests`） |
| `tools/` | 原文一覧の生成・下訳・検証のツール（Python）、`TranslationPacker`（翻訳ファイルの配布用変換）、`InkSampler`（検証用） |
| `scripts/` | `deploy.ps1`（開発用の配置）、`make_release.ps1`（配布物の作成）、`install.ps1` / `uninstall.ps1`（配布物に入れるもの） |
| `dist/` | 配布物にだけ入れるファイル（`install.bat`、`uninstall.bat`、XUnity.AutoTranslator の設定） |
| `licenses/` | 同梱するサードパーティーのソフトウェアのライセンス全文 |
| `docs/` | 開発の手引き（`DEVELOPMENT.md`）、用語集・口調ガイド（`GLOSSARY.md`） |
| `translations/`, `xunity/` | 翻訳ファイルを手元に置く場所（Git の管理対象外） |
| `INSTALL.txt` | プレイヤー向けの説明書（配布物では `README.txt`） |

## ライセンス

- このリポジトリのプログラムと、配布物の日本語の訳文は [MIT License](LICENSE) です。
- 「A Highland Song」の著作権は inkle Ltd. に帰属します。このMODは非公式のファンメイドで、inkle とは関係ありません。
  開発元へのお問い合わせはご遠慮ください。
- 配布物に同梱している BepInEx（LGPL-2.1）、XUnity.AutoTranslator（MIT）などについては
  [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) と [licenses/](licenses/) を見てください。
