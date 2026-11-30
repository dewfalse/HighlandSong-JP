using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Ink.Runtime;

// 使い方: dotnet run --project tools/InkSampler -- <core.json> <出力.tsv> [実行回数] [乱数の種]
// 出力: L<TAB>行  /  C<TAB>選択肢の文  /  K<TAB>ノット名（その実行の起点）
static class Program
{
    static int Main(string[] args)
    {
        if (args.Length < 2)
        {
            Console.WriteLine("usage: InkSampler <core.json> <out.tsv> [runs] [seed]");
            return 1;
        }
        string json = File.ReadAllText(args[0], Encoding.UTF8);
        int runs = args.Length > 2 ? int.Parse(args[2]) : 3000;
        var rnd = new Random(args.Length > 3 ? int.Parse(args[3]) : 1);

        int errors = 0;
        var externals = Regex.Matches(json, "\"x\\(\\)\":\\s*\"([^\"]+)\"").Cast<Match>().Select(m => m.Groups[1].Value).Distinct().ToList();
        Story story = null;

        Story NewStory()
        {
            var st = new Story(json);
            st.allowExternalFunctionFallbacks = true;
            st.onError += (msg, type) => { if (type == Ink.ErrorType.Error) errors++; };
            // ゲームが C# 側で用意する外部関数は、適当な値を返す仮の実装でつなぐ
            foreach (string name in externals)
            {
                try { st.BindExternalFunctionGeneral(name, a => FakeExternal(name, a, rnd, st), true); }
                catch { /* 二重登録など */ }
            }
            return st;
        }

        story = NewStory();
        var knots = story.mainContentContainer.namedContent.Keys
            .Where(k => k != "global decl").ToList();

        int lines = 0, choices = 0, failedRuns = 0, timeouts = 0, rebuilt = 0;
        bool broken = false;
        using var w = new StreamWriter(args[1], false, new UTF8Encoding(false));
        for (int r = 0; r < runs; r++)
        {
            string knot = knots[rnd.Next(knots.Count)];
            if (broken)
            {
                // 例外や時間切れで途中の状態のまま残ったストーリーは作り直す
                story = NewStory();
                broken = false;
                rebuilt++;
            }
            try
            {
                story.ResetState();
                story.state.storySeed = rnd.Next(1, 100000);
                RandomizeVariables(story, rnd);
                story.ChoosePathString(knot);
                w.WriteLine("K\t" + knot);
                for (int step = 0; step < 60; step++)
                {
                    int guard = 0;
                    bool stuck = false;
                    while (story.canContinue && guard++ < 200)
                    {
                        // 出力の無いまま回り続ける分岐があるので、1 行あたりの処理時間に上限を設ける
                        story.ContinueAsync(200);
                        if (!story.asyncContinueComplete)
                        {
                            stuck = true;
                            break;
                        }
                        string t = story.currentText;
                        if (!string.IsNullOrWhiteSpace(t))
                        {
                            w.WriteLine("L\t" + Esc(t.Trim()));
                            lines++;
                        }
                    }
                    if (stuck)
                    {
                        timeouts++;
                        broken = true;
                        break;
                    }
                    var cs = story.currentChoices;
                    if (cs.Count == 0) break;
                    foreach (var c in cs)
                    {
                        w.WriteLine("C\t" + Esc(c.text));
                        choices++;
                    }
                    story.ChooseChoiceIndex(rnd.Next(cs.Count));
                }
            }
            catch (Exception ex)
            {
                failedRuns++;
                broken = true;
                if (failedRuns <= 3) Console.WriteLine("例外: " + ex.GetType().Name + ": " + ex.Message.Split('\n')[0]);
            }
        }
        Console.WriteLine($"実行 {runs} 回（途中で止まった {failedRuns} 回, 時間切れ {timeouts} 回, 作り直し {rebuilt} 回, ink のエラー {errors} 件）: 行 {lines}, 選択肢 {choices}");
        return 0;
    }

    static string Esc(string s) => s.Replace("\\", "\\\\").Replace("\t", "\\t").Replace("\n", "\\n");

    static object FakeExternal(string name, object[] args, Random rnd, Story story)
    {
        // 真偽値を返すものが多いので、半々で true/false。リストを要求するものには空のリスト
        if (name.StartsWith("GET_") || name.Contains("LIST") || name.StartsWith("NEAREST") || name.StartsWith("_get"))
        {
            return new InkList();
        }
        if (name == "dayNumber" || name == "playthroughIdx" || name == "tunnelDepth" || name == "PEAK_LEVEL") return rnd.Next(0, 5);
        if (name == "getPathDuration") return (float)rnd.Next(1, 6);
        return rnd.Next(2) == 0;
    }

    /// <summary>真偽値・数値のグローバル変数を少しだけ揺らして、通る分岐を増やす。</summary>
    static void RandomizeVariables(Story story, Random rnd)
    {
        foreach (var name in story.variablesState.ToList())
        {
            object v = story.variablesState[name];
            if (v is bool) story.variablesState[name] = rnd.Next(3) == 0;
            else if (v is int i && rnd.Next(4) == 0) story.variablesState[name] = i + rnd.Next(0, 3);
        }
    }
}
