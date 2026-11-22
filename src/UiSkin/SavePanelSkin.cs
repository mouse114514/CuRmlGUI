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
        private string _tipNameCache, _tipDescCache;
        private float _tipOpacity = -1f;
        private float _tipLeft = float.NaN, _tipTop = float.NaN;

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
            SyncTooltips();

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

            _tipNameCache = null;
            _tipDescCache = null;
            _tipOpacity = -1f;
            _tipLeft = _tipTop = float.NaN;
        }

        private void HideNative()
        {
            if (_panel == null) return;
            var crs = _panel.GetComponentsInChildren<CanvasRenderer>(true);
            for (int i = 0; i < crs.Length; i++) crs[i].cull = true;

            var group = _panel.GetComponent<CanvasGroup>();
            if (group == null) group = _panel.AddComponent<CanvasGroup>();
            group.blocksRaycasts = false;
            group.interactable = false;
        }

        private void SyncTooltips()
        {
            int hover = -1;
            var mp = Input.mousePosition;
            float mx = mp.x, my = Screen.height - mp.y;
            float dpi = _view.DpiScale;
            for (int i = 0; i < _slots.Length; i++)
            {
                if (!_view.GetElementRect(SlotIds[i], out var r)) continue;
                if (mx >= r.x * dpi && mx <= (r.x + r.width) * dpi &&
                    my >= r.y * dpi && my <= (r.y + r.height) * dpi) { hover = i; break; }
            }

            if (hover < 0) { SetTipOpacity(0f); return; }

            var slot = _slots[hover];
            SetTipText(slot?.Tip != null ? slot.Tip.tipName : "", slot?.Tip != null ? slot.Tip.tipDesc : "");

            const float tipW = 250f, tipH = 66f;
            float left = Mathf.Clamp(mx / dpi + 18f, 4f, Mathf.Max(4f, _w / dpi - tipW - 4f));
            float top = Mathf.Clamp(my / dpi + 18f, 4f, Mathf.Max(4f, _h / dpi - tipH - 4f));
            if (Mathf.Abs(left - _tipLeft) > 0.5f || Mathf.Abs(top - _tipTop) > 0.5f)
            {
                _tipLeft = left;
                _tipTop = top;
                _view.SetElementProperty("tip", "left", F(left) + "px");
                _view.SetElementProperty("tip", "top", F(top) + "px");
            }
            SetTipOpacity(1f);
        }

        private void SetTipOpacity(float a)
        {
            if (Mathf.Abs(_tipOpacity - a) < 0.01f) return;
            _tipOpacity = a;
            _view.SetElementProperty("tip", "opacity", F(a));
        }

        private void SetTipText(string name, string desc)
        {
            name = name ?? "";
            desc = desc ?? "";
            if (_tipNameCache != name) { _tipNameCache = name; _view.SetElementText("tipName", name); }
            if (_tipDescCache != desc) { _tipDescCache = desc; _view.SetElementText("tipDesc", desc); }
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
