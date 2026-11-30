using System;
using HarmonyLib;
using UnityEngine;

namespace HighlandSongJP
{
    /// <summary>
    /// XUnity.AutoTranslator との共存。
    /// このプラグインが訳す ink 由来のテキスト（台詞の単語、選択肢、日誌の項目、山の名前など）を
    /// XUnity の翻訳対象から外す。メニューなど固定の UI は引き続き XUnity に任せる。
    /// </summary>
    internal static class XUnityCompat
    {
        internal static void TryPatch(Harmony harmony)
        {
            if (!Plugin.CfgExcludeFromXUnity.Value) return;
            var type = AccessTools.TypeByName("XUnity.AutoTranslator.Plugin.Core.Extensions.ComponentExtensions");
            if (type == null)
            {
                Plugin.Log.LogInfo("XUnity.AutoTranslator は見つかりません（共存パッチは不要）");
                return;
            }
            var method = AccessTools.Method(type, "ShouldIgnoreTextComponent", new[] { typeof(object) });
            if (method == null)
            {
                Plugin.Log.LogWarning("XUnity の ShouldIgnoreTextComponent が見つかりません。XUnity のバージョンが違う可能性があります");
                return;
            }
            try
            {
                harmony.Patch(method, postfix: new HarmonyMethod(typeof(XUnityCompat), nameof(ShouldIgnorePostfix)));
                Plugin.Log.LogInfo("XUnity 共存パッチを適用しました");
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("XUnity 共存パッチに失敗: " + e.Message);
            }
        }

        static void ShouldIgnorePostfix(object ui, ref bool __result)
        {
            if (__result) return;
            try
            {
                if (ui is Component c && c && IsManaged(c)) __result = true;
            }
            catch
            {
                // 判定に失敗しても XUnity の動作は妨げない
            }
        }

        static bool IsManaged(Component c)
        {
            return c.GetComponentInParent<AnimatedTextView>(true) != null
                || c.GetComponentInParent<ChoicesWidgetChoice>(true) != null
                || c.GetComponentInParent<JournalItemView>(true) != null
                || c.GetComponentInParent<PeakWidget>(true) != null
                || c.GetComponentInParent<ProgressBanner>(true) != null;
        }
    }
}
