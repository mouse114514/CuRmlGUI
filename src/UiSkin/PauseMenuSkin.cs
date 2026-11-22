using System;
using System.IO;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.UI;

namespace CuRmlGUI.UiSkin
{
    /// <summary>
    /// 暂停菜单替代（规范 CuRmlGUI API + 纯 RML/CSS）：
    ///   view.LoadDocument(rml, LiquidGlassTheme.Css + 本菜单 CSS)  ← 纯网页
    ///   view.EnableGpuGlass([...]).CornerRadius = 300               ← 库自带的 GPU 磨砂玻璃
    ///   输入用 view.MouseDown/Up，渲染用 view.Update/PresentOnGui，事件用 view.ElementEvent
    /// 布局来自 Prefab（Image 600×600、Text 555.72×197.04、三按钮 120×120 @ 对应位置），
    /// 圆形靠 CSS border-radius + GPU glass 的圆角/clamp。原生 pauseContainer 仅隐藏绘制。
    /// </summary>
    public sealed class PauseMenuSkin : MonoBehaviour
    {
        public ManualLogSource Log;

        private WebGuiView _view;
        private bool _loaded;
        private string _family = "Liberation Sans";
        private int _w, _h;
        private string _lastText = "";

        private void Update()
        {
            var ph = global::PauseHandler.main;
            if (ph == null || !ph.isPaused) return;

            if (!_loaded) Init();
            if (_view == null) return;

            int w = Mathf.Max(1, Screen.width), h = Mathf.Max(1, Screen.height);
            if (w != _w || h != _h) { _w = w; _h = h; _view.SetSize(w, h, UiScale()); }

            HideNative(ph);
            UpdateText(ph);
            try { _view.Update(); ForwardMouse(); } catch (Exception e) { Log?.LogError("[CuRmlGUI] PauseMenuSkin: " + e); }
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
            _view = new WebGuiView(_w, _h, UiScale());
            LoadFonts();
            _view.ElementEvent += OnElement;
            string iconDir = Path.Combine(Path.GetDirectoryName(typeof(PauseMenuSkin).Assembly.Location), "assets", "icons").Replace("\\", "/");
            string css = Css.Replace("__FAMILY__", _family)
                .Replace("__ICON_RETURN__", iconDir + "/icon_return.png")
                .Replace("__ICON_EXIT__", iconDir + "/icon_exit.png")
                .Replace("__ICON_SETTINGS__", iconDir + "/icon_settings.png");
            _view.LoadDocument(Rml, LiquidGlassTheme.Css + css);

            // 库自带的 GPU 液态玻璃（磨砂 + 圆角网格）。CornerRadius=300：600×600→300(圆)，120×120→60(圆，clamp)。
            var glass = _view.EnableGpuGlass(new[] { "panel", "return", "suicide", "settings" });
            glass.CornerRadius = 300;
            Log?.LogInfo("[CuRmlGUI] icons: return=" + File.Exists(iconDir + "/icon_return.png")
                + " exit=" + File.Exists(iconDir + "/icon_exit.png")
                + " settings=" + File.Exists(iconDir + "/icon_settings.png"));

            _loaded = true;
            Log?.LogInfo("[CuRmlGUI] Pause menu replaced (WebGuiView.LoadDocument + EnableGpuGlass).");
        }

        /// <summary>只隐藏原生暂停菜单的绘制（针对 pauseContainer，不扫描）。</summary>
        private static void HideNative(global::PauseHandler ph)
        {
            var root = ph.pauseContainer;
            if (root == null) return;
            var crs = root.GetComponentsInChildren<CanvasRenderer>(true);
            for (int i = 0; i < crs.Length; i++) crs[i].cull = true;
        }

        /// <summary>文字直接取原版 pauseText（运行时动态语录），不写死。</summary>
        private void UpdateText(global::PauseHandler ph)
        {
            if (_view == null || ph.pauseText == null) return;
            string t = ph.pauseText.text ?? "";
            if (t == _lastText) return;
            _lastText = t;
            _view.SetElementText("ptext", t);
        }

        private void OnElement(string type, string id)
        {
            if (type != "click") return;
            var ph = global::PauseHandler.main;
            if (ph == null || ph.buttons == null) return;

            int idx = id == "return" ? 0 : id == "suicide" ? 1 : id == "settings" ? 2 : -1;
            if (idx < 0 || idx >= ph.buttons.Count) return;

            var rt = ph.buttons[idx];
            var btn = rt != null ? (rt.GetComponent<Button>() ?? rt.GetComponentInParent<Button>()) : null;
            try { btn?.onClick.Invoke(); }
            catch (Exception e) { Log?.LogError("[CuRmlGUI] pause click '" + id + "': " + e); }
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

        private static float UiScale()
        {
            try { return global::PlayerCamera.main != null ? global::PlayerCamera.uiScale : 1f; }
            catch { return 1f; }
        }

        private void LoadFonts()
        {
            string dir = Path.GetDirectoryName(typeof(PauseMenuSkin).Assembly.Location);
            string latin = Path.Combine(dir, "assets", "fonts", "curmlgui-latin.ttf");
            string cjk = Path.Combine(dir, "assets", "fonts", "curmlgui-cjk.otf");
            if (File.Exists(latin) && _view.LoadFont(latin)) _family = "Liberation Sans";
            if (File.Exists(cjk)) _view.LoadFont(cjk);
        }

        // 布局全部来自 Prefab（Canvas UI 单位，50% + margin 以中心为锚点）。
        private const string Rml = @"
<rml>
<head></head>
<body>
  <div id=""pr"">
    <div id=""panel"" class=""card""></div>
    <div id=""ptext"">PAUSED</div>
    <button id=""return"" class=""lg-button pb""></button>
    <button id=""suicide"" class=""lg-button pb""></button>
    <button id=""settings"" class=""lg-button pb""></button>
  </div>
</body>
</rml>";

        private const string Css = @"
body { width: 100%; height: 100%; font-family: __FAMILY__; color: #ffffff; background-color: rgba(0,0,0,0.35); }
#pr { position: absolute; left: 0; top: 0; width: 100%; height: 100%; }
#panel { position: absolute; left: 50%; top: 50%; width: 600px; height: 600px; margin-left: -300px; margin-top: -300px; border-radius: 300px;
  box-shadow: inset 0 0 0 1px rgba(255,255,255,0.40), inset 0 1px 1px rgba(255,255,255,0.55),
              0 0 50px 14px rgba(150,190,255,0.55), 0 0 110px 22px rgba(120,160,255,0.30), 0 10px 36px rgba(0,0,0,0.60); }
#ptext { position: absolute; left: 50%; top: 50%; width: 555.72px; height: 197.04px; margin-left: -277.86px; margin-top: -98.52px;
  min-height: 60px; text-align: center; font-size: 22px; color: #ffffff; }
.pb { position: absolute; width: 120px; height: 120px; border-radius: 60px;
  box-shadow: inset 0 0 0 1px rgba(255,255,255,0.50), inset 0 1px 1px rgba(255,255,255,0.55),
              0 0 20px 6px rgba(150,190,255,0.65), 0 0 50px 12px rgba(120,160,255,0.35), 0 6px 22px rgba(0,0,0,0.60); }
#return  { left: 50%; top: 50%; margin-left: -300px;  margin-top: 289px; decorator: image(""__ICON_RETURN__"" contain); }
#suicide { left: 50%; top: 50%; margin-left: -60px;   margin-top: 361px; decorator: image(""__ICON_EXIT__"" contain); }
#settings{ left: 50%; top: 50%; margin-left: 180px;   margin-top: 289px; decorator: image(""__ICON_SETTINGS__"" contain); }
";
    }
}
