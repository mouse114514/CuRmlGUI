using System;
using System.IO;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.UI;

namespace CuRmlGUI.UiSkin
{
    /// <summary>
    /// 暂停菜单替代：针对已知的原生暂停菜单 <c>PauseHandler.main.pauseContainer</c>，
    /// 不扫描、不叠加——暂停时把它整棵渲染 cull 掉（原生交互仍在），再用预先写好的静态 RML
    /// 绘制 Liquid Glass 版暂停菜单（Resume / Settings / Quit）；按钮点击直接调原生方法。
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
            bool paused = ph != null && ph.isPaused;

            if (paused)
            {
                if (!_loaded) Init();
                if (_view == null) return;

                int w = Mathf.Max(1, Screen.width), h = Mathf.Max(1, Screen.height);
                if (w != _w || h != _h) { _w = w; _h = h; _view.SetSize(w, h); }

                // 隐藏原生暂停菜单的绘制（针对 pauseContainer，不全局扫描）。
                HideNative(ph.pauseContainer);

                try { _view.Update(); ForwardMouse(); } catch (Exception e) { Log?.LogError("[CuRmlGUI] PauseMenuSkin: " + e); }
            }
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
            _view.LoadDocument(PauseRml, LiquidGlassTheme.Css + PauseCss.Replace("__FAMILY__", _family));
            _loaded = true;
            Log?.LogInfo("[CuRmlGUI] Pause menu replaced with RmlUi Liquid Glass.");
        }

        private static void HideNative(GameObject root)
        {
            if (root == null) return;
            var crs = root.GetComponentsInChildren<CanvasRenderer>(true);
            for (int i = 0; i < crs.Length; i++) crs[i].cull = true;
        }

        private void OnElement(string type, string id)
        {
            if (type != "click") return;
            var ph = global::PauseHandler.main;
            if (ph == null) return;
            try
            {
                switch (id)
                {
                    case "resume": global::PauseHandler.TogglePause(); break;
                    case "settings": ph.Settings(); break;
                    case "quit": ph.TryQuit(); break;
                }
            }
            catch (Exception e) { Log?.LogError("[CuRmlGUI] pause action '" + id + "': " + e); }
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

        private const string PauseRml = @"
<rml>
<head></head>
<body>
  <div id=""pause-root"">
    <div id=""pause-title"">PAUSED</div>
    <button id=""resume"" class=""lg-button"">RESUME</button>
    <button id=""settings"" class=""lg-button"">SETTINGS</button>
    <button id=""quit"" class=""lg-button"">QUIT</button>
  </div>
</body>
</rml>";

        private const string PauseCss = @"
body { width: 100%; height: 100%; font-family: __FAMILY__; color: #ffffff; background-color: rgba(0,0,0,0.45); }
#pause-root { position: absolute; left: 0; top: 0; width: 100%; height: 100%;
  display: flex; flex-direction: column; justify-content: center; align-items: center; }
#pause-title { font-size: 40px; font-weight: bold; margin-bottom: 36px; color: #ffffff;
  font-effect: shadow(0px 4px 12px rgba(0,0,0,0.6)); }
.lg-button { width: 280px; height: 54px; margin-top: 14px; font-size: 18px; text-align: center; line-height: 54px; }
";
    }
}
