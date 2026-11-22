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
        private string _quitIcon;
        private int _lastQuitPressed = -1;
        private bool _tipsLogged;
        private bool _layoutLogged;
        private readonly string[] _tipCache = new string[6];

        private static readonly string[] Ids = { "return", "suicide", "settings" };
        private static readonly string[] TipNameIds = { "nReturn", "nSuicide", "nSettings" };
        private static readonly string[] TipDescIds = { "dReturn", "dSuicide", "dSettings" };

        private void Update()
        {
            var ph = global::PauseHandler.main;
            if (ph == null || !ph.isPaused) return;

            if (!_loaded) Init();
            if (_view == null) return;

            int w = Mathf.Max(1, Screen.width), h = Mathf.Max(1, Screen.height);
            if (w != _w || h != _h) { _w = w; _h = h; _view.SetSize(w, h, UiScale()); }

            HideNative(ph);

            // 设置页是独立 UGUI，而 RmlUi（IMGUI）画在所有 UGUI 之上：
            // 设置页打开时必须停止绘制暂停页，否则会挡在设置页前面。
            if (IsSettingsOpen()) return;

            EnsureQuitIcon();
            SyncQuitTint(ph);
            SyncTooltips(ph);
            UpdateText(ph);
            LogLayoutOnce();
            try { _view.Update(); ForwardMouse(); } catch (Exception e) { Log?.LogError("[CuRmlGUI] PauseMenuSkin: " + e); }
        }

        private void OnGUI()
        {
            if (_view == null) return;
            var ph = global::PauseHandler.main;
            if (ph == null || !ph.isPaused || IsSettingsOpen()) return;
            _view.PresentOnGui();
        }

        /// <summary>设置页是否打开（打开时暂停页要让位）。</summary>
        private static bool IsSettingsOpen()
        {
            try { return global::SettingsMenu.instance != null; }
            catch { return false; }
        }

        private void Init()
        {
            _w = Mathf.Max(1, Screen.width);
            _h = Mathf.Max(1, Screen.height);
            _view = new WebGuiView(_w, _h, UiScale());
            LoadFonts();
            _view.ElementEvent += OnElement;

            // 图标用内存注册（不读文件、不解码）：游戏内实测 PNG 文件解码会失败，
            // 且像素风图标必须是 3× 临近放大的硬边像素，直接给 RGBA 最稳。
            bool okReturn = RegisterIcon("return");
            bool okSettings = RegisterIcon("settings");
            var ph = global::PauseHandler.main;
            _lastQuitPressed = ph != null ? ph.timesQuitPressed : 0;
            _quitIcon = null;
            EnsureQuitIcon();
            Log?.LogInfo("[CuRmlGUI] icons registered (return=" + okReturn + ", settings=" + okSettings
                + ", quit=" + _quitIcon + ")");

            _loaded = true;
            Log?.LogInfo("[CuRmlGUI] Pause menu replaced (WebGuiView.LoadDocument + EnableGpuGlass).");
        }

        /// <summary>原版：中间按钮平时是「自爆」骷髅，只有 Tutorial 场景才换成「退出」门（PauseHandler.Start）。</summary>
        private static bool IsTutorial()
        {
            var world = global::WorldGeneration.world;
            return world != null && world.biomeOverride == global::WorldGeneration.OverrideSceneType.Tutorial;
        }

        private bool RegisterIcon(string name)
        {
            byte[] rgba = IconAssets.Load(name);
            return rgba != null && _view.RegisterTexture("icon:" + name, IconAssets.Size, IconAssets.Size, rgba);
        }

        /// <summary>切换到 Tutorial/普通世界时，中间按钮图标要从「门」换成「骷髅」（或反过来）。</summary>
        private void EnsureQuitIcon()
        {
            string want = IsTutorial() ? "exit" : "suicide";
            if (want == _quitIcon) return;

            if (!RegisterIcon(want))
            {
                Log?.LogError("[CuRmlGUI] icon register failed: " + want);
                return;
            }

            _quitIcon = want;
            BuildDocument();
        }

        /// <summary>原版点「放弃」时给的红色递进（PauseHandler.TryQuit 里的 Image.color）。</summary>
        private static string QuitTint(int timesPressed)
        {
            if (timesPressed <= 0) return "transparent";
            if (timesPressed == 1) return "rgba(255,204,204,0.35)";
            if (timesPressed == 2) return "rgba(255,128,128,0.45)";
            if (timesPressed == 3) return "rgba(255,0,0,0.55)";
            return "rgba(77,0,0,0.65)";
        }

        private void BuildDocument()
        {
            string rml, css;
            PauseMenuDocument.Build("icon:return", "icon:" + _quitIcon, "icon:settings",
                _family, QuitTint(_lastQuitPressed), out rml, out css);
            _view.LoadDocument(rml, css);

            // 库自带的 GPU 液态玻璃（磨砂 + 圆角网格）。CornerRadius=300：600×600→300(圆)，120×120→60(圆，clamp)。
            var glass = _view.EnableGpuGlass(new[] { "panel", "return", "suicide", "settings" });
            glass.CornerRadius = 300;

            // 重建后文本要重新灌一遍（tooltip 文案 + 暂停语录）。
            _lastText = "";
            for (int i = 0; i < _tipCache.Length; i++) _tipCache[i] = null;
            _layoutLogged = false;
        }

        /// <summary>
        /// 原版 tooltip 文案来自 button 上的 UITooltip（tipName/tipDesc，游戏自己会改这俩字段），
        /// 所以「放弃」的 4 段文案不用写死，直接读原版数据。
        /// </summary>
        private void SyncTooltips(global::PauseHandler ph)
        {
            if (ph.buttons == null) return;
            for (int i = 0; i < 3 && i < ph.buttons.Count; i++)
            {
                var rt = ph.buttons[i];
                global::UITooltip tip = null;
                if (rt != null)
                {
                    tip = rt.GetComponent<global::UITooltip>();
                    if (tip == null) tip = rt.GetComponentInChildren<global::UITooltip>(true);
                }

                SetTipText(i, tip != null ? tip.tipName : null, tip != null ? tip.tipDesc : null);
            }

            if (!_tipsLogged)
            {
                _tipsLogged = true;
                Log?.LogInfo("[CuRmlGUI] tooltips: [0]=" + _tipCache[0] + " [1]=" + _tipCache[2] + " [2]=" + _tipCache[4]);
            }
        }

        private void SetTipText(int index, string name, string desc)
        {
            int slot = index * 2;
            name = name ?? "";
            desc = desc ?? "";
            if (_tipCache[slot] != name)
            {
                _tipCache[slot] = name;
                _view.SetElementText(TipNameIds[index], name);
            }
            if (_tipCache[slot + 1] != desc)
            {
                _tipCache[slot + 1] = desc;
                _view.SetElementText(TipDescIds[index], desc);
            }
        }

        /// <summary>点击「放弃」后颜色要跟着 timesQuitPressed 变，靠重建文档换 CSS。</summary>
        private void SyncQuitTint(global::PauseHandler ph)
        {
            if (ph.timesQuitPressed == _lastQuitPressed) return;
            _lastQuitPressed = ph.timesQuitPressed;
            BuildDocument();
        }

        /// <summary>把三个按钮的实际屏幕矩形写进日志，便于核对位置/图标是否对得上。</summary>
        private void LogLayoutOnce()
        {
            if (_layoutLogged) return;
            _layoutLogged = true;
            var sb = new System.Text.StringBuilder("[CuRmlGUI] layout:");
            for (int i = 0; i < Ids.Length; i++)
            {
                if (_view.GetElementRect(Ids[i], out var rect))
                    sb.Append(" " + Ids[i] + "=(" + rect.x + "," + rect.y + "," + rect.width + "x" + rect.height + ")");
            }
            Log?.LogInfo(sb.ToString());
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
