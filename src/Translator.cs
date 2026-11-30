using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using HighlandSongJP.Text;

namespace HighlandSongJP
{
    /// <summary>
    /// 翻訳辞書の読み込み・照合・未訳ログ、および日本語訳の後処理をまとめたもの。
    /// </summary>
    internal static class Translator
    {
        internal static readonly TranslationDb Db = new TranslationDb();

        static readonly HashSet<string> _logged = new HashSet<string>(StringComparer.Ordinal);
        static string _logPath;
        static string _dir;

        internal static void Initialize()
        {
            _dir = string.IsNullOrEmpty(Plugin.CfgTranslationDir.Value)
                ? Path.Combine(Plugin.PluginDir, "Translation")
                : Plugin.CfgTranslationDir.Value;
            _logPath = Path.Combine(Plugin.PluginDir, "untranslated.txt");
            LoadExistingLog();
            Reload();
        }

        internal static void Reload()
        {
            _uiCache.Clear();
            Db.Clear();
            Db.LoadDirectory(_dir);
            foreach (var err in Db.LoadErrors) Plugin.Log.LogWarning(err);
            Plugin.Log.LogInfo($"翻訳を読み込みました: 文 {Db.ExactCount} 件, 正規表現 {Db.RegexCount} 件, 話者名 {Db.NameCount} 件 ({_dir})");
        }

        static void LoadExistingLog()
        {
            try
            {
                if (!File.Exists(_logPath)) return;
                foreach (var line in File.ReadAllLines(_logPath, Encoding.UTF8))
                {
                    if (line.Length == 0 || line.StartsWith("#")) continue;
                    _logged.Add(TranslationDb.Normalize(TranslationDb.Unescape(line.Split('\t')[0])));
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("untranslated.txt の読み込みに失敗: " + e.Message);
            }
        }

        static readonly Regex HasLetter = new Regex("[A-Za-z]", RegexOptions.Compiled);

        internal static void LogMissing(string text, string context)
        {
            if (!Plugin.CfgLogUntranslated.Value) return;
            string key = TranslationDb.Normalize(text);
            if (key.Length == 0 || !HasLetter.IsMatch(key)) return;
            if (!_logged.Add(key)) return;
            try
            {
                bool isNew = !File.Exists(_logPath);
                using (var w = new StreamWriter(_logPath, true, new UTF8Encoding(false)))
                {
                    if (isNew)
                    {
                        w.WriteLine("# 未訳の文（ゲーム中に表示されたもの）。2 列目に訳を書いて Translation フォルダの .txt に移すと反映されます。");
                    }
                    string memo = context ?? "";
                    if (Db.IsKnownKey(key)) memo = "(訳ファイルに記載あり・未訳) " + memo;
                    w.WriteLine(TranslationDb.Escape(key) + "\t\t# " + memo);
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("未訳ログの書き込みに失敗: " + e.Message);
            }
        }

        static string CurrentInkPath()
        {
            try
            {
                var narrative = Narrative.instance;
                if (narrative == null) return null;
                var story = narrative.inkStory;
                return story?.state?.currentPathString;
            }
            catch
            {
                return null;
            }
        }

        internal static string Segment(string s) => JapaneseText.Segment(s, Plugin.CfgMaxChunkChars.Value);

        /// <summary>
        /// ink 由来の英文を訳す（InkStylingUtility.ProcessText の入口）。未訳ならログに記録して false。
        /// </summary>
        internal static bool TryTranslateInk(string text, out string ja)
        {
            if (Db.TryTranslate(text, out ja))
            {
                Db.TakeLastMissingPart();
                return true;
            }
            string part = Db.TakeLastMissingPart();
            LogMissing(text, CurrentInkPath());
            // 正規表現ルールには一致したが、{tN} の部品が未訳だった
            if (part != null) LogMissing(part, "部品（ルールに一致・部品が未訳） " + text);
            return false;
        }

        /// <summary>
        /// 日本語訳を、ゲームの英語向け後処理 (ProcessText) の代わりに整形する。何度通しても結果が変わらないこと。
        /// </summary>
        internal static string FinishJapanese(string ja, bool terminatingPunctuation, bool stripSquareBrackets)
        {
            if (string.IsNullOrEmpty(ja)) return string.Empty;
            if (stripSquareBrackets) ja = InkStylingUtility.StripSquareBrackets(ja);
            ja = ja.Replace("\r", "").Trim();
            ja = Segment(ja);
            if (!terminatingPunctuation)
            {
                // 英語版の「末尾のピリオドを消す」処理に相当（選択肢・名前など）
                int last = JapaneseText.LastVisibleIndex(ja);
                if (last >= 0 && ja[last] == '。' && (last == 0 || ja[last - 1] != '。'))
                {
                    ja = ja.Remove(last, 1);
                }
            }
            return ja.Trim().Trim(JapaneseText.ZWSP);
        }

        static readonly Regex SpeakerPrefix = new Regex("^([A-Z][A-Z0-9_]*(?: [A-Z0-9_]+)*): (.*)$", RegexOptions.Compiled | RegexOptions.Singleline);

        /// <summary>
        /// 画面表示の直前（AnimatedTextView など）での変換。
        /// C# に直接書かれた英文（冒頭の詩など）の訳と、字幕の「話者名: 」の置き換えを行う。
        /// </summary>
        internal static string TranslateDisplay(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;

            if (!JapaneseText.ContainsJapanese(text))
            {
                if (Db.TryTranslate(text, out var ja)) return Segment(ja);
                var m0 = SpeakerPrefix.Match(text);
                if (!m0.Success) return text; // ink 由来の未訳文はここではログしない（ProcessText 側で記録済み）
                return text;
            }

            var m = SpeakerPrefix.Match(text);
            if (m.Success && Db.TryGetName(m.Groups[1].Value, out var name))
            {
                return name + "：" + JapaneseText.ZWSP + m.Groups[2].Value;
            }
            return text;
        }

        static readonly Dictionary<string, string> _uiCache = new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>
        /// 毎フレーム呼ばれうる UI ラベル（時計・休憩パネル・日誌のメニューなど）の訳。
        /// 結果は未訳も含めてキャッシュする（正規表現を毎フレーム回さないため）。短いラベルなので文節区切りは入れない。
        /// </summary>
        internal static string TranslateLabel(string text, string context)
        {
            if (string.IsNullOrEmpty(text) || JapaneseText.ContainsJapanese(text)) return text;
            if (_uiCache.TryGetValue(text, out var cached)) return cached ?? text;
            string result = null;
            if (Db.TryTranslate(text, out var ja)) result = ja;
            else LogMissing(text, context);
            Db.TakeLastMissingPart();
            _uiCache[text] = result;
            return result ?? text;
        }

        /// <summary>地図・リーフレットの画像に添える日本語訳（map_captions.txt の「map:スプライト名」）。</summary>
        internal static bool TryGetMapCaption(string spriteName, out string caption)
        {
            caption = null;
            if (string.IsNullOrEmpty(spriteName)) return false;
            return Db.TryGetExact("map:" + spriteName, out caption);
        }

        /// <summary>チュートリアルなど C# に直接書かれた UI 文の訳。</summary>
        internal static string TranslateUi(string text, string context)
        {
            if (string.IsNullOrEmpty(text) || JapaneseText.ContainsJapanese(text)) return text;
            if (Db.TryTranslate(text, out var ja)) return Segment(ja);
            LogMissing(text, context);
            return text;
        }
    }
}
