using System;
using System.Collections.Generic;

namespace HighlandSongJP.Text
{
    /// <summary>
    /// ゲームの LineBreaker（行の長さを均等に揃える改行）を、語ごとに異なる隙間幅を扱えるように移植したもの。
    /// 日本語の文節同士は隙間 0、英単語同士はスペース幅、という混在に対応する。
    /// </summary>
    public static class JpLineBreaker
    {
        public struct Line
        {
            public int First;
            public int Last;
            public float Width;
        }

        /// <param name="widths">各語の幅</param>
        /// <param name="gapAfter">語 i と語 i+1 の間の隙間（要素数 = 語数 - 1）</param>
        public static List<Line> ChooseLineBreaks(IList<float> widths, IList<float> gapAfter, float maxWidth, out float maxLineWidth)
        {
            int n = widths.Count;
            var available = new List<KeyValuePair<int, float>>(n); // (beforeWordIdx, posInSingleLine)
            float total = 0f;
            for (int i = 0; i < n; i++)
            {
                total += widths[i];
                if (i < n - 1)
                {
                    available.Add(new KeyValuePair<int, float>(i + 1, total));
                    total += gapAfter[i];
                }
            }

            int numLines = Math.Max(1, (int)Math.Ceiling(total / maxWidth));
            int numBreaks = numLines - 1;

            // 元実装と同じく、中央の改行から順に決める
            var order = new List<int>();
            if (numBreaks > 0)
            {
                var stack = new Stack<KeyValuePair<int, int>>();
                stack.Push(new KeyValuePair<int, int>(0, numBreaks - 1));
                while (stack.Count > 0)
                {
                    var mm = stack.Pop();
                    int lo = mm.Key, hi = mm.Value;
                    if (lo == hi) { order.Add(lo); continue; }
                    if (lo + 1 == hi) { order.Add(lo); order.Add(hi); continue; }
                    int mid = (lo + hi) / 2;
                    order.Add(mid);
                    if (lo <= mid - 1) stack.Push(new KeyValuePair<int, int>(lo, mid - 1));
                    if (mid + 1 <= hi) stack.Push(new KeyValuePair<int, int>(mid + 1, hi));
                }
            }

            var lines = new List<Line> { new Line { First = 0 } };
            foreach (int b in order)
            {
                if (available.Count == 0) break;
                float target = (b + 1f) / numLines * total;
                int index;
                int last = available.Count - 1;
                if (target < available[0].Value) index = 0;
                else if (target > available[last].Value) index = last;
                else
                {
                    int lo = 0, hi = last;
                    while (lo < hi)
                    {
                        int mid = (lo + hi) / 2 + 1;
                        if (target < available[mid].Value) hi = mid - 1;
                        else lo = mid;
                    }
                    index = lo;
                    // 日本語では語の幅がばらつくので、目標により近い方の候補を選ぶ
                    if (index < last && Math.Abs(available[index + 1].Value - target) < Math.Abs(target - available[index].Value))
                    {
                        index++;
                    }
                }
                var space = available[index];
                available.RemoveAt(index);
                lines.Add(new Line { First = space.Key });
            }

            lines.Sort((a, b) => a.First - b.First);
            maxLineWidth = 0f;
            for (int i = 0; i < lines.Count; i++)
            {
                var line = lines[i];
                line.Last = i == lines.Count - 1 ? n - 1 : lines[i + 1].First - 1;
                line.Width = 0f;
                for (int k = line.First; k <= line.Last; k++)
                {
                    line.Width += widths[k];
                    if (k < line.Last) line.Width += gapAfter[k];
                }
                if (line.Width > maxLineWidth) maxLineWidth = line.Width;
                lines[i] = line;
            }
            return lines;
        }

        /// <summary>
        /// 行の長さのばらつき（目標幅からの差の二乗和）が最小になる改行位置を動的計画法で選ぶ。
        /// 行数はゲームと同じく ceil(全体幅 / 最大幅) から始め、最大幅を超える行が出るなら 1 行ずつ増やす。
        /// 日本語のように語（文節）の幅がばらつく場合に、元のアルゴリズムより偏りが少ない。
        /// </summary>
        public static List<Line> ChooseLineBreaksBalanced(IList<float> widths, IList<float> gapAfter, float maxWidth, out float maxLineWidth)
        {
            int n = widths.Count;
            if (n == 0)
            {
                maxLineWidth = 0f;
                return new List<Line> { new Line { First = 0, Last = -1, Width = 0f } };
            }
            // prefix[i] = 語 0..i-1 の幅と、その間の隙間の合計（語 i-1 の直後の隙間は含まない）
            var prefix = new float[n + 1];
            for (int i = 0; i < n; i++)
            {
                prefix[i + 1] = prefix[i] + widths[i] + (i > 0 ? gapAfter[i - 1] : 0f);
            }
            float LineWidth(int first, int last) => prefix[last + 1] - prefix[first] - (first > 0 ? gapAfter[first - 1] : 0f);

            float total = prefix[n];
            int lines = Math.Max(1, (int)Math.Ceiling(total / maxWidth));
            List<Line> best = null;
            for (; lines <= n; lines++)
            {
                float target = total / lines;
                var cost = new double[lines + 1, n + 1];
                var from = new int[lines + 1, n + 1];
                for (int l = 0; l <= lines; l++)
                    for (int i = 0; i <= n; i++) cost[l, i] = double.MaxValue;
                cost[0, 0] = 0;
                for (int l = 1; l <= lines; l++)
                {
                    for (int i = l; i <= n - (lines - l); i++) // 語 0..i-1 を l 行に
                    {
                        for (int j = l - 1; j < i; j++) // 最後の行は語 j..i-1
                        {
                            if (cost[l - 1, j] == double.MaxValue) continue;
                            float w = LineWidth(j, i - 1);
                            double d = w - target;
                            double c = cost[l - 1, j] + d * d;
                            if (w > maxWidth) c += (w - maxWidth) * (w - maxWidth) * 100.0;
                            if (c < cost[l, i]) { cost[l, i] = c; from[l, i] = j; }
                        }
                    }
                }
                var result = new List<Line>();
                int end = n;
                for (int l = lines; l >= 1; l--)
                {
                    int start = from[l, end];
                    result.Insert(0, new Line { First = start, Last = end - 1, Width = LineWidth(start, end - 1) });
                    end = start;
                }
                best = result;
                // 最大幅を超える行が、1 語だけの行以外に無ければ確定
                bool overflow = false;
                foreach (var ln in result)
                {
                    if (ln.Width > maxWidth * 1.02f && ln.Last > ln.First) { overflow = true; break; }
                }
                if (!overflow) break;
            }
            maxLineWidth = 0f;
            foreach (var ln in best) maxLineWidth = Math.Max(maxLineWidth, ln.Width);
            return best;
        }

        /// <param name="align">0 = 左, 1 = 中央, 2 = 右（UnityEngine.TextAlignment と同じ値）</param>
        /// <returns>全体の (幅, 高さ)</returns>
        public static KeyValuePair<float, float> PositionWords(List<Line> lines, IList<float> widths, IList<float> gapAfter,
            float lineHeight, float maxLineWidth, List<KeyValuePair<float, float>> positionsOut, int align)
        {
            float y = 0f;
            foreach (var line in lines)
            {
                float x = 0f;
                if (align == 1) x = maxLineWidth / 2f - line.Width / 2f;
                else if (align == 2) x = maxLineWidth - line.Width;
                for (int k = line.First; k <= line.Last; k++)
                {
                    positionsOut.Add(new KeyValuePair<float, float>(x, y));
                    x += widths[k];
                    if (k < gapAfter.Count) x += gapAfter[k];
                }
                y += lineHeight;
            }
            return new KeyValuePair<float, float>(maxLineWidth, y);
        }
    }
}
