using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TextCore.LowLevel;

namespace HighlandSongJP
{
    /// <summary>
    /// 実行時に字形を追加するタイプのゲームフォントが「…」などを取り込まないようにする
    /// （取り込まれると日本語フォントより先に使われてしまう）。
    /// </summary>
    [HarmonyPatch(typeof(TMP_FontAsset), "TryAddCharacterInternal")]
    static class BlockForcedGlyphsPatch
    {
        static bool Prefix(TMP_FontAsset __instance, uint unicode, ref TMP_Character character, ref bool __result)
        {
            var jp = FontManager.JapaneseFont;
            if (jp == null || __instance == jp || unicode > 0xFFFF) return true;
            if (Plugin.CfgForceJapaneseGlyphs.Value.IndexOf((char)unicode) < 0) return true;
            character = null;
            __result = false;
            return false;
        }
    }

    /// <summary>
    /// 日本語フォントを実行時に TTF/OTF/TTC から生成し、TextMeshPro の全体フォールバックに登録する。
    /// ゲーム付属のフォント（Neucha など）には日本語の字形が無いため、日本語の文字はこのフォントで描かれる。
    /// </summary>
    internal static class FontManager
    {
        internal static TMP_FontAsset JapaneseFont;
        static bool _done;
        static float _nextRetry;
        static int _attempts;

        internal static void Initialize()
        {
            SceneManager.sceneLoaded += (s, m) => { if (!_done) TrySetup(); };
            TrySetup();
        }

        static readonly HashSet<int> _stripped = new HashSet<int>();
        static float _nextStripScan;

        internal static void Update()
        {
            if (Time.unscaledTime >= _nextStripScan)
            {
                _nextStripScan = Time.unscaledTime + 3f;
                StripForcedGlyphsFromGameFonts();
            }
            if (_done || Time.unscaledTime < _nextRetry) return;
            TrySetup();
        }

        /// <summary>
        /// 「…」などはゲームの英字フォントにも字形があるため、そのままだと英字フォントの小さな字形
        /// （行の下寄り）で描かれる。指定した文字をゲームのフォントから外し、日本語フォントで描かせる。
        /// </summary>
        static void StripForcedGlyphsFromGameFonts()
        {
            string chars = Plugin.CfgForceJapaneseGlyphs.Value;
            if (string.IsNullOrEmpty(chars) || JapaneseFont == null) return;
            foreach (var f in Resources.FindObjectsOfTypeAll<TMP_FontAsset>())
            {
                if (f == null || f == JapaneseFont || !_stripped.Add(f.GetInstanceID())) continue;
                try
                {
                    var table = f.characterTable;
                    if (table == null) continue;
                    int removed = table.RemoveAll(c => c != null && c.unicode <= 0xFFFF && chars.IndexOf((char)c.unicode) >= 0);
                    if (removed > 0)
                    {
                        f.ReadFontAssetDefinition();
                        Plugin.Log.LogInfo($"フォント {f.name} から {removed} 文字を外しました（日本語フォントで描画: {chars}）");
                    }
                }
                catch (Exception e)
                {
                    Plugin.Log.LogWarning($"フォント {f.name} の調整に失敗: {e.Message}");
                }
            }
        }

        static void TrySetup()
        {
            if (_done) return;
            _attempts++;
            _nextRetry = Time.unscaledTime + 1f;
            try
            {
                // TMP の設定とシェーダーが読み込まれるまで待つ
                var gameFonts = Resources.FindObjectsOfTypeAll<TMP_FontAsset>().Where(f => f != null && f.material != null && f != JapaneseFont).ToArray();
                if (gameFonts.Length == 0 && _attempts < 30) return;

                EnsureSdfShader(gameFonts);

                foreach (var path in CandidatePaths())
                {
                    var asset = Create(path, gameFonts);
                    if (asset == null) continue;
                    JapaneseFont = asset;
                    Register(asset);
                    _done = true;
                    Plugin.Log.LogInfo("日本語フォントを登録しました: " + path);
                    RefreshAllText();
                    return;
                }
                if (_attempts >= 3)
                {
                    _done = true;
                    Plugin.Log.LogError("日本語フォントを作成できませんでした。設定 [Font] FontFiles を確認してください");
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("日本語フォントの準備中に例外: " + e);
                _done = true;
            }
        }

        static IEnumerable<string> CandidatePaths()
        {
            foreach (var raw in Plugin.CfgFontFiles.Value.Split(';'))
            {
                // %WINDIR% などの環境変数も書ける
                string p = Environment.ExpandEnvironmentVariables(raw.Trim().Trim('"'));
                if (p.Length == 0) continue;

                // フォルダを含まないファイル名だけの指定（"meiryo.ttc" など）は、プラグインフォルダ →
                // Windows のフォントフォルダ → ユーザーごとのフォントフォルダの順に探す（PC ごとの場所に依存しないように）
                if (!Path.IsPathRooted(p) && p.IndexOfAny(new[] { '\\', '/' }) < 0 && p != "*")
                {
                    foreach (var dir in FontSearchDirs())
                    {
                        string f = Path.Combine(dir, p);
                        if (File.Exists(f)) { yield return f; break; }
                    }
                    continue;
                }

                if (!Path.IsPathRooted(p)) p = Path.Combine(Plugin.PluginDir, p);
                if (Path.GetFileName(p) == "*")
                {
                    string dir = Path.GetDirectoryName(p);
                    if (!Directory.Exists(dir)) continue;
                    foreach (var f in Directory.GetFiles(dir).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                    {
                        string ext = Path.GetExtension(f).ToLowerInvariant();
                        if (ext == ".ttf" || ext == ".otf" || ext == ".ttc") yield return f;
                    }
                }
                else if (File.Exists(p))
                {
                    yield return p;
                }
            }
        }

        /// <summary>ファイル名だけで指定されたフォントを探すフォルダ。</summary>
        static IEnumerable<string> FontSearchDirs()
        {
            yield return Plugin.PluginDir;

            string sys = null;
            try { sys = Environment.GetFolderPath(Environment.SpecialFolder.Fonts); } catch { }
            if (string.IsNullOrEmpty(sys))
            {
                string win = Environment.GetEnvironmentVariable("WINDIR") ?? Environment.GetEnvironmentVariable("SystemRoot");
                if (!string.IsNullOrEmpty(win)) sys = Path.Combine(win, "Fonts");
            }
            if (!string.IsNullOrEmpty(sys)) yield return sys;

            // 「すべてのユーザーにインストール」しなかったフォントの場所（Windows 10 1809 以降）
            string local = Environment.GetEnvironmentVariable("LOCALAPPDATA");
            if (!string.IsNullOrEmpty(local)) yield return Path.Combine(local, @"Microsoft\Windows\Fonts");
        }

        static void EnsureSdfShader(TMP_FontAsset[] gameFonts)
        {
            // TMP_FontAsset.CreateFontAsset は "TextMeshPro/Mobile/Distance Field" を使う。
            // ビルドに含まれていない場合は、ゲームのフォントが使っているシェーダーで代用する。
            if (Shader.Find("TextMeshPro/Mobile/Distance Field") != null) return;
            var shader = gameFonts.Select(f => f.material.shader).FirstOrDefault(s => s != null && s.name.Contains("Distance Field"))
                         ?? gameFonts.Select(f => f.material.shader).FirstOrDefault(s => s != null);
            if (shader == null) return;
            var field = typeof(ShaderUtilities).GetField("k_ShaderRef_MobileSDF", BindingFlags.NonPublic | BindingFlags.Static);
            field?.SetValue(null, shader);
            Plugin.Log.LogInfo("SDF シェーダーの代用: " + shader.name);
        }

        static TMP_FontAsset Create(string path, TMP_FontAsset[] gameFonts)
        {
            try
            {
                var font = new UnityEngine.Font(path);
                int sampling = Plugin.CfgFontSampling.Value;
                int atlas = Plugin.CfgFontAtlasSize.Value;
                int padding = Math.Max(4, sampling / 10);
                var asset = TMP_FontAsset.CreateFontAsset(font, sampling, padding, GlyphRenderMode.SDFAA, atlas, atlas,
                    AtlasPopulationMode.Dynamic, true);
                if (asset == null)
                {
                    Plugin.Log.LogWarning("フォントを読み込めません: " + path);
                    return null;
                }
                asset.name = "HighlandSongJP " + Path.GetFileNameWithoutExtension(path);
                if (!asset.TryAddCharacters("あア日本語。、「」", out string missing) && !string.IsNullOrEmpty(missing))
                {
                    Plugin.Log.LogWarning($"フォント {path} に日本語の字形がありません（不足: {missing}）");
                    return null;
                }
                var fi = asset.faceInfo;
                fi.scale = Plugin.CfgFontScale.Value;
                asset.faceInfo = fi;
                asset.normalSpacingOffset = Plugin.CfgFontSpacing.Value;
                UnityEngine.Object.DontDestroyOnLoad(asset);
                UnityEngine.Object.DontDestroyOnLoad(font);
                return asset;
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"フォント {path} の作成に失敗: {e.Message}");
                return null;
            }
        }

        static void Register(TMP_FontAsset asset)
        {
            var list = TMP_Settings.fallbackFontAssets;
            if (list == null)
            {
                list = new List<TMP_FontAsset>();
                AccessTools.Field(typeof(TMP_Settings), "m_fallbackFontAssets")?.SetValue(TMP_Settings.instance, list);
            }
            list.Remove(asset);
            list.Insert(0, asset);
        }

        static void RefreshAllText()
        {
            foreach (var t in Resources.FindObjectsOfTypeAll<TMP_Text>())
            {
                if (t == null || !t.gameObject.scene.IsValid()) continue;
                t.havePropertiesChanged = true;
                t.SetAllDirty();
            }
        }
    }
}
