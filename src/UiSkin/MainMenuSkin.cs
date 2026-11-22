using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.UI;

namespace CuRmlGUI.UiSkin
{
    /// <summary>
    /// 主菜单按钮的 RmlUi 重绘原型：扫描 <see cref="AdaptiveButton"/>（Play/Quit/Settings/Tutorial/Credits），
    /// 按它们在屏幕上的实时矩形生成 RmlUi 玻璃按钮，并把点击代理回原生 <c>Clicked()</c>，
    /// 最后 cull 掉原生按钮的绘制（交互逻辑仍是原生的）。
    ///
    /// 说明：验证「扫描原生 → 生成 RML → 点击代理」这条路径；不是最终的全量方案。
    /// </summary>
    public sealed class MainMenuSkin : MonoBehaviour
    {
        public ManualLogSource Log;

        private WebGuiView _view;
        private float _nextScan;
        private string _sig = "";
        private readonly Dictionary<string, global::AdaptiveButton> _map = new Dictionary<string, global::AdaptiveButton>();
        private readonly List<CanvasRenderer> _hidden = new List<CanvasRenderer>();
        private string _family = "Liberation Sans";

        private void Update()
        {
            var pre = global::PreRunScript.instance;
            if (pre == null)
            {
                if (_view != null) { try { _view.Dispose(); } catch { } _view = null; _sig = ""; _map.Clear(); _hidden.Clear(); }
                return;
            }
            if (_view == null) Init();

            if (Time.unscaledTime >= _nextScan)
            {
                _nextScan = Time.unscaledTime + 0.5f;
                try { Rebuild(pre); } catch (Exception e) { Log?.LogError("[CuRmlGUI] MainMenuSkin: " + e); }
            }

            try { _view.Update(); ForwardMouse(); } catch { }
        }

        private void Init()
        {
            _view = new WebGuiView(Mathf.Max(1, Screen.width), Mathf.Max(1, Screen.height));
            LoadFonts();
            _view.ElementEvent += OnElement;
            Log?.LogInfo("[CuRmlGUI] MainMenuSkin active (RmlUi buttons over native interaction).");
        }

        private void Rebuild(global::PreRunScript pre)
        {
            if (pre.mainCanvas == null) return;
            var canvas = pre.mainCanvas;
            var buttons = UnityEngine.Object.FindObjectsOfType<global::AdaptiveButton>();
            if (buttons == null || buttons.Length == 0) return;

            var sb = new StringBuilder();
            sb.Append("<rml><head></head><body><div id=\"mm\">");
            _map.Clear();

            var sig = new StringBuilder();
            foreach (var b in buttons)
            {
                if (b == null) continue;
                var cr = b.GetComponent<RectTransform>();
                if (cr == null) continue;
                var r = ScreenRect(cr, canvas);
                if (r.width < 1f || r.height < 1f) continue;

                string id = "ab" + b.GetInstanceID();
                _map[id] = b;
                sig.Append(id).Append(Mathf.RoundToInt(r.x)).Append(',').Append(Mathf.RoundToInt(r.y))
                   .Append(',').Append(Mathf.RoundToInt(r.width)).Append(',').Append(Mathf.RoundToInt(r.height)).Append(';');

                string text = b.text != null ? b.text.text : "";
                int fs = b.text != null ? Mathf.RoundToInt(b.text.fontSize) : 24;
                sb.Append("<button id=\"").Append(id).Append("\" class=\"mm-btn\" style=\"left:")
                  .Append(Mathf.RoundToInt(r.x)).Append("px;top:").Append(Mathf.RoundToInt(r.y))
                  .Append("px;width:").Append(Mathf.RoundToInt(r.width)).Append("px;height:")
                  .Append(Mathf.RoundToInt(r.height)).Append("px;font-size:").Append(fs).Append("px;\">")
                  .Append(Escape(text)).Append("</button>");
            }
            sb.Append("</div></body></rml>");

            if (sig.ToString() == _sig) return;
            _sig = sig.ToString();

            _view.SetSize(Mathf.Max(1, Screen.width), Mathf.Max(1, Screen.height));
            _view.LoadDocument(sb.ToString(), LiquidGlassTheme.Css + SkinCss.Replace("__FAMILY__", _family));

            HideNative(buttons);
        }

        private void HideNative(global::AdaptiveButton[] buttons)
        {
            _hidden.Clear();
            foreach (var b in buttons)
            {
                if (b == null) continue;
                foreach (var cr in b.GetComponentsInChildren<CanvasRenderer>(true))
                {
                    cr.cull = true;
                    _hidden.Add(cr);
                }
            }
        }

        private static Rect ScreenRect(RectTransform rt, Canvas canvas)
        {
            var c = new Vector3[4];
            rt.GetWorldCorners(c);
            var cam = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            Vector2 a = RectTransformUtility.WorldToScreenPoint(cam, c[0]);
            Vector2 b = RectTransformUtility.WorldToScreenPoint(cam, c[2]);
            float x = Mathf.Min(a.x, b.x);
            float y0 = Mathf.Min(a.y, b.y);
            float w = Mathf.Abs(b.x - a.x);
            float h = Mathf.Abs(b.y - a.y);
            return new Rect(x, Screen.height - (y0 + h), w, h); // RmlUi 左上原点
        }

        private void OnElement(string type, string id)
        {
            if (type != "click") return;
            if (!_map.TryGetValue(id, out var b) || b == null) return;
            var m = typeof(global::AdaptiveButton).GetMethod("Clicked", BindingFlags.NonPublic | BindingFlags.Instance);
            try { m?.Invoke(b, null); } catch (Exception e) { Log?.LogError("[CuRmlGUI] button click: " + e); }
        }

        private void ForwardMouse()
        {
            Vector3 mp = Input.mousePosition;
            float x = mp.x, y = Screen.height - mp.y;
            _view.MouseMove(x, y);
            for (int i = 0; i <= 2; i++)
            {
                if (Input.GetMouseButtonDown(i)) _view.MouseDown(x, y, i);
                if (Input.GetMouseButtonUp(i)) _view.MouseUp(x, y, i);
            }
        }

        private void OnGUI()
        {
            if (_view == null) return;
            _view.PresentOnGui();
        }

        private void LoadFonts()
        {
            string dir = Path.GetDirectoryName(typeof(MainMenuSkin).Assembly.Location);
            string latin = Path.Combine(dir, "assets", "fonts", "curmlgui-latin.ttf");
            string cjk = Path.Combine(dir, "assets", "fonts", "curmlgui-cjk.otf");
            if (File.Exists(latin) && _view.LoadFont(latin)) _family = "Liberation Sans";
            if (File.Exists(cjk)) _view.LoadFont(cjk);
        }

        private static string Escape(string s) =>
            (s ?? "").Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

        private const string SkinCss = @"
body { width: 100%; height: 100%; font-family: __FAMILY__; color: #ffffff; }
#mm { position: absolute; left: 0; top: 0; width: 100%; height: 100%; }
.mm-btn { position: absolute; text-align: center; }
";
    }
}
