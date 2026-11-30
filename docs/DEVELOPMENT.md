# 開発の手引き

## 必要なもの

- Windows 10 / 11
- [.NET SDK](https://dotnet.microsoft.com/) 8 以上（プラグインのターゲットは .NET Framework 4.6.2。参照アセンブリは NuGet から自動で取得）
- Steam 版 A Highland Song と、そこに入れた BepInEx 5（配布物を `install.bat` で入れれば揃います）
- 翻訳の作業や検証のツールを使う場合: Python 3.10 以上と [UnityPy](https://pypi.org/project/UnityPy/)（`py -3 -m pip install UnityPy`）

### ゲームのフォルダの指定

ゲームのフォルダは PC ごとに違うので、リポジトリのファイルには書いていません。

- `scripts\*.ps1` は、Steam のレジストリと `steamapps\libraryfolders.vdf` から、追加したライブラリも含めて自動で探します。
  `-GameDir "<ゲームのフォルダ>"` で指定することもできます。
- `dotnet build` を直接使うときは、`-p:GameDir="<ゲームのフォルダ>"` か環境変数 `HIGHLAND_SONG_DIR` で指定します。
  どちらも無ければ Steam の既定のライブラリ（`<Steam>\steamapps\common\A Highland Song`）を探します。

## 翻訳ファイルを手元に用意する

翻訳ファイル（`translations\*.txt`、`xunity\*.txt`）はゲームの英語の原文を含むため、リポジトリには入れていません
（`.gitignore` で除外）。作業は、手元の `translations\` と `xunity\` に置いたファイルで行います。

配布用 zip の翻訳データ（英語の原文をハッシュ値に置き換えたもの）から、原文つきの作業用ファイルを作り直すには:

```powershell
# 1. 手元のゲームから、英語の一覧（訳が空のもの）を作る
py -3 tools/extract_ink_lines.py   "<ゲームのフォルダ>\A Highland Song_Data" work\ink_lines.txt
py -3 tools/enumerate_ink_lines.py "<ゲームのフォルダ>\A Highland Song_Data" work\ink_assembled.txt

# 2. 配布用 zip の翻訳データの訳を、ハッシュ値で照合して書き戻す
dotnet run -c Release --project tools/TranslationPacker -- unpack "<展開した zip>\GameFolder\BepInEx\plugins\HighlandSongJP\Translation" work translations

# 3. XUnity 用の UI の辞書は、そのままコピーする
copy "<展開した zip>\GameFolder\BepInEx\Translation\ja\Text\HighlandSongJP_UI.txt" xunity\
```

英語の一覧に無い項目（手書きの部品、UI の文言など）は、原文が分からないため、ハッシュ値（`h:...`）のまま各ファイルの末尾に残ります。
プラグインはハッシュ値の行も英語の行も同じように読めるので、そのままで動きます。
（`work\` は作業用の一時フォルダです。`.gitignore` で除外しています）

## ビルドと配置（開発用）

```powershell
powershell -ExecutionPolicy Bypass -File scripts\deploy.ps1
```

プラグインをビルドし、`translations\*.txt`（原文つき）と `xunity\*.txt` と一緒にゲームの `BepInEx\plugins\HighlandSongJP\` などへコピーします。
`-Packed` を付けると、翻訳ファイルを配布用の形式（ハッシュ値）に変換して配置します（配布物と同じ状態で確かめるとき）。

テスト（Unity に依存しない `src\Text\` の処理。`translations\` があれば、訳ファイル一式の読み込みも確かめます）:

```powershell
dotnet run --project tests
```

## 配布物を作る

```powershell
powershell -ExecutionPolicy Bypass -File scripts\make_release.ps1
```

1. `VERSION` と `src\Plugin.cs` の `Version` が同じか確かめる（版を上げるときは両方と `CHANGELOG.md`、`INSTALL.txt` の 1 行目を直す）
2. BepInEx と XUnity.AutoTranslator の公式の配布 zip を `.deps\` に用意する（無ければ GitHub から取得）。SHA-256 が公式のものと違えば止まる
3. プラグインをビルドし（BepInEx は `.deps\` の公式のものを参照）、テストを実行する
4. 翻訳ファイルを `tools\TranslationPacker` で配布用の形式に変換する。
   変換後に両方を読み込み、すべての英語のキーで同じ訳になることと、ハッシュ値になっていない行が無いことを確かめる
5. 説明書（`INSTALL.txt` → `README.txt`）、ライセンス、`install.bat` などを揃え、
   このPCのパスやユーザー名が配布物に含まれていないかを確かめてから zip にする

出力先は、既定でリポジトリの隣の `release\` フォルダです（`-OutDir` で変更できます）。

```
<作業フォルダ>\
  repo\       このリポジトリ
  release\
    HighlandSong-JP-v0.1.0\       配布物の中身（確認用）
    HighlandSong-JP-v0.1.0.zip    GitHub の Releases に添付するもの
```

配布物の構成:

| パス | 内容 |
|---|---|
| `README.txt` | 説明書（`INSTALL.txt`） |
| `install.bat`, `uninstall.bat`, `scripts\` | インストール・アンインストール（ゲームのフォルダを Steam の設定から探し、`GameFolder\` の中身をコピー／削除する） |
| `GameFolder\` | ゲームのフォルダにコピーするもの（BepInEx、XUnity.AutoTranslator、このMODのプラグインと翻訳データ、設定） |
| `LICENSE.txt`, `THIRD_PARTY_NOTICES.txt`, `licenses\` | ライセンス |
| `CHANGELOG.txt`, `VERSION` | 変更履歴、版 |

`install.ps1` は、ゲームのフォルダに元からあった別の内容のファイルを上書きする前に `HighlandSong-JP_backup\` に退避し、
入れたファイルの一覧をゲームのフォルダの `HighlandSong-JP.installed.json` に記録します。`uninstall.ps1` はこれをもとに元に戻します。

GitHub での公開は、`v0.1.0` のようなタグを付けてリリースを作り、zip を添付します。

## しくみ

XUnity.AutoTranslator の「表示された英語を後から置き換える」方式では、このゲームの台詞表示（1 単語ごとに別のテキストを並べる仕組み）で
日本語が崩れるため、ゲームが文を組み立てる段階で 1 文ごとに日本語へ差し替え、表示部分を日本語向けに置き換えています。

| 対象 | 方法 |
|---|---|
| ink（物語スクリプト）由来の文: 台詞・ナレーション・選択肢・日誌・山の名前など | `InkStylingUtility.ProcessText` の入口で、組み立て済みの英文 1 文をキーに辞書引きして日本語に置換 |
| 台詞・字幕の表示（`AnimatedTextView.Setup`） | 日本語は文節（U+200B 区切り）単位で並べ、文節間の隙間を 0 に。行の長さを揃える改行はゲームと同じ考え方 |
| 文節の区切り | 訳文中の半角スペース（CJK に挟まれたもの）を手動区切りとして使用。無ければ自動分割（ひらがな→漢字の境目、句読点の後など） |
| 疲労・寒さ時の台詞の崩し | 日本語版（「……」の挿入、語頭のかなを「さ、」と震わせる） |
| 表示時間 | 日本語 1 文字を英字 2.2 文字分として計算（設定で変更可） |
| チュートリアル・冒頭の詩（C# に直書き） | 表示前に辞書引き |
| 日誌（ポーズメニュー）の見出し・システムページ・最終セーブ時刻 | 日誌の項目は ink 由来の文と同じ部品なので XUnity の対象外。ページを作った直後に本プラグインの辞書（`ui_strings.txt`）で訳す。山の名前などの 1 行欄は、日本語のとき 1 行のまま縮小して収める |
| 時計の時間帯・地図画面の照準の案内・選択肢の下の「… or walk away.」 | ゲームが「表示中の文字列 != 英語」を毎フレーム比べるので、表示後に書き換えるとラベルが作り直され続ける。メソッド内の英語リテラルの直後に訳を差しこむ（トランスパイラ） |
| 休憩パネル（天気・体力回復の説明） | 表示後に辞書で訳す（天気の語は ink の関数の出力） |
| 地図・リーフレットの画像（英文が絵に描かれている。約 100 枚） | 画像は変えず、見ているあいだ日本語訳の字幕パネルを出す（`MapCaptionOverlay`）。手に入れたときは画像の左、山頂で広げたとき（景色に「？」の印を合わせる場面）は景色を隠さないよう画面下の黒帯の中、日誌の「近くで見る」では拡大された地図の下部。**F8** で表示・非表示 |
| フォント | Windows の日本語フォント（既定は UD デジタル 教科書体）から実行時に SDF フォントを生成し、TextMeshPro の全体フォールバックに登録 |
| メニューなど固定 UI | XUnity.AutoTranslator に任せる（`xunity\HighlandSongJP_UI.txt`）。ただし本プラグインが扱う台詞・選択肢などは XUnity の対象外にする |

### 翻訳辞書の照合

- 英文は空白の揺れをそろえて（`TranslationDb.Normalize`）から照合します。
- 完全一致の訳は、正規化した英文の UTF-8 のバイト列に対する FNV-1a 64 ビットのハッシュ値（`TranslationDb.HashKey`）で引きます。
  英語のまま書いた行も、配布用の `h:0123456789abcdef` の行も、同じ表に入ります。
- 正規表現ルール（`r:`）、話者名（`name:`）、地図の字幕（`map:`）は配布用でもそのままです。

## 翻訳の進め方

1. `translations\ink_lines.txt` の 2 列目に訳を書く（`英語<TAB>日本語<TAB># メモ`）。
   - `_斜体_` と `§色§` の記号は訳文にも残す。
   - 文節の区切りを指定したいときは半角スペースを入れる（表示では詰まる）。例: `この丘には 物語が あふれているんだよ、 モイラ……`
   - メモ欄に「断片」とある行は、分岐で組み立てられる文の一部。単独では表示されないことが多い。
2. `translations\ink_assembled.txt` の 2 列目にも訳を書く。中身は 3 種類:
   - **完成文**: 分岐やシャッフルで組み立てられた文の全パターン（例: `Close it, won't ye?` / `Close the windae, won't ye?`）
   - **穴のある文**: 山の名前・持ち物の名前・数などが入る文の正規表現ルール（例: `r:^There's (.+?) in here\.$` → 訳 `ここに{t1}がある。`）
   - **関数の出力**: 穴に入る部品（持ち物名・山の名前・数の英語表記など）。`{t1}` はこれを辞書で引いて訳す
3. ゲームを遊ぶと、それでも拾えなかった未訳の文が `BepInEx\plugins\HighlandSongJP\untranslated.txt` に記録される。
   ここから任意の .txt（例: `translations\manual.txt`）に移して訳す。
4. ゲーム中に **F10** で訳ファイルを再読み込みできる（台詞は次に表示されるものから反映）。
5. 原文一覧を作り直すとき（ゲームの更新後など）は、既存の訳を引き継いで再生成できる:
   ```powershell
   py -3 tools/extract_ink_lines.py   "<ゲームのフォルダ>\A Highland Song_Data" translations\ink_lines.txt translations
   py -3 tools/enumerate_ink_lines.py "<ゲームのフォルダ>\A Highland Song_Data" translations\ink_assembled.txt translations
   ```

### 下訳の進め方

- 訳語と口調は [GLOSSARY.md](GLOSSARY.md)（用語集・山の名前の対訳表・人物ごとの口調）にそろえる。
- `py -3 tools/drafts.py stats` … ファイルごとの訳済み件数（うち「下訳」の件数）
- `py -3 tools/drafts.py export ink_lines.txt <開始行> <件数>` … 未訳の行を書き出す
- `py -3 tools/drafts.py apply <英語<TAB>日本語 のファイル>` … 同じ原文の行に訳を書き込み、メモ欄に「下訳」と付ける
- メモ欄に「下訳」とある訳は未確認。確認したら「下訳」を消す（配布用の形式に変換するとメモ欄は消える）。
- 持ち物名などの部品は、名前の訳 1 つで「a ...」「the ...」「my ...」をまかなえる（部品を引くときだけ先頭の冠詞を外して探す）。
- 1 行まるごとの文で、末尾の句読点だけが違う形（`Achadh Òrail...` `a Roman coin.` など）は、句読点を外した形を部品として訳し、日本語の句読点（……／。／？／！）を付け直して表示する。
- `py -3 -I tools/untranslated_report.py` … 正規表現ルールや句読点の付け直しでも訳せない「本当に未訳」の件数。
  `py -3 -I tools/untranslated_report.py ink_assembled.txt <開始行> <件数>` でその行を書き出す（`--fragments` を付けると「断片」も含める）。
- `py -3 -I tools/fill_patterns.py` … 組み合わせで大量に生まれる定型文（ラジオ塔の天気予報もどき、転んだときの「〜をひねった！」など）の下訳を対応表から作る。出力は `drafts.py apply` で取りこむ。
- メモ欄に「断片」とあっても、台詞の選択肢として単独で表示されるものが多い（例: `Move!` `Is there another way out?`）。文として完結している断片は訳しておく。

### 正規表現ルール

`r:正規表現<TAB>訳` の形式。訳の中の `{1}` はキャプチャそのまま、`{t1}` はキャプチャを辞書で訳したもの。
例: `r:^PATH TEXT (.+?) / (.+)$<TAB>PATH TEXT {t1} / {t2}`

- `{tN}` の部品が辞書に無いときは、そのルールは**一致しなかった扱い**になる（英語のまま表示され、未訳ログに部品も記録される）。
  穴の多いルール（`r:^(.+?)\?$` など）でも、辞書に載っている部品のときだけ働くので安全。
- 訳が空のルールは読み込まれない（生成された雛形は、訳を書くまで何もしない）。配布用の形式にも入れない。

### 列挙ツールの検証

本物の ink ランタイムでストーリーをランダムに実行し、出てきた文が訳ファイルで拾えるかを調べられる。
ink の JSON（`core.json`）は、ゲームのデータから次のように書き出せる（`.gitignore` で除外済み）:

```powershell
py -3 -c "import json,sys; sys.path.insert(0,'tools'); import extract_ink_lines as e; json.dump(e.load_ink_json(sys.argv[1]), open('core.json','w',encoding='utf-8'), ensure_ascii=False)" "<ゲームのフォルダ>\A Highland Song_Data"
dotnet run --project tools/InkSampler -c Release -- core.json sample.tsv 4000
py -3 tools/check_coverage.py sample.tsv translations
```

2026-11-30 時点では、別々の乱数で 2 回（4,000 回・6,000 回）試して、ランタイムで出た文の 99.6〜99.7% を完成文または正規表現で拾えている（残りは仮の外部関数によるエラー表示や効果音的な文字列など）。
外部関数（C# 側の処理）は仮の値で動かしているので、実際のゲームでしか通らない分岐は検証できていない。

「キーがあるか」ではなく「今の訳で実際に日本語になるか」は次で測れる（部品まで訳せるかも含めて判定）:

```powershell
py -3 -I tools/sample_translation_rate.py sample.tsv missing.tsv
```

2026-11-30 時点（下訳がひととおり入った段階）で、表示回数ベース 96.6〜96.9%、異なる文ベース 99.5〜99.6%。
残りはほぼ仮の外部関数によるエラー表示（`[ ERROR: ...`）とテスト用の小道具の台詞。

## 設定（BepInEx\config\jp.highlandsong.localization.cfg）

- `[General] LogUntranslated` 未訳の文を `untranslated.txt` に記録するか（既定 true）。`[General] ReloadKey` 訳ファイルの再読み込み（既定 F10）
- `[Layout] MaxChunkChars` 自動分割で 1 文節に入れる最大文字数（既定 12）
- `[Layout] JapaneseReadWeight` 表示時間の計算での日本語 1 文字の重み（既定 2.2）
- `[Font] FontFiles` 使うフォントの候補（`;` 区切り、先頭から順に試す）。既定は `Fonts\*;UDDigiKyokashoN-R.ttc;YuGothM.ttc;meiryo.ttc;msgothic.ttc`。
  ファイル名だけの指定は、プラグインフォルダ → Windows のフォントフォルダ → ユーザーごとのフォントフォルダの順に探す。
  プラグインフォルダに `Fonts` を作って ttf/otf/ttc を置くと最優先で使う。`%WINDIR%` などの環境変数も書ける
- `[Font] Scale` 日本語の文字の大きさの倍率
- `[Font] SpacingOffset` 日本語フォントだけに加える文字間隔（負の値で詰まる）
- `[Font] ForceJapaneseGlyphs` ゲームの英字フォントから外して日本語フォントで描く文字（既定「…‥」。英字フォントの「…」は下寄りで小さいため）
- `[Maps] ShowCaptions` 地図・リーフレットの日本語訳の字幕を出すか（既定 true）。`[Maps] ToggleKey` 表示切り替えキー（既定 F8）。`[Maps] CaptionScale` 字幕の文字の大きさ
- `[Debug] SelfTest` 開発用。true にすると **F9** で字幕・吹き出しに日本語のテスト文を流してスクリーンショット（`selftest_*.png`）、**F11** でゲーム内スクリーンショット（`shot_*.png`）、**F6** で「強くなってきた！」の通知を表示（表示だけで体力は変わらない）、**F7** で持っている地図の字幕を順に表示（Shift+F7 で終了、Ctrl+F7 で黒帯の中に出す表示に切り替え）。全画面表示中は Windows 側の画面キャプチャが真っ黒になるため、こちらを使う

## 動作確認のメモ

- BepInEx は `winhttp.dll` 経由で読み込まれる（`winhttp.dll` の名前を変えると無効化される）。
- 起動後、タイトル画面までは Esc を 4 回（音楽タイミング調整 → ヘッドホンの案内 → inkle ロゴ → 冒頭の詩）。素早く押すとゲームが終了するので 1 回ずつ。
- ゲームプレイを伴う確認の前に、セーブデータ（`%USERPROFILE%\AppData\LocalLow\Inkle Ltd\A Highland Song`）をバックアップしておく。

## 既知の制限・今後の課題

- 訳は下訳がひととおり入った段階（メモ欄に「下訳」とあるものは未確認）。
- XUnity 側の辞書（`xunity\HighlandSongJP_UI.txt`）には、ゲームが毎フレーム表示中の文字列と比べるラベル（時計の時間帯など）を載せないこと。XUnity が表示後に書き換えると比較が毎回食い違い、ラベルが作り直され続ける。そういうラベルは本プラグインのトランスパイラで訳す。
- 列挙ツールは引数の値を評価しないため、実際には出ない部品の組み合わせも少し混ざる（訳さなくてよい。冠詞が重なる「my a ...」などは自動で除いている）。
- 変数の中身が ink の外（C# 側）で決まるもの、関数が数値を計算して作る文などは列挙しきれない。これらは untranslated.txt で拾う。
- ゲームが更新されて英文が変わると、その文は英語に戻る（クラッシュはしない）。

## 地図の字幕の作り方

地図の画像は `resources.assets` にあり、名前は ink のプロップ名と同じ（例: `PICKUP_GULLS_PERCH_CLIFF`）。
UnityPy で画像を書き出し、印刷文字は Windows 標準の OCR（Windows.Media.Ocr）で下読みし、手書きは画像を見て書き起こした。
訳は `translations\map_captions.txt` に `map:名前<TAB>訳` の形で 1 行ずつ（改行は `\n`）。1 行目に何の紙か、最後に「図中：」として絵の中の短い書き込み。
ドイツ語の電報・メモは英語版でもドイツ語のままなので、ドイツ語であることを示したうえで訳を付けている。
