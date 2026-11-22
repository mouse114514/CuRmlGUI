using System;
using System.IO;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.UI;

namespace CuRmlGUI.UiSkin
{
    /// <summary>
    /// <c>SaveMenu</c>（下到本层底部弹出的「保存并离开 / 继续」）→ RmlUi 液态玻璃。
    ///
    /// <para>布局与图标全部来自 Prefab（用 <c>tools/ui-assets/scan_scene.py</c> 离线读出的
    /// rect / sprite 名 / 按钮方法），运行时只做三件事：</para>
    /// <list type="number">
    /// <item>把原生 <c>WorldGeneration.world.savePanel</c> 的 CanvasRenderer 全部 cull 掉；</item>
    /// <item>画我们的面板，并把点击代理回原生 <c>Button.onClick</c>（SaveAndExit / ContinueRun）；</item>
    /// <item>悬停时显示 <c>UITooltip</c> 的 tipName / tipDesc（原版已本地化）。</item>
    /// </list>
    /// </summary>
    public sealed class SavePanelSkin : MonoBehaviour
    {
        public ManualLogSource Log;

        private sealed class Slot
        {
            public Button Button;
            public UITooltip Tip;
            public string Id;
            public string Icon;
        }

        private readonly Slot[] _slots = new Slot[2];
        private static readonly string[] SlotIds = { "save", "cont" };

        private WebGuiView _view;
        private bool _loaded;
        private string _family = "Liberation Sans";
        private int _w, _h;
        private GameObject _panel;
        private bool _shown;
        private string _capSave = "", _capCont = "", _capSaveD = "", _capContD = "";

        private void Update()
        {
            var world = global::WorldGeneration.world;
            _panel = world != null ? world.savePanel : null;
            bool shown = _panel != null && _panel.activeInHierarchy;

            if (!shown)
            {
                if (_shown) { _shown = false; _anim = 0f; if (_view != null) _view.MaxRenderFps = 20f; }
                return;
            }

            if (!_loaded) Init();
            if (_view == null) return;

            if (!_shown)
            {
                _shown = true;
                _anim = 0f;
                if (_view.GpuGlass != null) _view.GpuGlass.MarkSourceDirty();
                Log?.LogInfo("[CuRmlGUI] save panel shown.");
            }

            _anim = Mathf.MoveTowards(_anim, 1f, Time.unscaledDeltaTime * 5f);
            _view.MaxRenderFps = 60f;

            // 面板如果是延迟实例化的，第一次上来可能还没解析到按钮：每次重新显示时补一次。
            if (_slots[0] == null || _slots[1] == null) ResolveSlots();

            int w = Mathf.Max(1, Screen.width), h = Mathf.Max(1, Screen.height);
            if (w != _w || h != _h) { _w = w; _h = h; _view.SetSize(w, h, UiScale()); }

            HideNative();
            SyncCaptions();

            try
            {
                _view.Update();
                ForwardMouse();
            }
            catch (Exception e) { Log?.LogError("[CuRmlGUI] SavePanelSkin: " + e); }
        }

        private void OnGUI()
        {
            if (_view == null || !_shown) return;
            if (_panel == null || !_panel.activeInHierarchy) return;

            // 与暂停菜单一致的入场：从大往小砸入（0.2s 落地）。
            float t = Mathf.Clamp01(_anim);
            float k = 1f - t;
            float scale = 1f + 0.55f * k * k * k;
            _view.PresentOnGui(-1000, 1f, scale, null);
        }

        private float _anim;

        private void Init()
        {
            _w = Mathf.Max(1, Screen.width);
            _h = Mathf.Max(1, Screen.height);
            _view = new WebGuiView(_w, _h, UiScale());
            LoadFonts();
            _view.ElementEvent += OnElement;

            ResolveSlots();
            RegisterIcon("saveicon");
            RegisterIcon("playicon");
            BuildDocument();

            _loaded = true;
            Log?.LogInfo("[CuRmlGUI] Save panel replaced (save/continue).");
        }

        private void ResolveSlots()
        {
            for (int i = 0; i < _slots.Length; i++) _slots[i] = null;
            if (_panel == null) return;

            var buttons = _panel.GetComponentsInChildren<Button>(true);
            foreach (var btn in buttons)
            {
                if (btn == null) continue;
                string method = PersistentMethod(btn);
                int slot;
                if (method.IndexOf("SaveAndExit", StringComparison.Ordinal) >= 0) slot = 0;
                else if (method.IndexOf("ContinueRun", StringComparison.Ordinal) >= 0) slot = 1;
                else continue;
                if (_slots[slot] != null) continue;

                _slots[slot] = new Slot
                {
                    Button = btn,
                    Tip = btn.GetComponent<UITooltip>(),
                    Id = SlotIds[slot],
                    Icon = slot == 0 ? "icon:saveicon" : "icon:playicon",
                };
                Log?.LogInfo("[CuRmlGUI] save slot " + SlotIds[slot] + " = " + method);
            }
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

        private void RegisterIcon(string name)
        {
            byte[] rgba = IconAssets.Load(name);
            int size = IconAssets.SizeOf(name);
            bool ok = rgba != null && _view.RegisterTexture("icon:" + name, size, size, rgba);
            Log?.LogInfo("[CuRmlGUI] save icon " + name + " " + size + "x" + size + " ok=" + ok);
        }

        private void BuildDocument()
        {
            string rml, css;
            SavePanelDocument.Build("icon:saveicon", "icon:playicon", _family, out rml, out css);
            bool ok = _view.LoadDocument(rml, css);
            Log?.LogInfo("[CuRmlGUI] save doc loaded=" + ok + " family=" + _family);

            var glass = _view.EnableGpuGlass(new[] { "save", "cont" });
            glass.CornerRadius = 28;
            glass.RefractionPixels = 8f;
            glass.BlurStepPixels = 1.2f;
            // 暂停期间世界完全静止：显式开启「静止源」优化，高斯只算一次。
            glass.StaticSource = true;
            glass.MarkSourceDirty();

            _capSave = _capCont = _capSaveD = _capContD = "";
        }

        private void HideNative()
        {
            if (_panel == null) return;

            // 只 cull 两个按钮（我们画了替代品）。原版的 blackGradient 必须留着：
            // 它是 UGUI，画在磨砂玻璃**之下**，既提供顶部暗角，又会被抓进磨砂源里，
            // 这样面板里的模糊亮度和周围一致。若把它放进文档里画，UI 纹理在玻璃之上，
            // 整块 0.7~1.0 的黑会把磨砂彻底盖掉（表现为「完全不透明、没有模糊」）。
            for (int i = 0; i < _slots.Length; i++)
            {
                var btn = _slots[i]?.Button;
                if (btn == null) continue;
                var crs = btn.GetComponentsInChildren<CanvasRenderer>(true);
                for (int j = 0; j < crs.Length; j++) crs[j].cull = true;
            }

            var group = _panel.GetComponent<CanvasGroup>();
            if (group == null) group = _panel.AddComponent<CanvasGroup>();
            group.blocksRaycasts = false;
            group.interactable = false;
        }

        /// <summary>
        /// 按钮下方的两行说明，文案直接取原版 <c>UITooltip</c>（已本地化）。
        /// 原版只有图标，玻璃化后需要文字才像个页面。
        /// </summary>
        private void SyncCaptions()
        {
            var a = _slots[0];
            var b = _slots[1];

            string an = a?.Tip != null ? a.Tip.tipName : "";
            string ad = a?.Tip != null ? a.Tip.tipDesc : "";
            string bn = b?.Tip != null ? b.Tip.tipName : "";
            string bd = b?.Tip != null ? b.Tip.tipDesc : "";

            if (_capSave != an) { _capSave = an; _view.SetElementText("capSaveN", an); }
            if (_capSaveD != ad) { _capSaveD = ad; _view.SetElementText("capSaveD", ad); }
            if (_capCont != bn) { _capCont = bn; _view.SetElementText("capContN", bn); }
            if (_capContD != bd) { _capContD = bd; _view.SetElementText("capContD", bd); }
        }

        private void OnElement(string type, string id)
        {
            if (type != "click") return;
            int slot = Array.IndexOf(SlotIds, id);
            if (slot < 0) return;
            var s = _slots[slot];
            if (s == null || s.Button == null) return;
            try { s.Button.onClick.Invoke(); }
            catch (Exception e) { Log?.LogError("[CuRmlGUI] save click '" + id + "': " + e); }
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
            string dir = Path.GetDirectoryName(typeof(SavePanelSkin).Assembly.Location);
            string latin = Path.Combine(dir, "assets", "fonts", "curmlgui-latin.ttf");
            string cjk = Path.Combine(dir, "assets", "fonts", "curmlgui-cjk.otf");
            if (File.Exists(latin) && _view.LoadFont(latin)) _family = "Liberation Sans";
            if (File.Exists(cjk)) _view.LoadFont(cjk);
        }

        private static string F(float v) => v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
    }
}
