using System;
using System.Collections.Generic;
using System.Text;

namespace HighlandSongJP.Text
{
    /// <summary>
    /// Unity に依存しない日本語テキスト処理（文字種判定・文節分割・タグ均衡化）。
    /// 文節の区切りにはゼロ幅スペース (U+200B) を使う。
    /// TextMeshPro は U+200B を幅ゼロの改行候補として扱うため、
    /// 通常の TMP 表示でも文節単位で自然に折り返される。
    /// </summary>
    public static class JapaneseText
    {
        public const char ZWSP = '​';

        // 行頭に来てはいけない文字（行頭禁則）
        const string NoStartChars =
            "、。，．,.！？!?）)」』】〕〉》］]｝}”’…‥・：:；;ー～〜々ゝゞヽヾ" +
            "ぁぃぅぇぉっゃゅょゎゕゖァィゥェォッャュョヮヵヶㇰㇱㇲㇳㇴㇵㇶㇷㇸㇹㇺㇻㇼㇽㇾㇿ";

        // この文字の後ろで区切ってよい（区切りたい）閉じ記号・句読点
        const string CloseChars = "、。，．！？!?）)」』】〕〉》］]｝}”’…‥";

        // この文字の後ろでは区切らない開き括弧（行末禁則）
        const string OpenChars = "「『（(【〔〈《［[｛{“‘";

        // 長すぎる文節を分割するときに優先して切る位置（この文字の直後）
        const string ParticleChars = "はがをにでもへとやのかねよ";

        // 複合動詞などの送り仮名（この文字が漢字に挟まれていたら区切らない）
        const string CompoundOkurigana = "りきちしいみびぎえけせねべめれじ";

        public static bool IsHiragana(char c) => c >= 'ぁ' && c <= 'ゟ';

        public static bool IsKatakana(char c) =>
            (c >= '゠' && c <= 'ヿ') || (c >= 'ㇰ' && c <= 'ㇿ') || (c >= 'ｦ' && c <= 'ﾟ');

        public static bool IsKanji(char c) =>
            (c >= '一' && c <= '鿿') || (c >= '㐀' && c <= '䶿') || (c >= '豈' && c <= '﫿') ||
            c == '々' || c == '〆' || c == '〇';

        public static bool IsKana(char c) => IsHiragana(c) || IsKatakana(c);

        /// <summary>全角記号・全角英数を含む CJK 系の文字か。</summary>
        public static bool IsCjkChar(char c) =>
            IsKana(c) || IsKanji(c) || (c >= '　' && c <= '〿') || (c >= '＀' && c <= '￯') ||
            c == '…' || c == '‥';

        static bool IsLatin(char c) => (c < 128 && char.IsLetterOrDigit(c)) || (c >= 'À' && c <= 'ɏ');

        static bool IsNoStart(char c) => NoStartChars.IndexOf(c) >= 0;
        static bool IsClose(char c) => CloseChars.IndexOf(c) >= 0;
        static bool IsOpen(char c) => OpenChars.IndexOf(c) >= 0;

        /// <summary>かな・漢字を含むか（＝日本語に訳された文か）。</summary>
        public static bool ContainsJapanese(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            foreach (char c in s)
            {
                if (IsKana(c) || IsKanji(c)) return true;
            }
            return false;
        }

        /// <summary>ゲームの書式記号（_ で斜体, § で色）。区切り判定では透明な扱いにする。</summary>
        static bool IsMarker(char c) => c == '_' || c == '§';

        /// <summary>
        /// 表示上の文字（タグ・書式記号を除く）の位置一覧を返す。
        /// </summary>
        static List<int> VisibleIndices(string s)
        {
            var list = new List<int>(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '<')
                {
                    int end = s.IndexOf('>', i + 1);
                    if (end > i && LooksLikeTag(s, i, end))
                    {
                        i = end;
                        continue;
                    }
                }
                if (IsMarker(c)) continue;
                list.Add(i);
            }
            return list;
        }

        static bool LooksLikeTag(string s, int start, int end)
        {
            if (end - start < 2) return false;
            char c = s[start + 1];
            return c == '/' || char.IsLetter(c) || c == '#';
        }

        static bool CanBreak(char a, char b)
        {
            if (a == ' ' || b == ' ' || a == ZWSP || b == ZWSP || a == '\n' || b == '\n') return false;
            if (IsNoStart(b)) return false;
            if (IsOpen(a)) return false;
            if (IsLatin(a) && IsLatin(b)) return false;
            return true;
        }

        static bool ShouldBreak(char a, char b)
        {
            if (!CanBreak(a, b)) return false;
            if (IsClose(a)) return true;
            if (IsOpen(b)) return true;
            if (a == 'を') return true; // 「を」はほぼ必ず助詞
            if (IsHiragana(a) && (IsKanji(b) || IsKatakana(b) || IsLatin(b))) return true;
            if ((IsKanji(a) || IsKana(a)) && IsLatin(b)) return true;
            if (IsLatin(a) && (IsKanji(b) || IsKatakana(b))) return true;
            return false;
        }

        /// <summary>ASCII スペースが CJK 文字に挟まれている（＝訳者が手動で文節を区切った）か。</summary>
        public static bool HasManualSeparators(string s)
        {
            for (int i = 1; i < s.Length - 1; i++)
            {
                if (s[i] == ' ' && IsCjkNeighbour(s, i, -1) && IsCjkNeighbour(s, i, +1)) return true;
            }
            return false;
        }

        static bool IsCjkNeighbour(string s, int i, int dir)
        {
            // タグや書式記号を飛ばして隣の表示文字を調べる
            int j = i + dir;
            while (j >= 0 && j < s.Length)
            {
                char c = s[j];
                if (IsMarker(c)) { j += dir; continue; }
                if (dir > 0 && c == '<')
                {
                    int end = s.IndexOf('>', j);
                    if (end > j && LooksLikeTag(s, j, end)) { j = end + 1; continue; }
                }
                if (dir < 0 && c == '>')
                {
                    int start = s.LastIndexOf('<', j);
                    if (start >= 0 && LooksLikeTag(s, start, j)) { j = start - 1; continue; }
                }
                return IsCjkChar(c);
            }
            return false;
        }

        /// <summary>CJK に挟まれた ASCII スペースを U+200B に変換する。</summary>
        public static string ConvertManualSeparators(string s)
        {
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == ' ' && i > 0 && i < s.Length - 1 && IsCjkNeighbour(s, i, -1) && IsCjkNeighbour(s, i, +1))
                {
                    // 連続スペースは 1 つの区切りにまとめる
                    if (sb.Length > 0 && sb[sb.Length - 1] == ZWSP) continue;
                    sb.Append(ZWSP);
                }
                else
                {
                    sb.Append(s[i]);
                }
            }
            return sb.ToString();
        }

        /// <summary>
        /// 日本語文に文節区切り (U+200B) を入れる。既に区切りがある場合はそのまま返す。
        /// 訳文中の「CJK に挟まれた半角スペース」は手動区切りとして扱い、自動分割はしない。
        /// </summary>
        public static string Segment(string s, int maxChunkChars)
        {
            if (string.IsNullOrEmpty(s) || s.IndexOf(ZWSP) >= 0) return s;
            if (!ContainsJapanese(s)) return s;
            if (HasManualSeparators(s)) return ConvertManualSeparators(s);

            var vis = VisibleIndices(s);
            if (vis.Count < 2) return s;

            // 区切り位置（この表示文字の直後に入れる）の集合
            var breakAfter = new bool[vis.Count];
            for (int k = 0; k < vis.Count - 1; k++)
            {
                char a = s[vis[k]], b = s[vis[k + 1]];
                breakAfter[k] = ShouldBreak(a, b);
                // 漢字＋送り仮名 1 文字＋漢字（折り返す・取り出す・高い山 など）は 1 つの文節として扱う
                if (breakAfter[k] && k > 0 && IsKanji(s[vis[k - 1]]) && IsKanji(b) && CompoundOkurigana.IndexOf(a) >= 0)
                {
                    breakAfter[k] = false;
                }
            }

            if (maxChunkChars > 0) SplitLongChunks(s, vis, breakAfter, maxChunkChars);

            var sb = new StringBuilder(s.Length + 16);
            int visPos = 0;
            for (int i = 0; i < s.Length; i++)
            {
                sb.Append(s[i]);
                if (visPos < vis.Count && vis[visPos] == i)
                {
                    if (visPos < vis.Count - 1 && breakAfter[visPos])
                    {
                        // 直後の閉じタグ（</i> など）は前の文節に含めてから区切る
                        while (i + 1 < s.Length && s[i + 1] == '<' && i + 2 < s.Length && s[i + 2] == '/')
                        {
                            int end = s.IndexOf('>', i + 1);
                            if (end < 0) break;
                            sb.Append(s, i + 1, end - i);
                            i = end;
                        }
                        sb.Append(ZWSP);
                    }
                    visPos++;
                }
            }
            return sb.ToString();
        }

        static void SplitLongChunks(string s, List<int> vis, bool[] breakAfter, int maxLen)
        {
            int chunkStart = 0;
            for (int k = 0; k < vis.Count; k++)
            {
                char c = s[vis[k]];
                bool chunkEnds = k == vis.Count - 1 || breakAfter[k] || c == ' ' || c == '\n' || s[vis[k + 1]] == ' ' || s[vis[k + 1]] == '\n';
                if (!chunkEnds) continue;
                SplitRange(s, vis, breakAfter, chunkStart, k, maxLen);
                chunkStart = k + 1;
            }
        }

        /// <summary>vis[first..last] の文節が長すぎれば、良さそうな位置で 2 つに割って再帰する。</summary>
        static void SplitRange(string s, List<int> vis, bool[] breakAfter, int first, int last, int maxLen)
        {
            int len = last - first + 1;
            if (len <= maxLen) return;

            float target = first + len / 2f - 1f;
            int best = -1;
            float bestScore = float.MaxValue;
            // 前後とも 2 文字以上残る位置だけを候補にする
            for (int k = first + 1; k <= last - 2; k++)
            {
                char a = s[vis[k]], b = s[vis[k + 1]];
                if (!CanBreak(a, b)) continue;
                float score = Math.Abs(k - target);
                if (ParticleChars.IndexOf(a) >= 0 && IsHiragana(a)) score -= 3.5f;     // 助詞らしき文字の直後
                if (IsKatakana(a) && IsHiragana(b) && a != 'ー') score -= 2f;         // カタカナ語の直後
                if (IsKanji(a) && IsKanji(b)) score += 2f;                           // 熟語の途中
                if (IsKatakana(a) && IsKatakana(b)) score += 3f;                     // カタカナ語の途中
                if (score < bestScore) { bestScore = score; best = k; }
            }
            if (best < 0) return;
            breakAfter[best] = true;
            SplitRange(s, vis, breakAfter, first, best, maxLen);
            SplitRange(s, vis, breakAfter, best + 1, last, maxLen);
        }

        /// <summary>表示上の文字数（タグ・書式記号・区切りを除く）。</summary>
        public static int VisibleLength(string s)
        {
            int n = 0;
            foreach (int i in VisibleIndices(s))
            {
                if (s[i] != ZWSP && s[i] != ' ') n++;
            }
            return n;
        }

        /// <summary>最初の表示文字の位置（無ければ -1）。</summary>
        public static int FirstVisibleIndex(string s)
        {
            var v = VisibleIndices(s);
            foreach (int i in v)
            {
                if (s[i] != ZWSP && s[i] != ' ') return i;
            }
            return -1;
        }

        /// <summary>最後の表示文字の位置（無ければ -1）。</summary>
        public static int LastVisibleIndex(string s)
        {
            var v = VisibleIndices(s);
            for (int k = v.Count - 1; k >= 0; k--)
            {
                char c = s[v[k]];
                if (c != ZWSP && c != ' ') return v[k];
            }
            return -1;
        }

        public static bool IsSentencePunctuation(char c) => "、。，．！？!?.,…‥".IndexOf(c) >= 0;

        // ===== AnimatedTextView 用の分割 =====

        public enum Gap { None, Space, Zero }

        public struct Token
        {
            public string Text;
            /// <summary>この語の直前の隙間（行頭の語は None）。</summary>
            public Gap GapBefore;
        }

        static readonly HashSet<string> PairedTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "i", "b", "u", "s", "color", "size", "font", "mark", "sup", "sub", "smallcaps", "lowercase",
            "uppercase", "allcaps", "cspace", "voffset", "mspace", "nobr", "link", "style", "material",
            "alpha", "rotate", "line-height", "indent", "margin", "width", "strikethrough", "underline", "gradient"
        };

        static string TagName(string tag, out bool closing)
        {
            // tag は "<...>" 全体
            closing = tag.Length > 2 && tag[1] == '/';
            int start = closing ? 2 : 1;
            int end = start;
            while (end < tag.Length - 1 && tag[end] != '=' && tag[end] != ' ' && tag[end] != '>') end++;
            return tag.Substring(start, end - start).ToLowerInvariant();
        }

        /// <summary>
        /// 1 行を語（チャンク）に分ける。半角スペースは見える隙間、U+200B は隙間なしの区切り。
        /// 各チャンクは単独の TextMeshPro で表示されるため、リッチテキストタグをチャンク毎に閉じ直す。
        /// </summary>
        public static List<Token> Tokenize(string line)
        {
            var tokens = new List<Token>();
            var open = new List<KeyValuePair<string, string>>(); // (name, full tag)
            var cur = new StringBuilder();
            bool curHasContent = false;
            Gap pendingGap = Gap.None;

            void Flush()
            {
                if (!curHasContent && tokens.Count > 0)
                {
                    // 中身のないチャンク（タグだけ）は捨てる
                    cur.Length = 0;
                    foreach (var t in open) cur.Append(t.Value);
                    return;
                }
                for (int k = open.Count - 1; k >= 0; k--) cur.Append("</").Append(open[k].Key).Append('>');
                tokens.Add(new Token { Text = cur.ToString(), GapBefore = tokens.Count == 0 ? Gap.None : pendingGap });
                pendingGap = Gap.None;
                cur.Length = 0;
                curHasContent = false;
                foreach (var t in open) cur.Append(t.Value);
            }

            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (c == '<')
                {
                    int end = line.IndexOf('>', i + 1);
                    if (end > i && LooksLikeTag(line, i, end))
                    {
                        string tag = line.Substring(i, end - i + 1);
                        string name = TagName(tag, out bool closing);
                        if (closing)
                        {
                            for (int k = open.Count - 1; k >= 0; k--)
                            {
                                if (open[k].Key == name) { open.RemoveAt(k); break; }
                            }
                        }
                        else if (PairedTags.Contains(name))
                        {
                            open.Add(new KeyValuePair<string, string>(name, tag));
                        }
                        cur.Append(tag);
                        i = end;
                        continue;
                    }
                }
                if (c == ' ' || c == ZWSP)
                {
                    if (curHasContent) Flush();
                    Gap g = c == ' ' ? Gap.Space : Gap.Zero;
                    if (g == Gap.Space || pendingGap == Gap.None) pendingGap = g;
                    continue;
                }
                cur.Append(c);
                curHasContent = true;
            }
            if (curHasContent || tokens.Count == 0)
            {
                for (int k = open.Count - 1; k >= 0; k--) cur.Append("</").Append(open[k].Key).Append('>');
                tokens.Add(new Token { Text = cur.ToString(), GapBefore = tokens.Count == 0 ? Gap.None : pendingGap });
            }
            return tokens;
        }
    }
}
