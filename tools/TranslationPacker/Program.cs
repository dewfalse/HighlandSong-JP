using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HighlandSongJP.Text;

// 翻訳ファイルの配布用変換ツール。
//
//   pack   <英語の翻訳フォルダ> <出力フォルダ> [版]
//       translations/*.txt（英語<TAB>日本語）を、英語のキーをハッシュ値（h:0123456789abcdef）に置き換えた
//       配布用のファイルにする。コメントとメモ欄は捨てる（英語の例文やメモを配布物に含めないため）。
//       正規表現ルール（r:）、話者名（name:）、地図の字幕（map:）はそのまま残す。
//       変換後に両方を読み込み、すべてのキーで訳が一致することを確かめる。
//
//   unpack <配布の翻訳フォルダ> <英語の一覧のフォルダ> <出力フォルダ>
//       tools/extract_ink_lines.py と tools/enumerate_ink_lines.py で手元のゲームから作った英語の一覧
//       （訳が空のファイル）に、配布用ファイルの訳をハッシュ値で照合して書き戻す。
//       一覧に無かった項目は、ハッシュ値のまま各ファイルの末尾に残す（プラグインはどちらの形式も読める）。
internal static class Program
{
    static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

    static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        try
        {
            if (args.Length >= 3 && args[0] == "pack") return Pack(args[1], args[2], args.Length > 3 ? args[3] : null);
            if (args.Length >= 4 && args[0] == "unpack") return Unpack(args[1], args[2], args[3]);
            if (args.Length >= 3 && args[0] == "compare") return Verify(args[1], args[2], KeysOf(args[1]), requireHashed: false);
            Console.Error.WriteLine("使い方:");
            Console.Error.WriteLine("  pack   <英語の翻訳フォルダ> <出力フォルダ> [版]");
            Console.Error.WriteLine("  unpack <配布の翻訳フォルダ> <英語の一覧のフォルダ> <出力フォルダ>");
            Console.Error.WriteLine("  compare <英語の翻訳フォルダ> <比べるフォルダ>   （英語のキーすべてで訳が同じか）");
            return 2;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("エラー: " + e.Message);
            return 1;
        }
    }

    static string[] TxtFiles(string dir)
    {
        if (!Directory.Exists(dir)) throw new DirectoryNotFoundException("フォルダがありません: " + dir);
        var files = Directory.GetFiles(dir, "*.txt", SearchOption.TopDirectoryOnly);
        Array.Sort(files, StringComparer.OrdinalIgnoreCase); // TranslationDb.LoadDirectory と同じ順（後の行が勝つ）
        return files;
    }

    /// <summary>1 行を (キー, 訳, メモ) に分ける。コメント・空行は null。</summary>
    static string[] SplitLine(string line, bool first)
    {
        if (line.Length == 0) return null;
        if (first && line[0] == '﻿') line = line.Substring(1);
        if (line.StartsWith("#") || line.StartsWith("//")) return null;
        var parts = line.Split('\t');
        if (TranslationDb.Unescape(parts[0]).Trim().Length == 0) return null;
        return new[] { parts[0], parts.Length > 1 ? parts[1] : "", parts.Length > 2 ? string.Join("\t", parts, 2, parts.Length - 2) : "" };
    }

    static bool IsPlainSpecial(string rawKey) =>
        rawKey.StartsWith("r:") || rawKey.StartsWith("name:") || rawKey.StartsWith("map:");

    static string HashOf(string rawKey)
    {
        string nk = TranslationDb.Normalize(TranslationDb.Unescape(rawKey));
        return nk.Length == 0 ? null : TranslationDb.FormatHashKey(TranslationDb.HashKey(nk));
    }

    // ------------------------------------------------------------------ pack

    static int Pack(string srcDir, string outDir, string version)
    {
        Directory.CreateDirectory(outDir);
        var hashOwner = new Dictionary<string, string>(StringComparer.Ordinal); // ハッシュ → 正規化した英語（衝突の検出）
        var allKeys = new List<string>();
        int written = 0, dropped = 0;

        foreach (var path in TxtFiles(srcDir))
        {
            string name = Path.GetFileName(path);
            var lines = File.ReadAllLines(path, Encoding.UTF8);
            var sb = new StringBuilder();
            sb.Append("# A Highland Song 日本語化MOD（HighlandSong-JP）翻訳データ: ").Append(name);
            if (!string.IsNullOrEmpty(version)) sb.Append("  v").Append(version);
            sb.Append("\r\n");
            sb.Append("# 英語の原文は含めず、正規化した原文のハッシュ値（h:）をキーにしています。形式: キー<TAB>日本語\r\n");
            sb.Append("# r: は正規表現ルール、name: は話者名、map: は地図の画像の名前です。\r\n");

            int n = 0;
            for (int i = 0; i < lines.Length; i++)
            {
                var p = SplitLine(lines[i], i == 0);
                if (p == null) continue;
                string rawKey = p[0], value = p[1];
                string key = TranslationDb.Unescape(rawKey);
                if (IsPlainSpecial(key) || TranslationDb.TryParseHashKey(key.Trim(), out _))
                {
                    if (value.Trim().Length == 0 && !key.StartsWith("h:")) { dropped++; continue; } // 未訳のルールは載せない
                    sb.Append(rawKey).Append('\t').Append(value).Append("\r\n");
                    n++;
                    continue;
                }
                string nk = TranslationDb.Normalize(key);
                if (nk.Length == 0) continue;
                string hk = TranslationDb.FormatHashKey(TranslationDb.HashKey(nk));
                if (hashOwner.TryGetValue(hk, out var owner) && owner != nk)
                    throw new InvalidOperationException($"ハッシュ値が衝突しました: {hk}\n  {owner}\n  {nk}");
                hashOwner[hk] = nk;
                allKeys.Add(nk);
                sb.Append(hk).Append('\t').Append(value).Append("\r\n"); // 訳が空でも「既知のキー」として残す（未訳ログの重複防止）
                n++;
            }
            File.WriteAllText(Path.Combine(outDir, name), sb.ToString(), Utf8NoBom);
            written += n;
            Console.WriteLine($"{name,-24} {n,6} 行");
        }
        Console.WriteLine($"合計 {written} 行（未訳の正規表現ルールなど {dropped} 行は除外）");

        return Verify(srcDir, outDir, allKeys, requireHashed: true);
    }

    /// <summary>フォルダ内のファイルにある英語のキー（正規化済み）。</summary>
    static List<string> KeysOf(string dir)
    {
        var keys = new List<string>();
        foreach (var path in TxtFiles(dir))
        {
            var lines = File.ReadAllLines(path, Encoding.UTF8);
            for (int i = 0; i < lines.Length; i++)
            {
                var p = SplitLine(lines[i], i == 0);
                if (p == null) continue;
                string key = TranslationDb.Unescape(p[0]);
                if (IsPlainSpecial(key) || TranslationDb.TryParseHashKey(key.Trim(), out _)) continue;
                string nk = TranslationDb.Normalize(key);
                if (nk.Length > 0) keys.Add(nk);
            }
        }
        return keys;
    }

    static int Verify(string srcDir, string outDir, List<string> keys, bool requireHashed)
    {
        var en = new TranslationDb();
        en.LoadDirectory(srcDir);
        var packed = new TranslationDb();
        packed.LoadDirectory(outDir);
        foreach (var e in en.LoadErrors.Concat(packed.LoadErrors)) Console.Error.WriteLine("読み込みエラー: " + e);

        int bad = 0;
        if (en.ExactCount != packed.ExactCount || en.RegexCount != packed.RegexCount || en.NameCount != packed.NameCount)
        {
            Console.Error.WriteLine($"件数が一致しません: 英語 {en.ExactCount}/{en.RegexCount}/{en.NameCount}, 配布用 {packed.ExactCount}/{packed.RegexCount}/{packed.NameCount}");
            bad++;
        }
        foreach (var k in keys.Distinct(StringComparer.Ordinal))
        {
            bool a = en.TryTranslate(k, out var ja);
            bool b = packed.TryTranslate(k, out var jb);
            if (a != b || (a && ja != jb) || en.IsKnownKey(k) != packed.IsKnownKey(k))
            {
                if (bad++ < 20) Console.Error.WriteLine($"訳が一致しません: {k}\n  英語版: {ja}\n  配布用: {jb}");
            }
        }

        // 配布用ファイルに英語の行が残っていないか（キーが h: r: name: map: 以外の行が無いこと）
        foreach (var path in requireHashed ? TxtFiles(outDir) : new string[0])
        {
            var lines = File.ReadAllLines(path, Encoding.UTF8);
            for (int i = 0; i < lines.Length; i++)
            {
                var p = SplitLine(lines[i], i == 0);
                if (p == null) continue;
                string key = TranslationDb.Unescape(p[0]);
                if (!IsPlainSpecial(key) && !TranslationDb.TryParseHashKey(key.Trim(), out _))
                {
                    if (bad++ < 40) Console.Error.WriteLine($"{Path.GetFileName(path)}:{i + 1}: ハッシュになっていない行: {p[0]}");
                }
            }
        }

        if (bad > 0 || en.LoadErrors.Count > 0 || packed.LoadErrors.Count > 0)
        {
            Console.Error.WriteLine($"検証に失敗しました（{bad} 件）");
            return 1;
        }
        Console.WriteLine($"検証OK: 文 {packed.ExactCount} 件, 正規表現 {packed.RegexCount} 件, 話者名 {packed.NameCount} 件。英語のキー {keys.Count} 件すべてで同じ訳になります");
        return 0;
    }

    // ------------------------------------------------------------------ unpack

    sealed class Entry
    {
        public string File, RawKey, Value;
        public bool Used;
    }

    static int Unpack(string packedDir, string templateDir, string outDir)
    {
        // 配布用ファイルの訳（後の行が勝つ）
        var byKey = new Dictionary<string, Entry>(StringComparer.Ordinal);
        var entries = new List<Entry>();
        foreach (var path in TxtFiles(packedDir))
        {
            var lines = File.ReadAllLines(path, Encoding.UTF8);
            for (int i = 0; i < lines.Length; i++)
            {
                var p = SplitLine(lines[i], i == 0);
                if (p == null) continue;
                string key = TranslationDb.Unescape(p[0]).Trim();
                var e = new Entry { File = Path.GetFileName(path), RawKey = p[0], Value = p[1] };
                entries.Add(e);
                if (byKey.TryGetValue(key, out var old)) old.Used = true; // 上書きされた古い行は出力しない
                byKey[key] = e;
            }
        }

        Directory.CreateDirectory(outDir);
        int filled = 0, empty = 0;
        var written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in TxtFiles(templateDir))
        {
            string name = Path.GetFileName(path);
            var lines = File.ReadAllLines(path, Encoding.UTF8);
            var sb = new StringBuilder();
            for (int i = 0; i < lines.Length; i++)
            {
                var p = SplitLine(lines[i], i == 0);
                if (p == null) { sb.Append(i == 0 ? lines[i].TrimStart('﻿') : lines[i]).Append('\n'); continue; }
                string key = TranslationDb.Unescape(p[0]);
                string lookup = IsPlainSpecial(key) ? key.Trim() : HashOf(p[0]);
                if (lookup != null && byKey.TryGetValue(lookup, out var e) && p[1].Length == 0)
                {
                    e.Used = true;
                    if (e.Value.Length > 0) filled++; else empty++;
                    sb.Append(p[0]).Append('\t').Append(e.Value);
                    if (p[2].Length > 0) sb.Append('\t').Append(p[2]);
                    sb.Append('\n');
                }
                else
                {
                    sb.Append(lines[i]).Append('\n');
                }
            }
            File.WriteAllText(Path.Combine(outDir, name), sb.ToString(), Utf8NoBom);
            written.Add(name);
        }

        // 一覧に無かった項目（手書きのルールの部品、UI の文言など）はハッシュ値のまま残す
        int left = 0;
        foreach (var g in entries.Where(e => !e.Used).GroupBy(e => e.File, StringComparer.OrdinalIgnoreCase))
        {
            var sb = new StringBuilder();
            sb.Append('\n').Append("# ===== 配布データにあって英語の一覧に無かった項目（原文が分からないためハッシュ値のまま） =====").Append('\n');
            foreach (var e in g)
            {
                sb.Append(e.RawKey).Append('\t').Append(e.Value).Append('\n');
                left++;
            }
            string outPath = Path.Combine(outDir, g.Key);
            if (written.Contains(g.Key)) File.AppendAllText(outPath, sb.ToString(), Utf8NoBom);
            else File.WriteAllText(outPath, sb.ToString().TrimStart('\n'), Utf8NoBom);
        }
        Console.WriteLine($"訳を戻した行 {filled}（訳が空の既知の行 {empty}）、ハッシュ値のまま残した行 {left}");
        return 0;
    }
}
