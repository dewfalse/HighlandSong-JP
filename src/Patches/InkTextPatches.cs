using System.Text;
using HarmonyLib;
using HighlandSongJP.Text;
using UnityEngine;

namespace HighlandSongJP.Patches
{
    /// <summary>
    /// ink が組み立てた英文は、台詞・選択肢・日誌・山の名前などすべて InkStylingUtility.ProcessText を通る。
    /// ここで 1 文ごと辞書引きして日本語に置き換える。ink のロジック（英語キーワード判定など）は
    /// この手前で済んでいるので壊れない。
    /// </summary>
    [HarmonyPatch(typeof(InkStylingUtility), nameof(InkStylingUtility.ProcessText))]
    static class ProcessTextPatch
    {
        static bool Prefix(ref string text, bool terminatingPunctuation, bool stripSquareBrackets, ref string __result)
        {
            if (string.IsNullOrEmpty(text)) return true;
            // 途中に混ざった命令行（>>> ACHIEVEMENT など）は英語のまま表示する場合も取り除く
            text = TranslationDb.StripInlineInstructions(text);

            // 既に日本語（選択肢は表示時にもう一度 ProcessText を通る）
            if (JapaneseText.ContainsJapanese(text))
            {
                __result = Translator.FinishJapanese(text, terminatingPunctuation, stripSquareBrackets);
                return false;
            }

            string key = text;
            if (!Translator.TryTranslateInk(key, out string ja) && stripSquareBrackets && key.IndexOf('[') >= 0)
            {
                // [ ] 内を除いた形でも探す
                Translator.Db.TryTranslate(InkStylingUtility.StripSquareBrackets(key), out ja);
            }
            if (ja == null) return true; // 未訳: 英語のまま元の処理へ

            __result = Translator.FinishJapanese(ja, terminatingPunctuation, stripSquareBrackets);
            return false;
        }
    }

    /// <summary>
    /// 疲労・寒さ時に台詞を崩す処理（英語ではスペース区切りで "..." やどもりを挿入）の日本語版。
    /// </summary>
    [HarmonyPatch(typeof(InkStylingUtility), nameof(InkStylingUtility.ExhaustifyDialogueText))]
    static class ExhaustifyPatch
    {
        static bool Prefix(string dialogueLine, bool tired, bool veryTired, bool cold, ref string __result)
        {
            if (!JapaneseText.ContainsJapanese(dialogueLine)) return true;
            if (!tired && !cold)
            {
                __result = dialogueLine;
                return false;
            }

            var sb = new StringBuilder(dialogueLine.Length + 16);
            int countdown = Random.Range(2, 5);
            int stutters = 0;
            bool firstPauseDone = false;

            int start = 0;
            for (int i = 0; i <= dialogueLine.Length; i++)
            {
                bool atEnd = i == dialogueLine.Length;
                char c = atEnd ? '\0' : dialogueLine[i];
                if (!atEnd && c != JapaneseText.ZWSP && c != ' ') continue;

                string chunk = dialogueLine.Substring(start, i - start);
                if (JapaneseText.VisibleLength(chunk) > 0)
                {
                    // 寒さ: 語頭のかなを震わせる（さ、さむい）
                    if (cold && JapaneseText.VisibleLength(chunk) >= 2 && Random.value < 1f - stutters * 0.33f)
                    {
                        int fi = JapaneseText.FirstVisibleIndex(chunk);
                        char f = chunk[fi];
                        if (JapaneseText.IsKana(f) && "ぁぃぅぇぉっゃゅょゎァィゥェォッャュョヮーん".IndexOf(f) < 0)
                        {
                            string st = f + "、";
                            if (Random.value < 0.2f) st += f + "、";
                            chunk = chunk.Insert(fi, st);
                            stutters++;
                        }
                    }

                    countdown--;
                    int li = JapaneseText.LastVisibleIndex(chunk);
                    bool endsWithPunct = li >= 0 && JapaneseText.IsSentencePunctuation(chunk[li]);
                    bool pause = false;
                    if (tired && !firstPauseDone) { pause = true; firstPauseDone = true; }
                    else if (countdown <= 0) pause = true;
                    if (pause && !endsWithPunct && li >= 0 && !atEnd)
                    {
                        chunk = chunk.Insert(li + 1, "……");
                        countdown = Random.Range(2, 5) + (veryTired ? 0 : 2);
                    }
                }
                sb.Append(chunk);
                if (!atEnd) sb.Append(c);
                start = i + 1;
            }
            __result = sb.ToString();
            return false;
        }
    }

    /// <summary>
    /// 表示時間の見積もり。日本語は 1 文字あたりの情報量が多いので重み付けし、「。！？」も文末として数える。
    /// </summary>
    [HarmonyPatch(typeof(StoryUtils), nameof(StoryUtils.GetEstimatedTimeToRead))]
    static class ReadTimePatch
    {
        static bool Prefix(string textStr, TextReadSettings textReadSettings, ref float __result)
        {
            if (!JapaneseText.ContainsJapanese(textStr)) return true;
            string text = textStr.Trim();
            float chars = 0f;
            int sentences = 0;
            bool prevTerm = false;
            float weight = Plugin.CfgReadWeight.Value;
            foreach (char c in text)
            {
                if (c == ' ' || c == JapaneseText.ZWSP || char.IsWhiteSpace(c)) continue;
                bool term = c == '.' || c == '!' || c == '?' || c == '。' || c == '！' || c == '？';
                if (term && !prevTerm) sentences++;
                if (!term) chars += JapaneseText.IsCjkChar(c) ? weight : 1f;
                prevTerm = term;
            }
            if (prevTerm) sentences--;
            __result = Mathf.Clamp(
                textReadSettings.extraTimeConstant + chars * textReadSettings.characterReadDuration + sentences * textReadSettings.terminatorDuration,
                textReadSettings.minDuration, textReadSettings.maxDuration);
            return false;
        }
    }

    /// <summary>チュートリアル（C# に直書きの英文）。サイズ計算より前に訳す必要がある。</summary>
    [HarmonyPatch(typeof(Tutorial), "ShowTutorial")]
    static class TutorialShowPatch
    {
        static void Prefix(ref string text) => text = Translator.TranslateUi(text, "Tutorial");
    }

    [HarmonyPatch(typeof(Tutorial), "ShowTooltip")]
    static class TutorialTooltipPatch
    {
        static void Prefix(ref string text) => text = Translator.TranslateUi(text, "Tutorial tooltip");
    }
}
