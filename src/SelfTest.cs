using System.Collections;
using System.IO;
using HarmonyLib;
using HighlandSongJP.Text;
using UnityEngine;

namespace HighlandSongJP
{
    /// <summary>
    /// 開発用（設定 [Debug] SelfTest = true のときだけ有効）。
    ///   F9  … 字幕表示に日本語のテスト文を順に流し、それぞれスクリーンショットを保存する
    ///   F11 … ゲーム内のスクリーンショットを保存する（全画面でも撮れる）
    ///   F6  … 「強くなってきた！」の通知を表示する（体力の上限が上がったときの通知。表示だけで体力は変わらない）
    /// 画像はプラグインフォルダの selftest_*.png / shot_*.png に保存される。
    /// </summary>
    internal class SelfTest : MonoBehaviour
    {
        static readonly string[] Samples =
        {
            // 辞書に載っている英文（ProcessText で訳される）
            "These hills are awash with stories, Moira...",
            "Moira, is that you danglin' yer legs oot that windae again?",
            // 斜体記号を含む文
            "_Dear Uncle H..._",
            // 長めの日本語（手動区切りなし → 自動分割）
            "これは字幕の表示テストです。日本語の文が文節ごとに区切られ、行の長さがそろうように自然な位置で折り返されるかを確認します。",
            // 未訳の英文（元の処理のまま表示されること）
            "This line has no translation yet, so it should appear in English as usual.",
        };

        bool _running;
        int _shot;

        void Start() => Plugin.Log.LogInfo("[SelfTest] 有効: F9 = 字幕テスト, F11 = スクリーンショット");

        void Update()
        {
            if (Input.GetKeyDown(KeyCode.F11))
            {
                string path = Path.Combine(Plugin.PluginDir, $"shot_{_shot++:00}.png");
                ScreenCapture.CaptureScreenshot(path);
                Plugin.Log.LogInfo("[SelfTest] スクリーンショット: " + path);
            }
            if (Input.GetKeyDown(KeyCode.F9) && !_running)
            {
                StartCoroutine(Run());
            }
            if (Input.GetKeyDown(KeyCode.F6))
            {
                // 体力の上限が上がったときの通知を表示だけする（体力そのものは変わらない）
                var n = MonoSingleton<Notifications>.instance;
                if (n != null)
                {
                    n.NotifyStaminaIncrease(0);
                    Plugin.Log.LogInfo("[SelfTest] 体力の通知を表示");
                }
            }
        }

        IEnumerator Run()
        {
            _running = true;
            var np = NarrativePresenter.instance;
            var proto = np != null ? AccessTools.Field(typeof(NarrativePresenter), "_subtitleProto").GetValue(np) as Prototype : null;
            var subtitles = np != null ? AccessTools.Field(typeof(NarrativePresenter), "_subtitlesLayout").GetValue(np) as SLayout : null;
            if (proto == null)
            {
                Plugin.Log.LogWarning("[SelfTest] 字幕プロトタイプが見つかりません");
                _running = false;
                yield break;
            }
            if (subtitles != null) subtitles.groupAlpha = 1f;

            for (int i = 0; i < Samples.Length; i++)
            {
                string processed = InkStylingUtility.ProcessText(Samples[i]);
                string styled = InkStylingUtility.ParseStyling(processed, true, "#FF1800");
                string display = i == 0 ? "HAMISH: " + styled : styled;
                Plugin.Log.LogInfo($"[SelfTest] {i}: 入力={Samples[i]} / 表示={Visualize(display)}");
                Plugin.Log.LogInfo($"[SelfTest] {i}: 疲労・寒さ時={Visualize(InkStylingUtility.ExhaustifyDialogueText(styled, true, false, true))}");

                AnimatedTextView view = null;
                try
                {
                    view = proto.Instantiate<AnimatedTextView>();
                    view.Setup(display, np.settings.subtitleWithoutAudioTiming);
                    view.layout.y = np.settings.subtitlesDefaultY;
                    view.layout.centerX = 0.5f * view.layout.parentRect.width;
                    Plugin.Log.LogInfo($"[SelfTest] {i}: 語数={view.wordCount} サイズ={view.layout.size}");
                }
                catch (System.Exception e)
                {
                    Plugin.Log.LogError("[SelfTest] 表示に失敗: " + e);
                }
                yield return new WaitForSecondsRealtime(4.5f);
                ScreenCapture.CaptureScreenshot(Path.Combine(Plugin.PluginDir, $"selftest_{i}.png"));
                yield return new WaitForSecondsRealtime(1f);
                if (view != null) view.ReturnToPool(true);
                yield return new WaitForSecondsRealtime(1.5f);
            }
            // 台詞の吹き出し（字幕より最大幅が狭い）
            var moira = StoryCharacter.WithName("MOIRA");
            int[] bubbleSamples = { 1, 3 };
            for (int b = 0; b < bubbleSamples.Length; b++)
            {
                string styled = InkStylingUtility.ParseStyling(InkStylingUtility.ProcessText(Samples[bubbleSamples[b]]), true, "#FF1800");
                DialogueBubbleView bubble = null;
                try
                {
                    bubble = np.dialogueBubbleProto.Instantiate<DialogueBubbleView>();
                    if (moira != null)
                    {
                        bubble.Setup(moira, styled);
                    }
                    else
                    {
                        bubble.animTextView.Setup(styled, np.settings.textReadSettings);
                        var l = bubble.GetComponent<SLayout>();
                        l.center = 0.5f * new Vector2(l.parentRect.width, l.parentRect.height);
                    }
                    bubble.debugNeverEnd = true;
                    Plugin.Log.LogInfo($"[SelfTest] 吹き出し{b}: MOIRA={(moira != null)} 語数={bubble.animTextView.wordCount} サイズ={bubble.animTextView.layout.size}");
                }
                catch (System.Exception e)
                {
                    Plugin.Log.LogError("[SelfTest] 吹き出しの表示に失敗: " + e);
                }
                yield return new WaitForSecondsRealtime(4.5f);
                ScreenCapture.CaptureScreenshot(Path.Combine(Plugin.PluginDir, $"selftest_bubble_{b}.png"));
                yield return new WaitForSecondsRealtime(1f);
                if (bubble != null) bubble.HideAndMarkForDestroy();
                yield return new WaitForSecondsRealtime(1.5f);
            }

            Plugin.Log.LogInfo("[SelfTest] 完了");
            _running = false;
        }

        static string Visualize(string s) => s?.Replace(JapaneseText.ZWSP, '|');
    }
}
