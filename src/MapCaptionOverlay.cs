using System;
using System.Collections.Generic;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace HighlandSongJP
{
    /// <summary>
    /// 地図・リーフレットの画像（英文が絵に描きこまれている）に、日本語訳の字幕パネルを添える。
    ///   - 地図を手に入れたとき・山頂で地図を広げたとき: 画像の横（左）にパネルを出す
    ///   - 日誌の「地図」で「近くで見る」をしたとき: 拡大された左右の地図それぞれの下部にパネルを重ねる
    /// 訳は翻訳ファイルの「map:スプライト名&lt;TAB&gt;訳」（translations/map_captions.txt）から引く。
    /// F8（設定で変更可）で表示・非表示を切り替えられる。
    /// </summary>
    internal class MapCaptionOverlay : MonoBehaviour
    {
        static readonly AccessTools.FieldRef<MapsViewController, List<Map>> GetMapQueue =
            AccessTools.FieldRefAccess<MapsViewController, List<Map>>("_getMapQueue");
        static readonly AccessTools.FieldRef<MapsViewController, Prototype> MapViewPrototype =
            AccessTools.FieldRefAccess<MapsViewController, Prototype>("_mapViewPrototype");
        static readonly AccessTools.FieldRef<JournalController, Prototype> ZoomedMapPrototype =
            AccessTools.FieldRefAccess<JournalController, Prototype>("_mapPrototypeForZooming");

        // Side: 地図の左 / OverBottom: 地図の下部に重ねる / BottomBar: 画面下の黒帯の中（山頂で地図を見比べるとき、景色を隠さない）
        enum Placement { Side, OverBottom, BottomBar }

        struct Target
        {
            public string Name;
            public string Caption;
            public Rect Rect; // 画面上の地図の範囲（ピクセル、左下原点）
            public Placement Placement;
        }

        class Panel
        {
            public CanvasGroup Group;
            public RectTransform Rect;
            public TextMeshProUGUI Text;
            public string Shown;
            public Placement ShownPlacement;
        }

        Canvas _canvas;
        readonly List<Panel> _panels = new List<Panel>();
        readonly List<Target> _targets = new List<Target>();
        readonly Vector3[] _corners = new Vector3[4];
        bool _enabled = true;
        bool _failed;
        int _debugIndex = -1; // SelfTest 時の F7：持っている地図の字幕を順に表示する
        bool _debugBar;       // SelfTest 時の Ctrl+F7：黒帯の中に出す表示に切り替える
        readonly HashSet<string> _logged = new HashSet<string>();

        void Start()
        {
            _enabled = Plugin.CfgMapCaptions.Value;
        }

        void LateUpdate()
        {
            if (Plugin.CfgMapCaptionToggleKey.Value.IsDown()) _enabled = !_enabled;
            if (Plugin.CfgSelfTest.Value && Input.GetKeyDown(KeyCode.F7))
            {
                if (Input.GetKey(KeyCode.LeftControl)) _debugBar = !_debugBar; // 山頂の黒帯の中に出す表示を試す
                else _debugIndex = Input.GetKey(KeyCode.LeftShift) ? -1 : _debugIndex + 1;
            }

            _targets.Clear();
            if (_enabled && !_failed && FontManager.JapaneseFont != null)
            {
                try
                {
                    if (_debugIndex >= 0) AddDebugTarget();
                    else FindTargets();
                }
                catch (Exception e)
                {
                    Plugin.Log.LogWarning("地図の字幕の判定に失敗（以後は表示しません）: " + e);
                    _failed = true; // 毎フレーム例外を出さないよう止める
                    _targets.Clear();
                }
            }

            if (_targets.Count > 0) EnsureCanvas();
            for (int i = 0; i < Math.Max(_targets.Count, _panels.Count); i++)
            {
                if (i < _targets.Count)
                {
                    var p = GetPanel(i);
                    var t = _targets[i];
                    if (!ReferenceEquals(p.Shown, t.Caption) || p.ShownPlacement != t.Placement)
                    {
                        // 黒帯の中では高さが足りないので、改行をつないで 1 段落にする
                        p.Text.text = t.Placement == Placement.BottomBar
                            ? t.Caption.Replace("\n\n", "　").Replace("\n", "　")
                            : t.Caption;
                        p.Shown = t.Caption;
                        p.ShownPlacement = t.Placement;
                    }
                    Layout(p, t);
                    p.Group.alpha = Mathf.MoveTowards(p.Group.alpha, 1f, Time.unscaledDeltaTime * 4f);
                    if (_logged.Add(t.Name)) Plugin.Log.LogInfo("地図の字幕を表示: " + t.Name);
                }
                else if (i < _panels.Count)
                {
                    _panels[i].Group.alpha = Mathf.MoveTowards(_panels[i].Group.alpha, 0f, Time.unscaledDeltaTime * 6f);
                }
            }
        }

        // ---------------------------------------------------------------- どの地図が見えているか

        void FindTargets()
        {
            if (PhotoMode.visible) return;

            var journal = MonoSingleton<JournalController>.instance;
            if (journal != null && journal.visible)
            {
                if (journal.mapZoomingActive) FindJournalZoomedMaps(journal);
                return;
            }

            var mvc = MonoSingleton<MapsViewController>.instance;
            if (mvc == null) return;
            Map target = null;
            if (mvc.gettingMaps)
            {
                var q = GetMapQueue(mvc);
                if (q != null && q.Count > 0) target = q[0];
            }
            else if (mvc.maximised && mvc.maximisedNorm > 0.9f)
            {
                target = mvc.selectedMap;
            }
            if (target == null || target.sprite == null) return;
            if (!Translator.TryGetMapCaption(target.sprite.name, out var caption)) return;

            // 表示中の MapView（地図の絵）を探す。同じ地図が複数あれば手前（後ろの兄弟）を使う
            var proto = MapViewPrototype(mvc);
            var container = proto != null ? proto.transform.parent : null;
            if (container == null) return;
            for (int i = container.childCount - 1; i >= 0; i--)
            {
                var child = container.GetChild(i);
                if (!child.gameObject.activeInHierarchy) continue;
                var v = child.GetComponent<MapView>();
                if (v == null || v.map != target || v.layout.groupAlpha < 0.5f) continue;
                var t = new Target { Name = target.sprite.name, Caption = caption, Rect = ScreenRect((RectTransform)v.transform), Placement = Placement.Side };
                // 山頂で地図を広げているとき（黒帯あり）は、景色に「？」の印を合わせるので景色を隠さない
                if (!mvc.gettingMaps && TryGetBottomBar(out var bar))
                {
                    t.Rect = bar;
                    t.Placement = Placement.BottomBar;
                }
                _targets.Add(t);
                return;
            }
        }

        /// <summary>日誌の「近くで見る」で拡大された左右の地図。</summary>
        void FindJournalZoomedMaps(JournalController journal)
        {
            var proto = ZoomedMapPrototype(journal);
            var container = proto != null ? proto.transform.parent : null;
            if (container == null) return;
            for (int i = 0; i < container.childCount; i++)
            {
                var child = container.GetChild(i);
                if (!child.gameObject.activeInHierarchy || child == proto.transform) continue;
                var layout = child.GetComponent<SLayout>();
                if (layout == null || layout.groupAlpha < 0.5f) continue;
                var image = layout.image;
                if (image == null || image.sprite == null) continue;
                string name = image.sprite.name;
                if (!Translator.TryGetMapCaption(name, out var caption)) continue;
                _targets.Add(new Target { Name = name, Caption = caption, Rect = ScreenRect((RectTransform)child), Placement = Placement.OverBottom });
            }
            _targets.Sort((a, b) => a.Rect.center.x.CompareTo(b.Rect.center.x));
        }

        /// <summary>開発用：持っている地図を順に選び、画面右側に地図があるものとして字幕を出す。</summary>
        void AddDebugTarget()
        {
            var maps = MonoSingleton<Inventory>.instance?.maps;
            if (maps == null || maps.Count == 0) return;
            var map = maps[_debugIndex % maps.Count];
            if (map?.sprite == null) return;
            if (!Translator.TryGetMapCaption(map.sprite.name, out var caption)) caption = "(字幕なし) " + map.sprite.name;
            var rect = Rect.MinMaxRect(0.6f * Screen.width, 0.15f * Screen.height, 0.92f * Screen.width, 0.85f * Screen.height);
            var placement = Placement.Side;
            if (_debugBar)
            {
                if (!TryGetBottomBar(out rect)) rect = Rect.MinMaxRect(0f, 0f, Screen.width, 0.139f * Screen.height);
                placement = Placement.BottomBar;
            }
            _targets.Add(new Target { Name = map.sprite.name, Caption = caption, Rect = rect, Placement = placement });
        }

        /// <summary>画面下の黒帯（映画風の帯）が出ていれば、その画面上の範囲。</summary>
        bool TryGetBottomBar(out Rect bar)
        {
            bar = default;
            var bars = MonoSingleton<BlackBars>.instance;
            if (bars == null || !bars.visible || bars.bottom == null) return false;
            bar = ScreenRect((RectTransform)bars.bottom.transform);
            bar = Rect.MinMaxRect(0f, Mathf.Max(bar.yMin, 0f), Screen.width, Mathf.Min(bar.yMax, Screen.height));
            return bar.height >= 0.07f * Screen.height;
        }

        Rect ScreenRect(RectTransform rt)
        {
            rt.GetWorldCorners(_corners);
            var canvas = rt.GetComponentInParent<Canvas>();
            if (canvas != null) canvas = canvas.rootCanvas;
            Camera cam = canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            float xMin = float.MaxValue, yMin = float.MaxValue, xMax = float.MinValue, yMax = float.MinValue;
            for (int i = 0; i < 4; i++)
            {
                Vector2 p = RectTransformUtility.WorldToScreenPoint(cam, _corners[i]);
                xMin = Mathf.Min(xMin, p.x); xMax = Mathf.Max(xMax, p.x);
                yMin = Mathf.Min(yMin, p.y); yMax = Mathf.Max(yMax, p.y);
            }
            return Rect.MinMaxRect(xMin, yMin, xMax, yMax);
        }

        // ---------------------------------------------------------------- 表示

        void EnsureCanvas()
        {
            if (_canvas != null) return;
            var root = new GameObject("HighlandSongJP_MapCaption");
            DontDestroyOnLoad(root);
            _canvas = root.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 120;
        }

        Panel GetPanel(int i)
        {
            while (_panels.Count <= i)
            {
                var go = new GameObject("Panel" + _panels.Count, typeof(RectTransform), typeof(Image), typeof(CanvasGroup));
                go.transform.SetParent(_canvas.transform, false);
                var p = new Panel { Rect = (RectTransform)go.transform, Group = go.GetComponent<CanvasGroup>() };
                p.Rect.anchorMin = p.Rect.anchorMax = Vector2.zero;
                p.Rect.pivot = Vector2.zero;
                p.Group.alpha = 0f;
                p.Group.interactable = false;
                p.Group.blocksRaycasts = false;
                go.GetComponent<Image>().color = new Color(0.04f, 0.04f, 0.07f, 0.85f);
                go.GetComponent<Image>().raycastTarget = false;

                var textGo = new GameObject("Text", typeof(RectTransform));
                textGo.transform.SetParent(go.transform, false);
                p.Text = textGo.AddComponent<TextMeshProUGUI>();
                p.Text.font = FontManager.JapaneseFont;
                p.Text.color = new Color(0.96f, 0.95f, 0.9f, 1f);
                p.Text.enableWordWrapping = true;
                p.Text.richText = true;
                p.Text.alignment = TextAlignmentOptions.TopLeft;
                p.Text.raycastTarget = false;
                var trt = p.Text.rectTransform;
                trt.anchorMin = trt.anchorMax = Vector2.zero;
                trt.pivot = Vector2.zero;
                _panels.Add(p);
            }
            return _panels[i];
        }

        void Layout(Panel p, Target t)
        {
            float W = Screen.width, H = Screen.height;
            float margin = 0.025f * H;
            float pad = 0.018f * H;
            Rect map = t.Rect;

            float scale = Plugin.CfgMapCaptionScale.Value;
            p.Text.lineSpacing = 6f;

            if (t.Placement == Placement.BottomBar)
            {
                // 画面下の黒帯の中。右下の「先へ！」ボタンを避け、収まらなければ文字を小さくする
                float m = 0.008f * H, padX = 0.012f * H;
                float bx = 0.03f * W, bw = 0.80f * W - bx;
                float bh = Mathf.Max(map.height - 2f * m, 0.05f * H);
                p.Text.enableAutoSizing = true;
                p.Text.fontSizeMax = H * 0.021f * scale;
                p.Text.fontSizeMin = H * 0.013f * scale;
                p.Text.lineSpacing = 0f;
                p.Rect.anchoredPosition = new Vector2(bx, map.yMin + m);
                p.Rect.sizeDelta = new Vector2(bw, bh);
                var brt = p.Text.rectTransform;
                brt.anchoredPosition = new Vector2(padX, m);
                brt.sizeDelta = new Vector2(bw - 2f * padX, bh - 2f * m);
                return;
            }
            p.Text.enableAutoSizing = false;
            p.Text.fontSize = H * 0.023f * scale;

            float x, width;
            bool atBottom = false;
            if (t.Placement == Placement.OverBottom)
            {
                // 拡大された地図の下部に重ねる（画面からはみ出た部分は除く）
                float left = Mathf.Max(map.xMin, margin), right = Mathf.Min(map.xMax, W - margin);
                width = Mathf.Max(0.25f * W, (right - left) * 0.94f);
                x = Mathf.Clamp((left + right - width) * 0.5f, margin, W - margin - width);
                atBottom = true;
            }
            else
            {
                // 地図の左に置く（左に場所が無ければ右、それも無ければ画面下）
                float leftLimit = 0.065f * W; // 左端の体力ゲージや時計を避ける
                float maxWidth = 0.36f * W, minWidth = 0.2f * W;
                float leftSpace = map.xMin - margin - leftLimit;
                float rightSpace = W - map.xMax - 2f * margin;
                if (leftSpace >= minWidth) { width = Mathf.Min(maxWidth, leftSpace); x = leftLimit; }
                else if (rightSpace >= minWidth) { width = Mathf.Min(maxWidth, rightSpace); x = map.xMax + margin; }
                else { width = Mathf.Min(0.6f * W, W - 2f * margin); x = (W - width) * 0.5f; atBottom = true; }
            }

            float textWidth = width - 2f * pad;
            float textHeight = p.Text.GetPreferredValues(p.Text.text, textWidth, 0f).y;
            float height = Mathf.Min(textHeight + 2f * pad, H - 2f * margin);
            float y;
            if (atBottom)
                y = (t.Placement == Placement.OverBottom ? Mathf.Max(map.yMin, 0f) : 0f) + margin;
            else
                y = Mathf.Clamp(map.center.y - height * 0.5f, margin, H - margin - height);
            y = Mathf.Clamp(y, margin, H - margin - height);

            p.Rect.anchoredPosition = new Vector2(x, y);
            p.Rect.sizeDelta = new Vector2(width, height);
            var trt = p.Text.rectTransform;
            trt.anchoredPosition = new Vector2(pad, pad);
            trt.sizeDelta = new Vector2(textWidth, height - 2f * pad);
        }
    }
}
