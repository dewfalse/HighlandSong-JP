using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;

namespace HighlandSongJP.Patches
{
    /// <summary>
    /// C# に直書きされた UI ラベルのうち、XUnity では訳せない・訳すと不具合が出るもの。
    /// 訳は Translation フォルダの ui_strings.txt など（本プラグインの辞書）から引く。
    /// </summary>
    static class UiLabel
    {
        internal static void Translate(SLayout layout, string context)
        {
            if (layout == null) return;
            var tmp = layout.textMeshPro;
            if (tmp == null) return;
            string s = tmp.text;
            string ja = Translator.TranslateLabel(s, context);
            if (!string.Equals(ja, s, StringComparison.Ordinal)) tmp.text = ja;
        }
    }

    /// <summary>
    /// 日誌（ポーズメニュー）の項目。見出し（Items / Peaks …）、システムページ（Exit to title screen …）、
    /// 「Last saved …」など。日誌の項目は ink 由来の文と同じ部品で表示されるため XUnity の対象外にしてあり、ここで訳す。
    /// ink 由来の文（持ち物・山の名前・発見）は ProcessText で訳済みなので、ここでは素通りする。
    /// </summary>
    [HarmonyPatch(typeof(JournalController), "CreateSinglePageContent")]
    static class JournalPageTextPatch
    {
        static void Postfix(JournalContentBuffer contentBuffer)
        {
            try
            {
                if (contentBuffer == null || contentBuffer.content == null) return;
                foreach (var view in contentBuffer.content)
                {
                    if (view == null) continue;
                    UiLabel.Translate(view.text1, "Journal");
                    UiLabel.Translate(view.text2, "Journal");
                    FitJapanese(view.text1, view.image);
                    FitJapanese(view.text2, view.image);
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("日誌の項目の翻訳に失敗: " + e.Message);
            }
        }

        struct FitState { public float size; public bool wrap; public bool autoSize; public float min, max; public UnityEngine.Vector4 margin; }
        static readonly Dictionary<int, FitState> _fitted = new Dictionary<int, FitState>();
        static readonly UnityEngine.Vector3[] _corners = new UnityEngine.Vector3[4];

        /// <summary>
        /// 山の名前などの欄（はみ出すと「…」で切られる欄）。日本語は 1 文字が英字より幅広く、2 行目に折り返したうえで
        /// 「…」で切られてしまうので、日本語のときは 1 行のまま欄の幅に収まるまで文字を小さくする（元の 60% まで）。
        /// 右ページの項目は欄がアイコンの下まで伸びているので、アイコンの手前で止まるよう右の余白も取る。
        /// 項目は使い回されるので、英語の文に使われたときは元の設定に戻す。
        /// </summary>
        internal static void FitJapanese(SLayout layout, SLayout icon, bool anyOverflowMode = false)
        {
            if (layout == null) return;
            var tmp = layout.textMeshPro;
            if (tmp == null) return;
            int id = tmp.GetInstanceID();
            bool fitted = _fitted.TryGetValue(id, out var st);
            if (!Text.JapaneseText.ContainsJapanese(tmp.text))
            {
                if (!fitted) return;
                tmp.enableAutoSizing = st.autoSize;
                tmp.fontSizeMin = st.min;
                tmp.fontSizeMax = st.max;
                tmp.enableWordWrapping = st.wrap;
                tmp.fontSize = st.size;
                tmp.margin = st.margin;
                _fitted.Remove(id);
                return;
            }
            if (!anyOverflowMode && tmp.overflowMode != TMPro.TextOverflowModes.Ellipsis && tmp.overflowMode != TMPro.TextOverflowModes.Truncate) return;
            if (!fitted)
            {
                st = new FitState { size = tmp.fontSize, wrap = tmp.enableWordWrapping, autoSize = tmp.enableAutoSizing, min = tmp.fontSizeMin, max = tmp.fontSizeMax, margin = tmp.margin };
                _fitted[id] = st;
                tmp.enableWordWrapping = false;
                tmp.fontSizeMax = st.size;
                tmp.fontSizeMin = st.size * 0.6f;
                tmp.enableAutoSizing = true;
            }
            AvoidIcon(tmp, icon, st.margin);
        }

        /// <summary>アイコンが欄の右側に重なっていれば、欄の右端をアイコンの左端の手前までにする。</summary>
        static void AvoidIcon(TMPro.TMP_Text tmp, SLayout icon, UnityEngine.Vector4 baseMargin)
        {
            var margin = baseMargin;
            if (icon != null && icon.gameObject.activeInHierarchy)
            {
                var tr = tmp.rectTransform;
                tr.GetWorldCorners(_corners);
                float textLeft = _corners[0].x, textRight = _corners[2].x;
                ((UnityEngine.RectTransform)icon.transform).GetWorldCorners(_corners);
                float iconLeft = _corners[0].x;
                float scale = tr.lossyScale.x;
                if (iconLeft > textLeft && iconLeft < textRight && scale > 0f)
                {
                    float gap = 8f; // アイコンとの間を少し空ける（欄の座標系で）
                    margin.z = UnityEngine.Mathf.Max(baseMargin.z, (textRight - iconLeft) / scale + gap);
                }
            }
            if (tmp.margin != margin) tmp.margin = margin;
        }
    }

    /// <summary>
    /// 右上の通知の見出し（New Item! / New Discovery! / New Peak! / Getting stronger!）。
    /// 本文は AnimatedTextView で表示されるときに訳される（ink 由来のものは訳済み）。
    /// 見出しの欄は英語の長さに合わせた幅なので、日本語のときは折り返さずに 1 行のまま縮小して収める（本文と重ならないように）。
    /// </summary>
    [HarmonyPatch(typeof(Notification), nameof(Notification.Setup))]
    static class NotificationTitlePatch
    {
        static void Prefix(ref string title) => title = Translator.TranslateLabel(title, "Notification");

        static void Postfix(SLayout ____title)
        {
            try
            {
                JournalPageTextPatch.FitJapanese(____title, null, anyOverflowMode: true);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("通知の見出しの調整に失敗: " + e.Message);
            }
        }
    }

    /// <summary>
    /// 休憩パネル（「休む」ボタンの下の天気・体力回復の説明）。天気の語は ink の関数の出力で、ProcessText を通らない。
    /// RefreshLabels は表示中は毎フレーム呼ばれるが、訳はキャッシュされ、英語のときだけ書き換える。
    /// </summary>
    [HarmonyPatch(typeof(RestWidget), "RefreshLabels")]
    static class RestWidgetLabelPatch
    {
        static void Postfix(SLayout ____activeLabel, SLayout ____temperatureTitle, SLayout ____temperatureDescription)
        {
            try
            {
                UiLabel.Translate(____activeLabel, "RestWidget");
                UiLabel.Translate(____temperatureTitle, "RestWidget");
                UiLabel.Translate(____temperatureDescription, "RestWidget");
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("休憩パネルの翻訳に失敗: " + e.Message);
            }
        }
    }

    /// <summary>
    /// メソッド内の英語の文字列リテラル（ldstr）の直後に訳の呼び出しを差しこむトランスパイラの共通部分。
    /// 表示中の文字列と英語を毎フレーム比べるコードでも、比べる前に訳されるので問題が起きない。
    /// </summary>
    static class LiteralWrap
    {
        internal static IEnumerable<CodeInstruction> Wrap(IEnumerable<CodeInstruction> instructions, System.Reflection.MethodInfo translate,
            ICollection<string> literals, Func<CodeInstruction, bool> alsoWrapAfter, int expected, string where)
        {
            int replaced = 0;
            foreach (var ins in instructions)
            {
                yield return ins;
                bool wrap = (ins.opcode == OpCodes.Ldstr && ins.operand is string s && literals.Contains(s)) ||
                            (alsoWrapAfter != null && alsoWrapAfter(ins));
                if (wrap)
                {
                    yield return new CodeInstruction(OpCodes.Call, translate);
                    replaced++;
                }
            }
            if (replaced != expected) Plugin.Log.LogWarning($"{where} の文字列が想定と違います（{replaced} / {expected} 箇所）。ゲームが更新された可能性があります");
        }
    }

    /// <summary>
    /// 地図画面で照準を動かしたときの案内（Mark spot / That peak? など）。
    /// 「表示中の文字列 != 案内文」のときだけ書き換えるコードなので、XUnity が後から訳すと毎フレーム書き換えが起きる。
    /// </summary>
    [HarmonyPatch(typeof(MapsViewController), "UpdateSpottingAndMarkerPlacing")]
    static class MapsSpottingLabelPatch
    {
        static string T(string s) => Translator.TranslateLabel(s, "MapsView");

        static readonly HashSet<string> Literals = new HashSet<string>
        {
            "Unmapped", "View path map", "View in journal", "Right here?", "That peak?", "Remove", "Here instead?", "Mark spot",
        };

        static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
            LiteralWrap.Wrap(instructions, AccessTools.Method(typeof(MapsSpottingLabelPatch), nameof(T)), Literals, null, 8,
                "MapsViewController.UpdateSpottingAndMarkerPlacing");
    }

    /// <summary>
    /// 選択肢の下の「... or walk away.」（立ち去ることもできるという案内）。表示幅を英文から計算するので、設定前に訳す。
    /// ink の変数で差し替えられた案内文（customRunOffTutorialText）も同様。
    /// </summary>
    [HarmonyPatch(typeof(ChoicesWidget), "PerformLayout")]
    static class RunOffTutorialTextPatch
    {
        static string T(string s) => Translator.TranslateLabel(s, "ChoicesWidget");

        static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var getter = AccessTools.PropertyGetter(typeof(Narrative), nameof(Narrative.customRunOffTutorialText));
            return LiteralWrap.Wrap(instructions, AccessTools.Method(typeof(RunOffTutorialTextPatch), nameof(T)),
                new HashSet<string> { "... or walk away." },
                ins => (ins.opcode == OpCodes.Call || ins.opcode == OpCodes.Callvirt) && Equals(ins.operand, getter),
                2, "ChoicesWidget.PerformLayout");
        }
    }

    /// <summary>
    /// 左上の時計の時間帯（Early Afternoon など）。
    /// 時計は毎フレーム「表示中のラベルの文字列 != 時間帯名」で作り直すかを判定するため、
    /// 表示後に書き換える（XUnity と同じ方法）とラベルが毎フレーム作り直されてしまう。
    /// そこで UpdateLayout の中で、時間帯名（TimeDescriptionAndProgress(...).timeDesc）を取り出した直後に訳し、
    /// 比較に使う "Nightfall" "Underground" も同じ訳に差し替える。
    /// </summary>
    [HarmonyPatch(typeof(SunClock), "UpdateLayout")]
    static class SunClockLabelPatch
    {
        static string T(string s) => Translator.TranslateLabel(s, "SunClock");

        static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var t = AccessTools.Method(typeof(SunClockLabelPatch), nameof(T));
            int replaced = 0;
            foreach (var ins in instructions)
            {
                yield return ins;
                bool wrap =
                    (ins.opcode == OpCodes.Ldstr && ins.operand is string s && (s == "Nightfall" || s == "Underground")) ||
                    // (string timeDesc, float progress) の timeDesc（ValueTuple の Item1）
                    (ins.opcode == OpCodes.Ldfld && ins.operand is System.Reflection.FieldInfo f &&
                     f.Name == "Item1" && f.FieldType == typeof(string) && f.DeclaringType != null &&
                     f.DeclaringType.Name.StartsWith("ValueTuple"));
                if (wrap)
                {
                    yield return new CodeInstruction(OpCodes.Call, t);
                    replaced++;
                }
            }
            if (replaced != 3) Plugin.Log.LogWarning($"SunClock.UpdateLayout の文字列が想定と違います（{replaced} 箇所）。ゲームが更新された可能性があります");
        }
    }
}
