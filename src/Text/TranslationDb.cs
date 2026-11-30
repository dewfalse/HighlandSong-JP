using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace HighlandSongJP.Text
{
    /// <summary>
    /// 翻訳辞書。ゲームが組み立てた「英語の 1 文」をキーに日本語訳を返す。
    ///
    /// ファイル形式（UTF-8, *.txt, タブ区切り）:
    ///   英語&lt;TAB&gt;日本語[&lt;TAB&gt;# メモ]
    ///   h:ハッシュ値&lt;TAB&gt;日本語        （配布用。英語の代わりに HashKey() の 16 桁の 16 進数）
    ///   r:正規表現&lt;TAB&gt;訳（{1} = キャプチャそのまま, {t1} = キャプチャを辞書で訳したもの）
    ///   name:話者ID&lt;TAB&gt;表示名
    /// 行頭が # または // の行はコメント。訳が空の行は未訳として無視する。
    /// \n \t \\ はエスケープとして解釈する。
    ///
    /// 完全一致の訳は、英語のキーを正規化してから 64 ビットのハッシュ値（HashKey）で引く。
    /// 英語のまま書いた行も h: で書いた行も同じ表に入るので、作業用（英語）と配布用（ハッシュ）のどちらのファイルでも動く。
    /// </summary>
    public class TranslationDb
    {
        readonly Dictionary<ulong, string> _exact = new Dictionary<ulong, string>();
        readonly List<KeyValuePair<Regex, string>> _regexes = new List<KeyValuePair<Regex, string>>();
        readonly Dictionary<string, string> _names = new Dictionary<string, string>(StringComparer.Ordinal);
        readonly HashSet<ulong> _knownKeys = new HashSet<ulong>();

        public int ExactCount => _exact.Count;
        public int RegexCount => _regexes.Count;
        public int NameCount => _names.Count;
        public List<string> LoadErrors { get; } = new List<string>();

        /// <summary>訳の有無に関わらず、ファイルに載っているキー（未訳ログの重複防止に使う）。</summary>
        public bool IsKnownKey(string normalizedKey) => _knownKeys.Contains(HashKey(normalizedKey));

        public const string HashPrefix = "h:";

        /// <summary>
        /// 正規化済みのキーのハッシュ値（UTF-8 のバイト列に対する FNV-1a 64 ビット）。
        /// 配布用の翻訳ファイルは、英語の原文の代わりにこの値を h: に続けて 16 桁の 16 進数で書く。
        /// </summary>
        public static ulong HashKey(string normalizedKey)
        {
            const ulong prime = 1099511628211UL;
            ulong h = 14695981039346656037UL;
            string s = normalizedKey ?? string.Empty;
            for (int i = 0; i < s.Length; i++)
            {
                int cp = s[i];
                if (char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]))
                {
                    cp = char.ConvertToUtf32(s[i], s[i + 1]);
                    i++;
                }
                else if (char.IsSurrogate(s[i]))
                {
                    cp = 0xFFFD; // 対になっていないサロゲートは Encoding.UTF8 と同じく U+FFFD として扱う
                }

                if (cp < 0x80)
                {
                    h = (h ^ (uint)cp) * prime;
                }
                else if (cp < 0x800)
                {
                    h = (h ^ (uint)(0xC0 | (cp >> 6))) * prime;
                    h = (h ^ (uint)(0x80 | (cp & 0x3F))) * prime;
                }
                else if (cp < 0x10000)
                {
                    h = (h ^ (uint)(0xE0 | (cp >> 12))) * prime;
                    h = (h ^ (uint)(0x80 | ((cp >> 6) & 0x3F))) * prime;
                    h = (h ^ (uint)(0x80 | (cp & 0x3F))) * prime;
                }
                else
                {
                    h = (h ^ (uint)(0xF0 | (cp >> 18))) * prime;
                    h = (h ^ (uint)(0x80 | ((cp >> 12) & 0x3F))) * prime;
                    h = (h ^ (uint)(0x80 | ((cp >> 6) & 0x3F))) * prime;
                    h = (h ^ (uint)(0x80 | (cp & 0x3F))) * prime;
                }
            }
            return h;
        }

        /// <summary>配布用ファイルに書くキー（"h:" + 16 桁の 16 進数）。</summary>
        public static string FormatHashKey(ulong hash) => HashPrefix + hash.ToString("x16");

        /// <summary>"h:0123456789abcdef" の形なら、そのハッシュ値を返す。</summary>
        public static bool TryParseHashKey(string key, out ulong hash)
        {
            hash = 0;
            if (key == null || key.Length != HashPrefix.Length + 16 || !key.StartsWith(HashPrefix, StringComparison.Ordinal)) return false;
            return ulong.TryParse(key.Substring(HashPrefix.Length), System.Globalization.NumberStyles.AllowHexSpecifier,
                System.Globalization.CultureInfo.InvariantCulture, out hash);
        }

        bool TryExact(string normalizedKey, out string value) => _exact.TryGetValue(HashKey(normalizedKey), out value);

        static readonly Regex WhitespaceRun = new Regex("[ \\t\\u00A0]+", RegexOptions.Compiled);

        /// <summary>照合用にキーを正規化する（空白の揺れを吸収）。</summary>
        public static string Normalize(string s)
        {
            if (s == null) return string.Empty;
            s = s.Replace("\r\n", "\n").Replace('\r', '\n');
            s = WhitespaceRun.Replace(s, " ");
            if (s.IndexOf('\n') >= 0)
            {
                var lines = s.Split('\n');
                for (int i = 0; i < lines.Length; i++) lines[i] = lines[i].Trim();
                s = string.Join("\n", lines);
            }
            return s.Trim();
        }

        public static string Unescape(string s)
        {
            if (s.IndexOf('\\') < 0) return s;
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '\\' && i + 1 < s.Length)
                {
                    char n = s[i + 1];
                    if (n == 'n') { sb.Append('\n'); i++; continue; }
                    if (n == 't') { sb.Append('\t'); i++; continue; }
                    if (n == '\\') { sb.Append('\\'); i++; continue; }
                }
                sb.Append(c);
            }
            return sb.ToString();
        }

        static readonly Regex InlineInstruction = new Regex(@"[ \t]*\r?\n>>> [A-Z][A-Z _]*:[ \t]*[A-Za-z0-9_\-]*", RegexOptions.Compiled);

        /// <summary>
        /// ink の関数の出力に、途中で実行された命令行（"\n>>> ACHIEVEMENT: A_xxx"）が混ざることがあるので取り除く。
        /// 例: "Wallace beat back the English at the Bald Edge\n>>> ACHIEVEMENT: A_CorrectlyNamed5Peaks, then escaped into the caves."
        /// </summary>
        public static string StripInlineInstructions(string s)
        {
            if (string.IsNullOrEmpty(s) || s.IndexOf("\n>>> ", StringComparison.Ordinal) < 0) return s;
            return InlineInstruction.Replace(s, "");
        }

        public static string Escape(string s) => s.Replace("\\", "\\\\").Replace("\t", "\\t").Replace("\n", "\\n");

        public void Clear()
        {
            _exact.Clear();
            _regexes.Clear();
            _names.Clear();
            _knownKeys.Clear();
            LoadErrors.Clear();
        }

        public void LoadDirectory(string dir)
        {
            if (!Directory.Exists(dir)) return;
            var files = Directory.GetFiles(dir, "*.txt", SearchOption.AllDirectories);
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            foreach (var f in files) LoadFile(f);
        }

        public void LoadFile(string path)
        {
            string[] lines;
            try { lines = File.ReadAllLines(path, Encoding.UTF8); }
            catch (Exception e) { LoadErrors.Add(path + ": " + e.Message); return; }

            for (int ln = 0; ln < lines.Length; ln++)
            {
                string line = lines[ln];
                if (line.Length == 0) continue;
                if (ln == 0 && line[0] == '\uFEFF') line = line.Substring(1);
                if (line.StartsWith("#") || line.StartsWith("//")) continue;

                var parts = line.Split('\t');
                string key = Unescape(parts[0]);
                string value = parts.Length > 1 ? Unescape(parts[1]) : string.Empty;
                if (key.Trim().Length == 0) continue;

                if (key.StartsWith("r:"))
                {
                    if (value.Length == 0) continue;
                    try
                    {
                        _regexes.Add(new KeyValuePair<Regex, string>(
                            new Regex(key.Substring(2), RegexOptions.CultureInvariant | RegexOptions.Singleline), value));
                    }
                    catch (ArgumentException e)
                    {
                        LoadErrors.Add($"{Path.GetFileName(path)}:{ln + 1}: 正規表現エラー: {e.Message}");
                    }
                    continue;
                }
                if (key.StartsWith("name:"))
                {
                    if (value.Length > 0) _names[key.Substring(5).Trim()] = value;
                    continue;
                }

                ulong hk;
                if (!TryParseHashKey(key.Trim(), out hk))
                {
                    string nk = Normalize(key);
                    if (nk.Length == 0) continue;
                    hk = HashKey(nk);
                }
                _knownKeys.Add(hk);
                if (value.Trim().Length == 0) continue;
                _exact[hk] = value;
            }
        }

        public bool TryGetName(string speakerId, out string name) => _names.TryGetValue(speakerId, out name);

        /// <summary>完全一致のキーだけを引く（正規表現や冠詞の扱いなし）。</summary>
        public bool TryGetExact(string key, out string value) => TryExact(Normalize(key), out value);

        /// <summary>英語の文を訳す。見つからなければ false。</summary>
        public bool TryTranslate(string text, out string translated, Action<string> onSubPartMissing = null)
        {
            return TryTranslateInternal(Normalize(text), out translated, onSubPartMissing, 0);
        }

        static readonly Regex LeadingArticle = new Regex("^(?:a|an|the|my|your|some)\\s+", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        bool TryTranslateInternal(string key, out string translated, Action<string> onMissing, int depth, bool isPart = false)
        {
            translated = null;
            if (key.Length == 0 || depth > 4) return false;

            if (TryExact(key, out translated)) return true;

            // {tN} の部品（持ち物名など）は、先頭の冠詞（a / the / my など）を外した形でも探す。
            // 日本語では冠詞を訳し分けないことが多いので、名前の訳 1 つで "a ..." "the ..." "my ..." をまかなえる
            if (isPart)
            {
                var am = LeadingArticle.Match(key);
                if (am.Success && am.Length < key.Length && TryExact(key.Substring(am.Length), out translated)) return true;
            }

            // 引用符で囲まれた台詞の選択肢: 中身を訳して「」で囲む
            if (key.Length >= 2 &&
                ((key[0] == '"' && key[key.Length - 1] == '"') || (key[0] == '“' && key[key.Length - 1] == '”')))
            {
                string inner = Normalize(key.Substring(1, key.Length - 2));
                if (TryTranslateInternal(inner, out var innerJa, onMissing, depth + 1))
                {
                    translated = "「" + innerJa + "」";
                    return true;
                }
            }

            foreach (var kv in _regexes)
            {
                var m = kv.Key.Match(key);
                if (!m.Success) continue;
                string expanded = ExpandTemplate(kv.Value, m, onMissing, depth);
                if (expanded == null) continue; // 部品が未訳 → 次のルールへ
                translated = expanded;
                return true;
            }

            // 末尾の句読点だけが違う 1 行（"Achadh Òrail..." "a Roman coin." "It's dark..." など）:
            // 句読点を外した形を部品として訳し（冠詞も外せる）、日本語の句読点を付け直す。
            // 部品の中で使うと「〜。を見つけた」のようになるので、1 行まるごとのときだけ行う
            if (!isPart)
            {
                var pm = TrailingPunct.Match(key);
                if (pm.Success && pm.Groups[1].Length > 0 &&
                    TryTranslateInternal(Normalize(pm.Groups[1].Value), out var stemJa, onMissing, depth + 1, isPart: true))
                {
                    translated = StripJapaneseEnd(stemJa) + JapanesePunct(pm.Groups[2].Value);
                    return true;
                }

                // 1 行まるごとの持ち物名（日誌の「持ち物」ページは "a stout stick" "my torch" を 1 行として訳しに来る）。
                // 冠詞を外した名前が辞書にそのまま載っているときだけ使う
                var am = LeadingArticle.Match(key);
                if (am.Success && am.Length < key.Length && TryExact(key.Substring(am.Length), out translated)) return true;
            }
            translated = null;
            return false;
        }

        static readonly Regex TrailingPunct = new Regex("^(.*?)\\s*(\\.\\.\\.|…|\\?!|!\\?|[.?!])$", RegexOptions.Compiled | RegexOptions.Singleline);

        static string JapanesePunct(string p)
        {
            switch (p)
            {
                case "...": case "…": return "……";
                case "?": return "？";
                case "!": return "！";
                case "?!": case "!?": return "！？";
                default: return "。";
            }
        }

        /// <summary>訳の末尾の句読点（。！？…）を外す。</summary>
        static string StripJapaneseEnd(string s)
        {
            int end = s.Length;
            while (end > 0 && "。．.！!？?…".IndexOf(s[end - 1]) >= 0) end--;
            return s.Substring(0, end);
        }

        static readonly Regex TemplateRef = new Regex("\\{(t?)(\\d+)\\}", RegexOptions.Compiled);

        /// <summary>
        /// 訳のテンプレートを展開する。{tN} の部分が辞書で訳せなければ null（＝このルールは不一致）。
        /// これにより「{t1}？」のような穴の多いルールでも、辞書に載っている部品のときだけ一致する。
        /// </summary>
        string ExpandTemplate(string template, Match m, Action<string> onMissing, int depth)
        {
            bool failed = false;
            string missing = null;
            string result = TemplateRef.Replace(template, r =>
            {
                int idx = int.Parse(r.Groups[2].Value);
                if (idx >= m.Groups.Count) return r.Value;
                string cap = m.Groups[idx].Value;
                if (r.Groups[1].Value.Length == 0) return cap;
                string nk = Normalize(cap);
                if (nk.Length == 0) return cap;
                if (TryTranslateInternal(nk, out var sub, onMissing, depth + 1, isPart: true)) return sub;
                failed = true;
                missing = missing ?? nk;
                return cap;
            });
            if (!failed) return result;
            _lastMissingPart = missing;
            return null;
        }

        string _lastMissingPart;

        /// <summary>直前の照合で、正規表現ルールには一致したが {tN} が訳せなかった部分（未訳ログ用）。</summary>
        public string TakeLastMissingPart()
        {
            string s = _lastMissingPart;
            _lastMissingPart = null;
            return s;
        }
    }
}
