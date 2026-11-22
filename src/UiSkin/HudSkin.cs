using System;
using System.IO;
using BepInEx.Logging;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CuRmlGUI.UiSkin
{
    /// <summary>
    /// HUD 常驻件（MainView 下、固定位置、非 WoundView）→ RmlUi 液态玻璃。
    ///
    /// <para>做的是「静态玻璃」：半透明填充 + inset 高光 + 外阴影，**不做 GPU 磨砂**。
    /// 理由：HUD 常驻且背景每帧在动，真磨砂要每帧整屏抓屏 + 高斯，会拖游戏帧率；
    /// 需要实时磨砂时把 <see cref="EnableLiveGlass"/> 置真（FastMode 隔帧模糊）即可。</para>
    ///
    /// <para>每个件只做三件事：cull 原版渲染 → 画玻璃替代（RmlUi）→ 同步文本/点击代理。
    /// 原版组件保留（数据源 + 点击源），值变化时才 <c>SetElementText</c>（RmlUi 只在脏时重绘）。</para>
    ///
    /// <para>已覆盖（固定位置、内容简单）：Status1/Status2、CurrentlyHolding、CurrentlyHolding (1)、
    /// CraftButton。暂不碰：GunMenu/Crosshair（跟随玩家/鼠标，动态位置）、DepthMeter（垂直标尺，
    /// 锚右边缘拉伸，特殊）、HoldingImageContainer（手持物品图标，动态精灵）。</para>
    /// </summary>
    public sealed class HudSkin : MonoBehaviour
    {
        public ManualLogSource Log;

        /// <summary>置真后开启实时磨砂（FastMode 隔帧模糊 + 直接放大）。默认静态玻璃。</summary>
        public bool EnableLiveGlass { get; set; }

        private WebGuiView _view;
        private bool _loaded;
        private string _family = "Liberation Sans";
        private int _w, _h;
        private Transform _mainView;

        // 文本源（TMP 或 UI.Text，游戏用 TMP，fallback 兼容）：0=status1 1=status2 2=holding 3=sub
        private readonly Component[] _src = new Component[4];
        private static readonly string[] SrcIds = { "status1t", "status2t", "holdingt", "holdingSubT" };
        private Button _craftButton;
        private CanvasRenderer[] _craftRenderers;

        private string _s1, _s2, _hd, _hs;

        private void Update()
        {
            if (!EnsureMainView()) return;

            if (!_loaded) Init();
            if (_view == null) return;

            int w = Mathf.Max(1, Screen.width), h = Mathf.Max(1, Screen.height);
            if (w != _w || h != _h) { _w = w; _h = h; _view.SetSize(w, h, UiScale()); }

            HideNative();
            SyncTexts();

            try { _view.Update(); ForwardMouse(); }
            catch (Exception e) { Log?.LogError("[CuRmlGUI] HudSkin: " + e); }
        }

        private void OnGUI()
        {
            if (_view == null) return;
            _view.PresentOnGui(-1000, 1f, 1f, null);
        }

        // ------------------------------------------------------------------ 初始化

        private bool EnsureMainView()
        {
            if (_mainView != null) return true;
            try
            {
                var pc = global::PlayerCamera.main;
                if (pc == null || pc.mainCanvas == null) return false;
                _mainView = pc.mainCanvas.transform.Find("MainView");
                if (_mainView == null) return false;
            }
            catch { return false; }
            return true;
        }

        private void Init()
        {
            _w = Mathf.Max(1, Screen.width);
            _h = Mathf.Max(1, Screen.height);
            _view = new WebGuiView(_w, _h, UiScale());
            LoadFonts();
            _view.ElementEvent += OnElement;

            ResolveComponents();
            RegisterIcon("itemcraft");
            BuildDocument();

            _loaded = true;
            Log?.LogInfo("[CuRmlGUI] HUD replaced (static glass, live=" + EnableLiveGlass + ").");
        }

        private void ResolveComponents()
        {
            _src[0] = FindComp("Status1");
            _src[1] = FindComp("Status2");
            _src[2] = FindComp("CurrentlyHolding");
            _src[3] = FindComp("CurrentlyHolding (1)");

            var craft = _mainView.Find("CraftButton");
            _craftButton = craft != null ? craft.GetComponent<Button>() : null;
            _craftRenderers = craft != null ? craft.GetComponentsInChildren<CanvasRenderer>(true) : null;

            Log?.LogInfo("[CuRmlGUI] hud components: s1=" + (_src[0] != null) + " s2=" + (_src[1] != null)
                + " holding=" + (_src[2] != null) + " sub=" + (_src[3] != null)
                + " craft=" + (_craftButton != null));
        }

        private Component FindComp(string name)
        {
            var t = _mainView.Find(name);
            if (t == null) return null;
            return (Component)(t.GetComponent<TextMeshProUGUI>() ?? (Component)t.GetComponent<UnityEngine.UI.Text>());
        }

        private static string ReadText(Component c)
        {
            if (c is TextMeshProUGUI t) return t.text;
            if (c is UnityEngine.UI.Text u) return u.text;
            return "";
        }

        private void BuildDocument()
        {
            string rml, css;
            HudDocument.Build("icon:itemcraft", _family, out rml, out css);
            bool ok = _view.LoadDocument(rml, css);
            Log?.LogInfo("[CuRmlGUI] hud doc loaded=" + ok + " family=" + _family);

            if (EnableLiveGlass)
            {
                var glass = _view.EnableGpuGlass(new[] { "status1", "status2", "holding", "holdingSub", "craft" });
                glass.CornerRadius = 10;
                glass.RefractionPixels = 6f;
                glass.BlurStepPixels = 1.2f;
                glass.StaticSource = false;
                glass.FastMode = true;
            }

            _s1 = _s2 = _hd = _hs = null;
        }

        // ------------------------------------------------------------------ 每帧

        private void HideNative()
        {
            if (_craftRenderers != null)
                for (int i = 0; i < _craftRenderers.Length; i++) _craftRenderers[i].cull = true;
            for (int i = 0; i < _src.Length; i++) Cull(_src[i]);
        }

        private static void Cull(Component c)
        {
            if (c == null) return;
            var cr = c.GetComponent<CanvasRenderer>();
            if (cr != null) cr.cull = true;
        }

        private void SyncTexts()
        {
            SetText("status1t", ref _s1, ReadText(_src[0]));
            SetText("status2t", ref _s2, ReadText(_src[1]));
            SetText("holdingt", ref _hd, ReadText(_src[2]));
            SetText("holdingSubT", ref _hs, ReadText(_src[3]));
        }

        private void SetText(string id, ref string cache, string t)
        {
            if (cache == t) return;
            cache = t;
            _view.SetElementText(id, t);
        }

        // ------------------------------------------------------------------ 输入

        private void OnElement(string type, string id)
        {
            if (type != "click" || id != "craft") return;
            if (_craftButton == null) return;
            try { _craftButton.onClick.Invoke(); }
            catch (Exception e) { Log?.LogError("[CuRmlGUI] hud craft click: " + e); }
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
            string dir = Path.GetDirectoryName(typeof(HudSkin).Assembly.Location);
            string latin = Path.Combine(dir, "assets", "fonts", "curmlgui-latin.ttf");
            string cjk = Path.Combine(dir, "assets", "fonts", "curmlgui-cjk.otf");
            if (File.Exists(latin) && _view.LoadFont(latin)) _family = "Liberation Sans";
            if (File.Exists(cjk)) _view.LoadFont(cjk);
        }

        private bool RegisterIcon(string name)
        {
            byte[] rgba = IconAssets.Load(name);
            int size = IconAssets.SizeOf(name);
            bool ok = rgba != null && _view.RegisterTexture("icon:" + name, size, size, rgba);
            Log?.LogInfo("[CuRmlGUI] hud icon " + name + " " + size + "x" + size + " ok=" + ok);
            return ok;
        }
    }
}
