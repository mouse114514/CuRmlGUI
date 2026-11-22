using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using BepInEx.Logging;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CuRmlGUI.UiSkin
{
    /// <summary>
    /// 暂停菜单替代：读取原生 <see cref="PauseHandler.buttons"/> 的实时矩形（含 scale 形变），
    /// 按完全相同的屏幕位置/大小生成 RmlUi 玻璃按钮，点击代理回各按钮的 <c>Button.onClick</c>；
    /// 只 cull 这些按钮的绘制，背景/标题/退出图标等原生部分保留。
    /// </summary>
    public sealed class PauseMenuSkin : MonoBehaviour
    {
        public ManualLogSource Log;

        private WebGuiView _view;
        private bool _loaded;
        private string _family = "Liberation Sans";
        private int _w, _h;
        private string _sig = "";
        private readonly Dictionary<string, Button> _map = new Dictionary<string, Button>();

        private void Update()
        {
            var ph = global::PauseHandler.main;
            if (ph == null || !ph.isPaused) return;

            if (!_loaded) Init();
            if (_view == null) return;

            int w = Mathf.Max(1, Screen.width), h = Mathf.Max(1, Screen.height);
            if (w != _w || h != _h) { _w = w; _h = h; _view.SetSize(w, h); }

            Rebuild(ph);
            try { _view.Update(); ForwardMouse(); } catch (Exception e) { Log?.LogError("[CuRmlGUI] PauseMenSkin: " + e); }
        }

        private void OnGUI()
        {
            if (_view == null) return;
            var ph = global::PauseHandler.main;
            if (ph == null || !ph.isPaused) return;
            _view.PresentOnGui();
        }

        private void Init()
        {
            _w = Mathf.Max(1, Screen.width);
            _h = Mathf.Max(1, Screen.height);
            _view = new WebGuiView(_w, _h);
            LoadFonts();
            _view.ElementEvent += OnElement;
            _loaded = true;
            Log?.LogInfo("[CuRmlGUI] Pause menu buttons skinned via RmlUi (layout mirrored).");
        }

        private void Rebuild(global::PauseHandler ph)
        {
            var canvas = global::PlayerCamera.main != null ? global::PlayerCamera.main.mainCanvas : null;
            if (canvas == null || ph.buttons == null) return;

            var sb = new StringBuilder();
            sb.Append("<rml><head></head><body><div id=\"pr\">");
            _map.Clear();
            var sig = new StringBuilder();
            int idx = 0;

            for (int i = 0; i < ph.buttons.Count; i++)
            {
                var rt = ph.buttons[i];
                if (rt == null) continue;
                var r = ScreenRect(rt, canvas);
                if (r.width < 1f || r.height < 1f) continue;

                string id = "b" + idx;
                var btn = rt.GetComponent<Button>() ?? rt.GetComponentInParent<Button>();
                if (btn != null) _map[id] = btn;

                var tmp = rt.GetComponentInChildren<TextMeshProUGUI>();
                string text = tmp != null ? tmp.text : "";
                float scale = rt.lossyScale.y;
                int fs = tmp != null ? Mathf.RoundToInt(tmp.fontSize * scale) : 18;

                sb.Append("<button id=\"").Append(id).Append("\" class=\"pb\" style=\"left:")
                  .Append(Mathf.RoundToInt(r.x)).Append("px;top:").Append(Mathf.RoundToInt(r.y))
                  .Append("px;width:").Append(Mathf.RoundToInt(r.width)).Append("px;height:")
                  .Append(Mathf.RoundToInt(r.height)).Append("px;font-size:").Append(fs).Append("px;\">")
                  .Append(Escape(text)).Append("</button>");

                sig.Append(id).Append(Mathf.RoundToInt(r.x)).Append(',').Append(Mathf.RoundToInt(r.y)).Append(',')
                   .Append(Mathf.RoundToInt(r.width)).Append(',').Append(Mathf.RoundToInt(r.height)).Append(';');

                // 只 cull 这个按钮的原生绘制（背景/标题/退出图标等不动）
                foreach (var cr in rt.GetComponentsInChildren<CanvasRenderer>(true)) cr.cull = true;
                idx++;
            }

            sb.Append("</div></body></rml>");
            if (sig.ToString() == _sig) return;
            _sig = sig.ToString();
            _view.LoadDocument(sb.ToString(), LiquidGlassTheme.Css + Css.Replace("__FAMILY__", _family));
        }

        /// <summary>RectTransform 的屏幕像素矩形（左上原点，已含 scale 形变）。</summary>
        private static Rect ScreenRect(RectTransform rt, Canvas canvas)
        {
            var c = new Vector3[4];
            rt.GetWorldCorners(c);
            var cam = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            Vector2 a = RectTransformUtility.WorldToScreenPoint(cam, c[0]);
            Vector2 b = RectTransformUtility.WorldToScreenPoint(cam, c[2]);
            float x = Mathf.Min(a.x, b.x);
            float top = Screen.height - Mathf.Max(a.y, b.y);
            return new Rect(x, top, Mathf.Abs(b.x - a.x), Mathf.Abs(b.y - a.y));
        }

        private void OnElement(string type, string id)
        {
            if (type != "click") return;
            if (_map.TryGetValue(id, out var btn) && btn != null)
            {
                try { btn.onClick.Invoke(); }
                catch (Exception e) { Log?.LogError("[CuRmlGUI] pause click '" + id + "': " + e); }
            }
        }

        private void ForwardMouse()
        {
            Vector3 mp = Input.mousePosition;
            float x = mp.x, y = Screen.height - mp.y;
            _view.MouseMove(x, y);
            for (int b = 0; b <= 2; b++)
            {
                if (Input.GetMouseButtonDown(b)) _view.MouseDown(x, y, b);
                if (Input.GetMouseButtonUp(b)) _view.MouseUp(x, y, b);
            }
        }

        private void LoadFonts()
        {
            string dir = Path.GetDirectoryName(typeof(PauseMenuSkin).Assembly.Location);
            string latin = Path.Combine(dir, "assets", "fonts", "curmlgui-latin.ttf");
            string cjk = Path.Combine(dir, "assets", "fonts", "curmlgui-cjk.otf");
            if (File.Exists(latin) && _view.LoadFont(latin)) _family = "Liberation Sans";
            if (File.Exists(cjk)) _view.LoadFont(cjk);
        }

        private static string Escape(string s) =>
            (s ?? "").Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

        private const string Css = @"
body { width: 100%; height: 100%; font-family: __FAMILY__; color: #ffffff; }
#pr { position: absolute; left: 0; top: 0; width: 100%; height: 100%; }
.pb { position: absolute; text-align: center; }
";
    }
}
