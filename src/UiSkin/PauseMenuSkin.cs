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
            string rml, css;
            PauseMenuDocument.Build(iconDir, _family, out rml, out css);
            _view.LoadDocument(rml, css);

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
    }
}
