using System;
using System.IO;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.UI;

namespace CuRmlGUI.UiSkin
{
    /// <summary>
    /// 暂停菜单替代（布局来自 Prefab 静态数据，不运行时读取）：
    ///   Image 600×600、Text 555.72×197.04（居中）
    ///   Return 120×120 @ (-240,-349)、Suicide 120×120 @ (0,-421.2)、Settings 120×120 @ (240,-349)
    /// 全部以 Canvas 中心为锚点（Prefab 实测）。RmlUi 按这些固定值绘制玻璃；
    /// 按钮点击代理回 PauseHandler 对应按钮的 onClick。
    /// </summary>
    public sealed class PauseMenuSkin : MonoBehaviour
    {
        public ManualLogSource Log;

        private WebGuiView _view;
        private bool _loaded;
        private string _family = "Liberation Sans";
        private int _w, _h;

        private void Update()
        {
            var ph = global::PauseHandler.main;
            if (ph == null || !ph.isPaused) return;

            if (!_loaded) Init();
            if (_view == null) return;

            int w = Mathf.Max(1, Screen.width), h = Mathf.Max(1, Screen.height);
            if (w != _w || h != _h) { _w = w; _h = h; _view.SetSize(w, h, UiScale()); }

            HideNative(ph);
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
            _view.LoadDocument(Rml, LiquidGlassTheme.Css + Css.Replace("__FAMILY__", _family));
            _loaded = true;
            Log?.LogInfo("[CuRmlGUI] Pause menu replaced (layout from Prefab).");
        }

        /// <summary>只隐藏原生暂停菜单的绘制（针对 pauseContainer，不扫描）。</summary>
        private static void HideNative(global::PauseHandler ph)
        {
            var root = ph.pauseContainer;
            if (root == null) return;
            var crs = root.GetComponentsInChildren<CanvasRenderer>(true);
            for (int i = 0; i < crs.Length; i++) crs[i].cull = true;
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

        /// <summary>Canvas 的运行时 UI 缩放（PlayerCamera.uiScale）；布局用 UI 单位，dpiScale 抵消它。</summary>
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

        // 布局全部来自 Prefab（单位：Canvas ui），用 50% + margin 以中心为锚点。
        // 注意：RmlUi 的 top 向下为正；Unity anchoredPosition.y 向上为正，故取负后再减去半高。
        private const string Rml = @"
<rml>
<head></head>
<body>
  <div id=""pr"">
    <div id=""panel""></div>
    <div id=""ptext"">PAUSED</div>
    <button id=""return"" class=""pb""></button>
    <button id=""suicide"" class=""pb""></button>
    <button id=""settings"" class=""pb""></button>
  </div>
</body>
</rml>";

        private const string Css = @"
body { width: 100%; height: 100%; font-family: __FAMILY__; color: #ffffff; background-color: rgba(0,0,0,0.35); }
#pr { position: absolute; left: 0; top: 0; width: 100%; height: 100%; }
#panel { position: absolute; left: 50%; top: 50%; width: 600px; height: 600px; margin-left: -300px; margin-top: -300px;
  border-radius: 50%; background-color: rgba(255,255,255,0.08);
  box-shadow: inset 0 1px 1px rgba(255,255,255,0.45), inset 0 -2px 4px rgba(0,0,0,0.25); }
#ptext { position: absolute; left: 50%; top: 50%; width: 555.72px; height: 197.04px; margin-left: -277.86px; margin-top: -98.52px;
  min-height: 60px; text-align: center; font-size: 22px; color: #ffffff; }
.pb { position: absolute; width: 120px; height: 120px; border-radius: 50%;
  background-color: rgba(255,255,255,0.12);
  border-width: 1px; border-color: rgba(255,255,255,0.35);
  box-shadow: inset 0 1px 1px rgba(255,255,255,0.45), inset 0 -2px 3px rgba(0,0,0,0.20); }
#return  { left: 50%; top: 50%; margin-left: -300px;  margin-top: 289px; }
#suicide { left: 50%; top: 50%; margin-left: -60px;   margin-top: 361px; }
#settings{ left: 50%; top: 50%; margin-left: 180px;   margin-top: 289px; }
";
    }
}
