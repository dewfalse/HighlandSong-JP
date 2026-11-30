using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HighlandSongJP.Text;

// Unity に依存しない処理の簡易テスト。 dotnet run --project tests
static class Program
{
    static int _fail;

    static void Check(bool ok, string what)
    {
        Console.WriteLine((ok ? "  OK   " : "  FAIL ") + what);
        if (!ok) _fail++;
    }

    static string V(string s) => s.Replace(JapaneseText.ZWSP, '|');

    static ulong Fnv1a64(byte[] bytes)
    {
        ulong h = 14695981039346656037UL;
        foreach (var b in bytes) h = (h ^ b) * 1099511628211UL;
        return h;
    }

    static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;

        Console.WriteLine("== 文節分割");
        string[] samples =
        {
            "私は山へ行く。",
            "この丘には物語があふれているんだよ、モイラ……",
            "モイラ、また窓から足をぶらぶらさせてるのかい？",
            "そんなことはわかってるよ",
            "「どういう意味？」と彼女は言った。",
            "_ハミッシュおじさんへ……_",
            "OKだよ、Mam。",
            "<i>深い</i>洞窟だ。",
            "ありがとうございましたありがとうございました",
            "自然な位置で折り返されるかを確認します。",
            "私は山へ行く。高い山だ。",
        };
        foreach (var s in samples) Console.WriteLine("  " + s + "  →  " + V(JapaneseText.Segment(s, 12)));

        var seg = JapaneseText.Segment("私は山へ行く。", 10);
        Check(V(seg) == "私は|山へ|行く。", "基本の文節分割");
        Check(V(JapaneseText.Segment("「どういう意味？」と彼女は言った。", 10)).StartsWith("「どういう|意味？」|と"), "括弧と句読点の禁則");
        Check(!JapaneseText.Segment("、。！", 10).Contains(JapaneseText.ZWSP), "記号だけの文は分割しない");
        Check(V(JapaneseText.Segment("私は 山へ 行く。", 10)) == "私は|山へ|行く。", "手動区切り（半角スペース）");
        Check(JapaneseText.Segment("Hello world", 10) == "Hello world", "英文はそのまま");
        Check(JapaneseText.Segment(seg, 10) == seg, "二度通しても同じ（冪等）");
        foreach (var s in samples)
        {
            var r = JapaneseText.Segment(s, 12);
            foreach (var chunk in r.Split(JapaneseText.ZWSP))
            {
                if (chunk.Length == 0) { Check(false, "空の文節: " + V(r)); continue; }
                char first = chunk.TrimStart('_', '<').FirstOrDefault();
                Check("、。！？」』）…ー".IndexOf(chunk[0]) < 0, $"行頭禁則 '{chunk}'");
            }
            Check(r.Replace(JapaneseText.ZWSP.ToString(), "") == s, "区切り以外の文字が変わらない: " + s);
        }
        Check(V(JapaneseText.Segment("自然な位置で折り返されるかを確認します。", 12)).Contains("折り返される"), "複合動詞の途中で切らない");
        Check(V(JapaneseText.Segment("私は山へ行く。", 12)) == "私は|山へ|行く。", "助詞の後は従来どおり切る");
        var longOne = JapaneseText.Segment("ありがとうございましたありがとうございました", 12);
        Check(longOne.Split(JapaneseText.ZWSP).All(c => c.Length <= 12), "長い文節の分割: " + V(longOne));

        Console.WriteLine("== タグを含む語分割");
        var toks = JapaneseText.Tokenize("<space=-0.05em><i>ハミッシュ​おじさんへ……</i><space=0.2em>");
        foreach (var t in toks) Console.WriteLine($"  [{t.GapBefore}] {t.Text}");
        Check(toks.Count == 2, "2 語に分かれる");
        Check(toks[0].Text.EndsWith("</i>") && toks[1].Text.StartsWith("<i>"), "斜体タグを語ごとに閉じ直す");
        Check(toks[1].GapBefore == JapaneseText.Gap.Zero, "日本語の語間は隙間なし");
        var mixed = JapaneseText.Tokenize("ハミッシュ：​<color=#FF1800>Beinn</color> <color=#FF1800>Ruadh</color>​だよ。");
        foreach (var t in mixed) Console.WriteLine($"  [{t.GapBefore}] {t.Text}");
        Check(mixed.Count == 4 && mixed[2].GapBefore == JapaneseText.Gap.Space, "英単語の間はスペース");
        Check(JapaneseText.Tokenize("").Count == 1, "空行は空の語 1 つ（元実装と同じ）");

        Console.WriteLine("== 行分割");
        var widths = new List<float> { 120, 80, 160, 100, 140, 90, 130, 110, 70, 150 };
        var gaps = Enumerable.Repeat(0f, widths.Count - 1).ToList();
        var lines = JpLineBreaker.ChooseLineBreaks(widths, gaps, 500, out float mw);
        foreach (var l in lines) Console.WriteLine($"  語 {l.First}-{l.Last} 幅 {l.Width}");
        Check(lines.Count == 3, "合計 1150 / 最大 500 → 3 行");
        Check(lines.Max(l => l.Width) - lines.Min(l => l.Width) < 200, "行の長さがおおむね揃う");
        var pos = new List<KeyValuePair<float, float>>();
        var size = JpLineBreaker.PositionWords(lines, widths, gaps, 50, mw, pos, 1);
        Check(pos.Count == widths.Count && Math.Abs(size.Value - 150) < 0.01, "配置数と高さ");
        // 英語相当（隙間 30）で元のアルゴリズムと同じ結果になるか（単一行）
        var one = JpLineBreaker.ChooseLineBreaks(new List<float> { 50, 60 }, new List<float> { 30 }, 500, out float w1);
        Check(one.Count == 1 && Math.Abs(w1 - 140) < 0.01, "短い文は 1 行");

        // 吹き出しで偏った例: モイラ、(4) また(2) 窓から(3) 足を(2) ぶらぶらさせてるのかい？(12)
        var bw = new List<float> { 4, 2, 3, 2, 12 };
        var bg = Enumerable.Repeat(0f, 4).ToList();
        var bl = JpLineBreaker.ChooseLineBreaksBalanced(bw, bg, 9, out float bmw);
        foreach (var l in bl) Console.WriteLine($"  均等版: 語 {l.First}-{l.Last} 幅 {l.Width}");
        Check(bl.Count == 3 && bl[0].Last == 1 && bl[1].Last == 3, "均等版: モイラ、また|窓から足を|ぶらぶら…");
        var bl2 = JpLineBreaker.ChooseLineBreaksBalanced(widths, gaps, 500, out _);
        Check(bl2.Count == 3 && bl2.All(l => l.Width <= 500), "均等版: 最大幅を超えない");
        var bl3 = JpLineBreaker.ChooseLineBreaksBalanced(new List<float> { 50, 60 }, new List<float> { 30 }, 500, out float w3);
        Check(bl3.Count == 1 && Math.Abs(w3 - 140) < 0.01, "均等版: 短い文は 1 行");
        var bl4 = JpLineBreaker.ChooseLineBreaksBalanced(new List<float> { 300, 300, 300 }, new List<float> { 0, 0 }, 500, out _);
        Check(bl4.Count == 2 || bl4.Count == 3, "均等版: 収まらなければ行を増やす (" + bl4.Count + " 行)");
        Check(bl4.All(l => l.Width <= 500 || l.First == l.Last), "均等版: 2 語以上の行は最大幅以内");

        Console.WriteLine("== 翻訳辞書");
        string tmp = Path.Combine(Path.GetTempPath(), "hsjp_test.txt");
        File.WriteAllText(tmp,
            "# comment\n" +
            "These hills are awash with stories, Moira...\tこの丘には 物語が あふれてるんだ、 モイラ……\n" +
            "What do you mean, my kind?\tあたしみたいな って どういう意味？\n" +
            "Untranslated line\t\n" +
            "r:^PATH TEXT (.+?) ?/ ?(.+)$\tPATH TEXT {t1}/{t2}\n" +
            "Climb up\t登る\n" +
            "Climb down\t降りる\n" +
            "name:HAMISH\tハミッシュ\n" +
            "Line one\\nLine two\t一行目\\n二行目\n", new UTF8Encoding(false));
        var db = new TranslationDb();
        db.LoadFile(tmp);
        Check(db.TryTranslate("These  hills are awash with stories, Moira...  ", out var ja) && ja.StartsWith("この丘には"), "空白の揺れを吸収して一致");
        Check(db.TryTranslate("\"What do you mean, my kind?\"", out ja) && ja.StartsWith("「") && ja.EndsWith("」"), "引用符つき選択肢 → 「」");
        Check(!db.TryTranslate("Untranslated line", out ja) && db.IsKnownKey("Untranslated line"), "訳が空の行は未訳扱い（キーは既知）");
        Check(db.TryTranslate("PATH TEXT Climb up/Climb down", out ja) && ja == "PATH TEXT 登る/降りる", "正規表現テンプレートと部分訳: " + ja);
        Check(db.TryGetName("HAMISH", out var nm) && nm == "ハミッシュ", "話者名");
        Check(!db.TryTranslate("PATH TEXT Climb up/Jump off", out ja) && db.TakeLastMissingPart() == "Jump off", "部品が未訳ならルールは不一致: " + ja);
        Check(db.TryTranslate("Line one\nLine two", out ja) && ja == "一行目\n二行目", "改行を含むキー");

        File.WriteAllText(tmp,
            "carved toy wolf\t木彫りのおもちゃの狼\n" +
            "r:^There's (.+?) in here\\.$\tここに{t1}がある。\n", new UTF8Encoding(false));
        var db2 = new TranslationDb();
        db2.LoadFile(tmp);
        Check(db2.TryTranslate("There's a carved toy wolf in here.", out ja) && ja == "ここに木彫りのおもちゃの狼がある。", "部品は冠詞を外しても引ける: " + ja);
        // 日誌の「持ち物」ページは "a carved toy wolf" を 1 行として訳しに来るので、1 行まるごとでも冠詞を外した名前を引く
        Check(db2.TryTranslate("a carved toy wolf", out ja) && ja == "木彫りのおもちゃの狼", "1 行まるごとの持ち物名も冠詞を外して引ける: " + ja);
        Check(!db2.TryTranslate("a carved toy bear", out ja), "冠詞を外しても辞書に無ければ未訳");

        Console.WriteLine("== 配布用のハッシュ値のキー");
        // FNV-1a 64 ビットの既知の値（UTF-8 のバイト列に対して計算していることの確認）
        Check(TranslationDb.HashKey("") == 0xcbf29ce484222325UL && TranslationDb.HashKey("a") == 0xaf63dc4c8601ec8cUL, "FNV-1a 64 の既知の値");
        Check(TranslationDb.HashKey("Òrail…") == Fnv1a64(Encoding.UTF8.GetBytes("Òrail…")), "非 ASCII 文字は UTF-8 のバイト列で計算");
        Check(TranslationDb.HashKey("😀x") == Fnv1a64(Encoding.UTF8.GetBytes("😀x")), "サロゲートペアは 4 バイトの UTF-8 で計算");
        string hWolf = TranslationDb.FormatHashKey(TranslationDb.HashKey("carved toy wolf"));
        string hMoira = TranslationDb.FormatHashKey(TranslationDb.HashKey(TranslationDb.Normalize("These  hills are awash with stories, Moira...")));
        string hNone = TranslationDb.FormatHashKey(TranslationDb.HashKey("Untranslated line"));
        Check(TranslationDb.TryParseHashKey(hWolf, out var hv) && hv == TranslationDb.HashKey("carved toy wolf") && hWolf.Length == 18, "h: キーの書式と読み取り: " + hWolf);
        File.WriteAllText(tmp,
            hWolf + "\t木彫りのおもちゃの狼\n" +
            hMoira + "\tこの丘には 物語が あふれてるんだ、 モイラ……\n" +
            hNone + "\t\n" +
            "r:^There's (.+?) in here\\.$\tここに{t1}がある。\n" +
            "map:TEST_MAP\t地図の字幕\n", new UTF8Encoding(false));
        var db3 = new TranslationDb();
        db3.LoadFile(tmp);
        Check(db3.TryTranslate("There's a carved toy wolf in here.", out ja) && ja == "ここに木彫りのおもちゃの狼がある。", "ハッシュ値のキーでも部品・冠詞の扱いは同じ: " + ja);
        Check(db3.TryTranslate("a carved toy wolf", out ja) && ja == "木彫りのおもちゃの狼", "ハッシュ値のキーで 1 行まるごとの持ち物名");
        Check(db3.TryTranslate("These hills are awash with stories, Moira...", out ja) && ja.StartsWith("この丘には"), "ハッシュ値のキーで空白の揺れを吸収");
        Check(!db3.TryTranslate("Untranslated line", out ja) && db3.IsKnownKey("Untranslated line"), "ハッシュ値のキーで訳が空の行は既知・未訳");
        Check(db3.TryGetExact("map:TEST_MAP", out var tm) && tm == "地図の字幕", "map: キーはそのまま引ける");

        Console.WriteLine("== 生成された正規表現ルールが .NET で読めるか");
        string asm = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "translations", "ink_assembled.txt");
        if (File.Exists(asm))
        {
            int n = 0, bad = 0;
            foreach (var l in File.ReadAllLines(asm, Encoding.UTF8))
            {
                if (!l.StartsWith("r:")) continue;
                n++;
                string pat = TranslationDb.Unescape(l.Split('\t')[0]).Substring(2);
                try { new System.Text.RegularExpressions.Regex(pat); }
                catch (ArgumentException e) { bad++; Console.WriteLine("  NG " + pat + " : " + e.Message); }
            }
            Check(n > 0 && bad == 0, $"ink_assembled.txt の正規表現 {n} 件（読めないもの {bad} 件）");

            // 訳ファイル一式をプラグインと同じ処理で読み込めるか
            var all = new TranslationDb();
            all.LoadDirectory(Path.GetDirectoryName(asm));
            foreach (var err in all.LoadErrors) Console.WriteLine("  " + err);
            Check(all.LoadErrors.Count == 0 && all.ExactCount > 0, $"translations フォルダの読み込み: 文 {all.ExactCount} 件, 正規表現 {all.RegexCount} 件, 話者名 {all.NameCount} 件");
            Check(all.TryTranslate("Close the windae, won't ye?", out var cw) && cw == "窓を閉めておくれよ。", "組み立て文の訳を引ける: " + cw);
            string inl = TranslationDb.StripInlineInstructions("Wallace beat back the English at the Bald Edge\n>>> ACHIEVEMENT: A_CorrectlyNamed5Peaks, then escaped into the caves.");
            bool wok = all.TryTranslate(inl, out var wja);
            Check(inl == "Wallace beat back the English at the Bald Edge, then escaped into the caves."
                  && wok && JapaneseText.ContainsJapanese(wja), "途中に混ざった命令行を取り除いて訳す: " + inl + " ⇒ " + wja);
            Check(all.TryGetExact("map:PICKUP_GULLS_PERCH_CLIFF", out var mc) && mc.Contains("カモメの止まり木") && mc.Contains("\n"),
                "地図の字幕を引ける（\\n が改行になる）");
            foreach (var en in new[]
            {
                "There's a carved toy wolf here!",
                "Beltane is in three days.",
                "The view from the Broken Tooth",
                "Hit it with my crowbar",
                "This peak is Hope's Ladder, isn't it?",
                "Between Cat's Hill and the King's Nose, is it?",
                // 進行バナー（>>> PROGRESS: の本文）
                "six days until Beltane",
                "Arrived at 9am on the second day",
                "Arrived at 3pm, three days after Beltane",
                "Arrived at midday on Beltane",
                // AndI() の 3 通り
                "I met a giant.",
                "And I met a giant.",
                "_And_ I got carried by an eagle.",
                "Smugglers took illicit whisky to the Hogshead",
                "Strike the chunk of flint with my crowbar",
                "Whoa! seven bounces!",
                // 末尾の句読点だけが違う 1 行（TranslationDb の句読点フォールバック）
                "Achadh Òrail...",
                "a Roman coin.",
                "\" Achadh Òrail\"?",
                "There are forty-two goshawks still to be found...",
                "_Malin, going steady!_",
                // 実機で英語のまま残っていたもの（2026-11-30 のプレイ）
                "a stout stick",
                "my front door key",
                "a stem of yellow broom",
                "Hit it  with something else ...",
                "Rest in the cavemouth",
                "Take a load off in the cavemouth",
                "Shelter here",
                "... Vast thingie?",
                "... I have no idea what?",
                "Early Afternoon",
                "Mild",
                "Health regain will be <color=#36FF00>fast</color>",
                "Exit to title screen",
                "Last saved a few seconds ago",
                "Last saved 12 minutes ago",
                // 2 回目のプレイで残っていたもの
                "Try something in the lock...",
                "Try something else in the lock...",
                "Try my front door key in the lock",
                "Use something to talk him...",
                "Use something else to talk him...",
                "\"_Tell me more about the castle behind my house..._\"",
                "“_Tell me more about these hills..._”",
                "\"_Tell me more about echoes..._\"",
                "\"_Tell me something else about these hills..._\"",
                "... or keep exploring.",
                "New Item!",
                // 体力の上限が上がったときの通知（C# に直書きの見出しと本文）
                "Getting stronger!",
                "The stronger I get, the further I can run and climb!",
            })
            {
                bool ok = all.TryTranslate(en, out var tja);
                Console.WriteLine($"  {(ok ? "→" : "×")} {en}  ⇒  {tja}");
                Check(ok && JapaneseText.ContainsJapanese(tja) && !tja.Contains("{"), "部品つきの文が訳せる: " + en);
            }
        }
        else
        {
            Check(false, "ink_assembled.txt が見つからない: " + asm);
        }

        Console.WriteLine(_fail == 0 ? "\nすべて成功" : $"\n失敗 {_fail} 件");
        return _fail == 0 ? 0 : 1;
    }
}
