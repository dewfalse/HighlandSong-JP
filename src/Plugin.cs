using System;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace HighlandSongJP
{
    [BepInPlugin(Guid, "Highland Song JP", Version)]
    [BepInDependency("gravydevsupreme.xunity.autotranslator", BepInDependency.DependencyFlags.SoftDependency)]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "jp.highlandsong.localization";
        public const string Version = "0.1.1";

        internal static Plugin Instance;
        internal static ManualLogSource Log;
        internal static string PluginDir;

        internal static ConfigEntry<bool> CfgEnabled;
        internal static ConfigEntry<string> CfgTranslationDir;
        internal static ConfigEntry<bool> CfgLogUntranslated;
        internal static ConfigEntry<KeyboardShortcut> CfgReloadKey;
        internal static ConfigEntry<int> CfgMaxChunkChars;
        internal static ConfigEntry<float> CfgJapaneseGap;
        internal static ConfigEntry<float> CfgReadWeight;
        internal static ConfigEntry<string> CfgFontFiles;
        internal static ConfigEntry<int> CfgFontSampling;
        internal static ConfigEntry<int> CfgFontAtlasSize;
        internal static ConfigEntry<float> CfgFontScale;
        internal static ConfigEntry<float> CfgFontSpacing;
        internal static ConfigEntry<string> CfgForceJapaneseGlyphs;
        internal static ConfigEntry<bool> CfgExcludeFromXUnity;
        internal static ConfigEntry<bool> CfgSelfTest;
        internal static ConfigEntry<bool> CfgMapCaptions;
        internal static ConfigEntry<KeyboardShortcut> CfgMapCaptionToggleKey;
        internal static ConfigEntry<float> CfgMapCaptionScale;

        Harmony _harmony;

        void Awake()
        {
            Instance = this;
            Log = Logger;
            PluginDir = Path.GetDirectoryName(Info.Location);

            CfgEnabled = Config.Bind("General", "Enabled", true, "日本語化を有効にする");
            CfgTranslationDir = Config.Bind("General", "TranslationDirectory", "",
                "翻訳ファイル (*.txt) のフォルダ。空ならプラグインフォルダ内の Translation");
            CfgLogUntranslated = Config.Bind("General", "LogUntranslated", true,
                "未訳の文をプラグインフォルダの untranslated.txt に書き出す");
            CfgReloadKey = Config.Bind("General", "ReloadKey", new KeyboardShortcut(KeyCode.F10),
                "翻訳ファイルを再読み込みするキー");
            CfgMaxChunkChars = Config.Bind("Layout", "MaxChunkChars", 12,
                "自動分割で 1 文節に入れる最大文字数（これより長い文節はさらに分割）");
            CfgJapaneseGap = Config.Bind("Layout", "JapaneseGap", 0f,
                "台詞表示で日本語の文節同士の間に入れる隙間（ゲーム内単位）");
            CfgReadWeight = Config.Bind("Layout", "JapaneseReadWeight", 2.2f,
                "表示時間の計算で、日本語 1 文字を英字何文字分とみなすか");
            CfgFontFiles = Config.Bind("Font", "FontFiles",
                @"Fonts\*;UDDigiKyokashoN-R.ttc;YuGothM.ttc;meiryo.ttc;msgothic.ttc",
                "日本語フォントの候補（; 区切り、先頭から順に試す）。ファイル名だけならプラグインフォルダ → Windows のフォントフォルダ → " +
                "ユーザーのフォントフォルダの順に探す。フォルダを含む相対パスはプラグインフォルダ基準。* でフォルダ内の ttf/otf/ttc。%WINDIR% などの環境変数も使える");
            CfgFontSampling = Config.Bind("Font", "SamplingPointSize", 64, "SDF 生成時のサンプリングサイズ");
            CfgFontAtlasSize = Config.Bind("Font", "AtlasSize", 2048, "フォントアトラスの一辺のサイズ");
            CfgFontScale = Config.Bind("Font", "Scale", 0.9f, "日本語の文字の表示倍率（ゲームの英字フォントと大きさを揃える）");
            CfgFontSpacing = Config.Bind("Font", "SpacingOffset", 0f,
                "日本語フォントだけに加える文字間隔（負の値で詰まる。TextMeshPro の em/100 単位）");
            CfgForceJapaneseGlyphs = Config.Bind("Font", "ForceJapaneseGlyphs", "…‥",
                "ゲームの英字フォントから外して日本語フォントで描く文字（「…」が英字フォントの字形で下寄りになるのを防ぐ）");
            CfgExcludeFromXUnity = Config.Bind("Compatibility", "ExcludeManagedTextFromXUnity", true,
                "このプラグインが扱う台詞・選択肢の表示を XUnity.AutoTranslator の翻訳対象から外す");
            CfgMapCaptions = Config.Bind("Maps", "ShowCaptions", true,
                "地図・リーフレットの画像（英文が絵に描かれている）を見ているとき、横に日本語訳を表示する");
            CfgMapCaptionToggleKey = Config.Bind("Maps", "ToggleKey", new KeyboardShortcut(KeyCode.F8),
                "地図の日本語訳の表示・非表示を切り替えるキー");
            CfgMapCaptionScale = Config.Bind("Maps", "CaptionScale", 1f, "地図の日本語訳の文字の大きさの倍率");
            CfgSelfTest = Config.Bind("Debug", "SelfTest", false,
                "起動後に日本語字幕のテスト表示とスクリーンショット撮影を行う（開発用）");

            if (!CfgEnabled.Value)
            {
                Log.LogInfo("無効化されています (Enabled = false)");
                return;
            }

            Translator.Initialize();

            _harmony = new Harmony(Guid);
            PatchAll();
            XUnityCompat.TryPatch(_harmony);

            FontManager.Initialize();

            // BepInEx の管理オブジェクトとは別に、常駐用のオブジェクトを作る（シーン切り替えで消えないように）
            var go = new GameObject("HighlandSongJP");
            DontDestroyOnLoad(go);
            go.hideFlags = HideFlags.HideAndDontSave;
            go.AddComponent<PluginRunner>();
            go.AddComponent<MapCaptionOverlay>();
            if (CfgSelfTest.Value) go.AddComponent<SelfTest>();
        }

        void PatchAll()
        {
            foreach (var type in typeof(Plugin).Assembly.GetTypes())
            {
                if (type.GetCustomAttributes(typeof(HarmonyPatch), false).Length == 0) continue;
                try
                {
                    _harmony.CreateClassProcessor(type).Patch();
                    Log.LogInfo("パッチ適用: " + type.Name);
                }
                catch (Exception e)
                {
                    Log.LogError("パッチ失敗: " + type.Name + "\n" + e);
                }
            }
        }

    }

    /// <summary>毎フレームの処理（翻訳の再読み込みキー、フォント準備の再試行）。</summary>
    internal class PluginRunner : MonoBehaviour
    {
        void Update()
        {
            if (Plugin.CfgReloadKey.Value.IsDown())
            {
                Translator.Reload();
            }
            FontManager.Update();
        }
    }
}
