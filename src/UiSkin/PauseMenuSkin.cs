using System;
using System.IO;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.UI;

namespace CuRmlGUI.UiSkin
{
    /// <summary>
    /// 暂停菜单替代（规范 CuRmlGUI API + 纯 RML/CSS）：
    ///   view.LoadDocument(rml, css)            ← 纯网页（含 tooltip）
    ///   view.EnableGpuGlass([...]).CornerRadius = 300
    ///   view.Update / PresentOnGui / MouseDown / ElementEvent
    /// <para>
    /// **位置**取自 Prefab（左/中/右三个固定槽位：(-240,-349)/(0,-421.2)/(240,-349)，120×120）；
    /// **功能与槽位的对应**不靠子物体名字猜，而是读每个按钮自己的 <c>Button.onClick</c> 目标方法：
    /// Skin 用「Settings / TryTogglePause / TryQuit」反推图标，点击也回投到同一个按钮。
    /// （Prefab 里子物体叫 Return/Suicide/Settings，但实际贴图与位置并不对应，靠名字会做反。）
    /// </para>
    /// </summary>
    public sealed class PauseMenuSkin : MonoBehaviour
    {
        public ManualLogSource Log;

        private sealed class Slot
        {
            public RectTransform Rect;
            public Button Button;
            public string Method = "";
            public string Icon = "";
            public string TipName;
            public string TipDesc;
        }

        private WebGuiView _view;
        private bool _loaded;
        private string _family = "Liberation Sans";
        private int _w, _h;
        private string _lastText = "";
        private int _lastQuitPressed = -1;
        private bool _loggedOnce;
        private readonly Slot[] _slots = new Slot[3];       // 0=左 1=中 2=右
        private readonly string[] _tipCache = new string[6];

        private static readonly string[] SlotIds = { "left", "middle", "right" };
        private static readonly string[] TipNameIds = { "nLeft", "nMiddle", "nRight" };
        private static readonly string[] TipDescIds = { "dLeft", "dMiddle", "dRight" };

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

            if (!_loggedOnce) { _loggedOnce = true; LogSlots(ph); }
            SyncQuitTint(ph);
            SyncTooltips();
            UpdateText(ph);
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

            var ph = global::PauseHandler.main;
            _lastQuitPressed = ph != null ? ph.timesQuitPressed : 0;

            ResolveSlots(ph);
            ResolveTooltips(ph);
            for (int i = 0; i < _slots.Length; i++)
            {
                if (_slots[i] != null && !string.IsNullOrEmpty(_slots[i].Icon))
                    RegisterIcon(_slots[i].Icon);
            }

            BuildDocument();
            _loaded = true;
            Log?.LogInfo("[CuRmlGUI] Pause menu replaced (LoadDocument + EnableGpuGlass).");
        }

        /// <summary>
        /// 把 Prefab 的三个按钮按 **x 位置**归到左/中/右槽位，再读各自的 onClick 方法名确认功能。
        /// 这样即使 Prefab 子物体名字与贴图不一致，也不会把设置和返回做反。
        /// </summary>
        private void ResolveSlots(global::PauseHandler ph)
        {
            for (int i = 0; i < _slots.Length; i++) _slots[i] = null;
            if (ph == null || ph.buttons == null) return;

            for (int i = 0; i < ph.buttons.Count && i < 8; i++)
            {
                var rt = ph.buttons[i];
                if (rt == null) continue;

                int slot = SlotFromX(rt.anchoredPosition.x);
                if (slot < 0 || _slots[slot] != null) continue;

                var btn = rt.GetComponent<Button>();
                var tip = rt.GetComponent<global::UITooltip>();
                if (tip == null) tip = rt.GetComponentInChildren<global::UITooltip>(true);
                var s = new Slot
                {
                    Rect = rt,
                    Button = btn,
                    Method = PersistentMethod(btn),
                    TipName = tip != null ? tip.tipName : "",
                    TipDesc = tip != null ? tip.tipDesc : "",
                };
                s.Icon = IconForMethod(s.Method);
                if (string.IsNullOrEmpty(s.Icon)) s.Icon = i == 0 ? "return" : (i == 2 ? "settings" : "suicide");
                _slots[slot] = s;
            }
        }

        /// <summary>
        /// tooltip 组件不一定挂在按钮本身：这里先在 pauseContainer 里把所有 UITooltip 列一遍写日志，
        /// 再按「世界坐标最近」把它们挂到三个槽位上（原版 tooltip 与按钮同位置）。
        /// </summary>
        private void ResolveTooltips(global::PauseHandler ph)
        {
            if (ph == null || ph.pauseContainer == null) return;

            global::UITooltip[] all = null;
            try { all = ph.pauseContainer.GetComponentsInChildren<global::UITooltip>(true); }
            catch { }

            if (all != null && all.Length > 0)
            {
                var sb = new System.Text.StringBuilder("[CuRmlGUI] UITooltip found=" + all.Length);
                for (int i = 0; i < all.Length && i < 6; i++)
                {
                    var t = all[i];
                    if (t == null) continue;
                    var parent = t.transform.parent;
                    sb.Append(" | " + t.name + "<" + (parent != null ? parent.name : "?") + ">@("
                        + (int)t.transform.position.x + "," + (int)t.transform.position.y + ")"
                        + " name='" + (t.tipName ?? "") + "'");
                }
                Log?.LogInfo(sb.ToString());

                for (int i = 0; i < 3; i++)
                {
                    var s = _slots[i];
                    if (s == null || s.Rect == null) continue;
                    if (!string.IsNullOrEmpty(s.TipName)) continue;

                    global::UITooltip best = null;
                    float bestDist = float.MaxValue;
                    Vector3 p = s.Rect.position;
                    foreach (var t in all)
                    {
                        if (t == null) continue;
                        float d = (t.transform.position - p).sqrMagnitude;
                        if (d < bestDist) { bestDist = d; best = t; }
                    }
                    if (best != null && bestDist <= 100f * 100f)
                    {
                        s.TipName = best.tipName;
                        s.TipDesc = best.tipDesc;
                    }
                }
            }
            else
            {
                Log?.LogInfo("[CuRmlGUI] UITooltip not found under pauseContainer");
            }
        }

        private static int SlotFromX(float x)
        {
            if (x < -100f) return 0;   // 左（Prefab: -240）
            if (x > 100f) return 2;    // 右（Prefab: +240）
            return 1;                  // 中（Prefab: 0）
        }

        private static string PersistentMethod(Button button)
        {
            try
            {
                if (button != null && button.onClick.GetPersistentEventCount() > 0)
                    return button.onClick.GetPersistentMethodName(0) ?? "";
            }
            catch { }
            return "";
        }

        /// <summary>Prefab 的 onClick 目标方法 → 图标。</summary>
        private string IconForMethod(string method)
        {
            if (string.IsNullOrEmpty(method)) return "";
            if (method.IndexOf("Settings", StringComparison.Ordinal) >= 0) return "settings";
            if (method.IndexOf("TryQuit", StringComparison.Ordinal) >= 0) return IsTutorial() ? "exit" : "suicide";
            if (method.IndexOf("TogglePause", StringComparison.Ordinal) >= 0) return "return";
            return "";
        }

        /// <summary>原版：中间按钮平时是「自爆」骷髅，只有 Tutorial 场景才换成退出用的门（PauseHandler.Start）。</summary>
        private static bool IsTutorial()
        {
            var world = global::WorldGeneration.world;
            return world != null && world.biomeOverride == global::WorldGeneration.OverrideSceneType.Tutorial;
        }

        private string IconAt(int slot)
        {
            var s = _slots[slot];
            if (s == null) return "icon:return";
            return "icon:" + s.Icon;
        }

        private void BuildDocument()
        {
            // 中间按钮的教程态会换图标，这里按当前世界状态刷新一次。
            var middle = _slots[1];
            if (middle != null && middle.Method.IndexOf("TryQuit", StringComparison.Ordinal) >= 0)
                middle.Icon = IsTutorial() ? "exit" : "suicide";

            string rml, css;
            PauseMenuDocument.Build(IconAt(0), IconAt(1), IconAt(2), _family,
                QuitTint(_lastQuitPressed), out rml, out css);
            _view.LoadDocument(rml, css);

            // 库自带的 GPU 液态玻璃（磨砂 + 圆角网格）。CornerRadius=300：600×600→300(圆)，120×120→60(圆，clamp)。
            var glass = _view.EnableGpuGlass(new[] { "panel", "left", "middle", "right" });
            glass.CornerRadius = 300;

            // 重建后文本要重新灌一遍。
            _lastText = "";
            for (int i = 0; i < _tipCache.Length; i++) _tipCache[i] = null;
        }

        private bool RegisterIcon(string name)
        {
            byte[] rgba = IconAssets.Load(name);
            return rgba != null && _view.RegisterTexture("icon:" + name, IconAssets.Size, IconAssets.Size, rgba);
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

        /// <summary>点击「放弃」后颜色要跟着 timesQuitPressed 变，靠重建文档换 CSS。</summary>
        private void SyncQuitTint(global::PauseHandler ph)
        {
            if (ph.timesQuitPressed == _lastQuitPressed) return;
            _lastQuitPressed = ph.timesQuitPressed;
            BuildDocument();
        }

        /// <summary>tooltip 文案直接读原版 UITooltip（游戏自己会改 tipName/tipDesc，4 段文案不用写死）。</summary>
        private void SyncTooltips()
        {
            for (int i = 0; i < 3; i++)
            {
                var s = _slots[i];
                if (s == null) continue;

                // 每帧重新读：TryQuit/ResetQuitPressed 会改写这两个字段。
                var tip = s.Rect != null ? s.Rect.GetComponent<global::UITooltip>() : null;
                if (tip == null && s.Rect != null) tip = s.Rect.GetComponentInChildren<global::UITooltip>(true);
                if (tip != null) { s.TipName = tip.tipName; s.TipDesc = tip.tipDesc; }

                SetTipText(i, s.TipName, s.TipDesc);
            }
        }

        private void SetTipText(int slot, string name, string desc)
        {
            int k = slot * 2;
            name = name ?? "";
            desc = desc ?? "";
            if (_tipCache[k] != name)
            {
                _tipCache[k] = name;
                _view.SetElementText(TipNameIds[slot], name);
            }
            if (_tipCache[k + 1] != desc)
            {
                _tipCache[k + 1] = desc;
                _view.SetElementText(TipDescIds[slot], desc);
            }
        }

        private void LogSlots(global::PauseHandler ph)
        {
            var sb = new System.Text.StringBuilder("[CuRmlGUI] slots:");
            for (int i = 0; i < 3; i++)
            {
                var s = _slots[i];
                sb.Append(" " + SlotIds[i] + "=");
                if (s == null) { sb.Append("(none)"); continue; }
                sb.Append(s.Method.Length > 0 ? s.Method : "?");
                sb.Append("/" + s.Icon);
                if (s.Rect != null) sb.Append("@(" + s.Rect.anchoredPosition.x + "," + s.Rect.anchoredPosition.y + ")");
                sb.Append(" tip='" + (s.TipName ?? "") + "'");
            }
            Log?.LogInfo(sb.ToString());
            if (ph != null) Log?.LogInfo("[CuRmlGUI] timesQuitPressed=" + ph.timesQuitPressed);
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
            int slot = Array.IndexOf(SlotIds, id);
            if (slot < 0) return;

            var s = _slots[slot];
            if (s == null || s.Button == null) return;

            try { s.Button.onClick.Invoke(); }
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
