using System;
using System.Collections.Generic;
using System.Text;
using HarmonyLib;
using HighlandSongJP.Text;
using UnityEngine;

namespace HighlandSongJP.Patches
{
    /// <summary>
    /// 台詞・字幕・通知・冒頭の詩を表示する AnimatedTextView.Setup の日本語対応。
    /// 元の実装は文を半角スペースで単語に分け、単語ごとに TextMeshPro を作って並べる。
    /// 日本語の場合は文節（U+200B 区切り）単位で同じことを行い、文節間の隙間を 0 にする。
    /// 英語の文は元の実装をそのまま使う。
    /// </summary>
    [HarmonyPatch(typeof(AnimatedTextView), nameof(AnimatedTextView.Setup))]
    static class AnimatedTextViewSetupPatch
    {
        static bool Prefix(AnimatedTextView __instance, ref string text, TextReadSettings textReadTiming, Action onSetupComplete)
        {
            try
            {
                JpAnimatedTextView.MarkWordProtoIgnored(__instance);
                text = Translator.TranslateDisplay(text);
                if (!JapaneseText.ContainsJapanese(text)) return true;
                JpAnimatedTextView.Setup(__instance, text, textReadTiming, onSetupComplete);
                return false;
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("AnimatedTextView.Setup の日本語処理で例外。元の処理で表示します。\n" + e);
                return true;
            }
        }
    }

    static class JpAnimatedTextView
    {
        static readonly AccessTools.FieldRef<AnimatedTextView, List<SLayout>> WordLayouts =
            AccessTools.FieldRefAccess<AnimatedTextView, List<SLayout>>("_wordLayouts");
        static readonly AccessTools.FieldRef<AnimatedTextView, List<float>> WordWidths =
            AccessTools.FieldRefAccess<AnimatedTextView, List<float>>("_wordWidths");
        static readonly AccessTools.FieldRef<AnimatedTextView, List<Vector2>> WordPositions =
            AccessTools.FieldRefAccess<AnimatedTextView, List<Vector2>>("_wordPositions");
        static readonly AccessTools.FieldRef<AnimatedTextView, AnimatedTextViewSettings> Settings =
            AccessTools.FieldRefAccess<AnimatedTextView, AnimatedTextViewSettings>("_settings");
        static readonly AccessTools.FieldRef<AnimatedTextView, Prototype> WordProto =
            AccessTools.FieldRefAccess<AnimatedTextView, Prototype>("_wordProto");
        static readonly AccessTools.FieldRef<AnimatedTextView, SLayout> Background =
            AccessTools.FieldRefAccess<AnimatedTextView, SLayout>("_background");
        static readonly AccessTools.FieldRef<AnimatedTextView, float> MaxWordAlpha =
            AccessTools.FieldRefAccess<AnimatedTextView, float>("_maxWordAlpha");
        static readonly AccessTools.FieldRef<AnimatedTextView, float> MinimumReadingTimeEnd =
            AccessTools.FieldRefAccess<AnimatedTextView, float>("_minimumReadingTimeEnd");
        static readonly AccessTools.FieldRef<AnimatedTextView, float> SkippableTimeEnd =
            AccessTools.FieldRefAccess<AnimatedTextView, float>("_skippableTimeEnd");
        static readonly AccessTools.FieldRef<AnimatedTextView, float> SkippableToShownTimeAllowed =
            AccessTools.FieldRefAccess<AnimatedTextView, float>("_skippableToShownTimeAllowed");
        static readonly AccessTools.FieldRef<AnimatedTextView, bool> CompletedAnimIn =
            AccessTools.FieldRefAccess<AnimatedTextView, bool>("<completedAnimIn>k__BackingField");

        const string XuaIgnore = " XUAIGNORE";

        /// <summary>単語用プロトタイプの名前に XUAIGNORE を付け、XUnity に 1 単語ずつ翻訳させない。</summary>
        internal static void MarkWordProtoIgnored(AnimatedTextView view)
        {
            if (!Plugin.CfgExcludeFromXUnity.Value) return;
            var proto = WordProto(view);
            if (proto != null && !proto.name.Contains("XUAIGNORE")) proto.name += XuaIgnore;
        }

        struct WordInfo
        {
            public string Text;
            public float GapBefore;
            public bool LineStart;
        }

        internal static void Setup(AnimatedTextView view, string text, TextReadSettings textReadTiming, Action onSetupComplete)
        {
            var settings = Settings(view);
            var wordLayouts = WordLayouts(view);
            var wordWidths = WordWidths(view);
            var wordPositions = WordPositions(view);
            var proto = WordProto(view);
            var layout = view.layout;

            text = text.TrimEnd().Trim(JapaneseText.ZWSP);
            string[] lines = text.Split('\n');

            // 1. 語に分ける
            var words = new List<WordInfo>();
            var lineStartIdx = new List<int>();
            foreach (var line in lines)
            {
                lineStartIdx.Add(words.Count);
                var tokens = JapaneseText.Tokenize(line);
                for (int t = 0; t < tokens.Count; t++)
                {
                    var tok = tokens[t];
                    float gap = tok.GapBefore == JapaneseText.Gap.Space ? settings.spaceWidth
                        : tok.GapBefore == JapaneseText.Gap.Zero ? Plugin.CfgJapaneseGap.Value : 0f;
                    words.Add(new WordInfo { Text = tok.Text, GapBefore = gap, LineStart = t == 0 });
                }
            }

            // 2. 語ごとに TextMeshPro を作って幅を測る（元の実装と同じ手順）
            foreach (var w in words)
            {
                SLayout s = proto.Instantiate<SLayout>();
                LogStyleOnce(proto, s);
                if (Plugin.CfgExcludeFromXUnity.Value && !s.name.Contains("XUAIGNORE")) s.name += XuaIgnore;
                s.textMeshPro.text = w.Text;
                float width = s.width = s.textMeshPro.GetPreferredValues(w.Text).x;
                s.textMeshPro.ForceMeshUpdate();
                s.alpha = 0f;
                wordLayouts.Add(s);
                wordWidths.Add(width);
            }

            // 隙間（語 i と i+1 の間）。行の終わりは 0
            var gapAfter = new List<float>(words.Count);
            for (int i = 0; i < words.Count - 1; i++)
            {
                gapAfter.Add(words[i + 1].LineStart ? 0f : words[i + 1].GapBefore);
            }

            // 3. 行分割と配置
            wordPositions.Clear();
            var allLines = new List<JpLineBreaker.Line>();
            float maxLineWidth;
            if (lines.Length > 1)
            {
                // 明示的な改行がある文（詩など）: 各行が長すぎる場合だけ、その行の中で均等に折り返す
                maxLineWidth = settings.maxWidth;
                for (int li = 0; li < lines.Length; li++)
                {
                    int first = lineStartIdx[li];
                    int last = (li + 1 < lines.Length ? lineStartIdx[li + 1] : words.Count) - 1;
                    var subWidths = wordWidths.GetRange(first, last - first + 1);
                    var subGaps = new List<float>();
                    for (int k = first; k < last; k++) subGaps.Add(gapAfter[k]);
                    var sub = JpLineBreaker.ChooseLineBreaksBalanced(subWidths, subGaps, settings.maxWidth, out _);
                    foreach (var l in sub)
                    {
                        allLines.Add(new JpLineBreaker.Line { First = l.First + first, Last = l.Last + first, Width = l.Width });
                    }
                }
            }
            else
            {
                allLines = JpLineBreaker.ChooseLineBreaksBalanced(wordWidths, gapAfter, settings.maxWidth, out maxLineWidth);
            }

            var positions = new List<KeyValuePair<float, float>>(words.Count);
            var size = JpLineBreaker.PositionWords(allLines, wordWidths, gapAfter, settings.lineHeight, maxLineWidth, positions, (int)view.align);
            layout.size = new Vector2(size.Key, size.Value);
            for (int k = 0; k < positions.Count; k++)
            {
                wordPositions.Add(new Vector2(positions[k].Key, positions[k].Value));
                wordLayouts[k].x = positions[k].Key;
                wordLayouts[k].y = positions[k].Value;
            }

            // 4. フェードインのアニメーション（元の実装と同じ。句読点の間を日本語にも対応）
            var textWithoutTags = new StringBuilder();
            float maxWordAlpha = MaxWordAlpha(view);
            SLayoutAnimation anim = layout.Animate(settings.fadeTimePerWord, delegate
            {
                foreach (SLayout wordLayout in wordLayouts)
                {
                    wordLayout.alpha = maxWordAlpha;
                    layout.AddDelay(settings.timeBetweenWords);
                    string parsed = wordLayout.textMeshPro.GetParsedText();
                    textWithoutTags.Append(parsed);
                    if (ContainsAny(parsed, ",;:、，；：…‥"))
                    {
                        layout.AddDelay(settings.punctuationPause);
                    }
                    else if (ContainsAny(parsed, ".!?。！？"))
                    {
                        layout.AddDelay(settings.terminatorPause);
                    }
                }
            });

            float fadeInTime = settings.fadeTimePerWord + Mathf.Max(wordLayouts.Count - 1, 0) * settings.timeBetweenWords;
            var background = Background(view);
            if (background != null)
            {
                background.alpha = 0f;
                layout.Animate(0.5f * fadeInTime, 0.2f * fadeInTime, delegate
                {
                    background.alpha = settings.backgroundOpacity;
                });
            }

            CompletedAnimIn(view) = false;
            anim.Then(delegate
            {
                CompletedAnimIn(view) = true;
                onSetupComplete?.Invoke();
            });

            float speed = NarrativePresenter.instance.readingSpeedScalar * Game.instance.debugFastTimeScalar;
            float readTime = 0.6f * fadeInTime + StoryUtils.GetEstimatedTimeToRead(textWithoutTags.ToString(), textReadTiming);
            readTime /= speed;
            MinimumReadingTimeEnd(view) = Time.unscaledTime + readTime;
            float skip = Mathf.Max(settings.skipTimeMinSeconds, settings.skipTimeMinProportionOfFadeIn * fadeInTime) / speed;
            SkippableTimeEnd(view) = Time.unscaledTime + skip;
            SkippableToShownTimeAllowed(view) = Time.unscaledTime + 0.3f;
        }

        static readonly HashSet<string> _loggedProtos = new HashSet<string>();

        static void LogStyleOnce(Prototype proto, SLayout word)
        {
            if (!_loggedProtos.Add(proto.name)) return;
            var t = word.textMeshPro;
            if (t == null) return;
            Plugin.Log.LogInfo($"[表示] {proto.name}: font={t.font?.name} size={t.fontSize} charSpacing={t.characterSpacing} wordSpacing={t.wordSpacing} style={t.fontStyle}");
        }

        static bool ContainsAny(string s, string chars)
        {
            foreach (char c in s)
            {
                if (chars.IndexOf(c) >= 0) return true;
            }
            return false;
        }
    }
}
