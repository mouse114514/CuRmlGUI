using System;
using System.IO;
using BepInEx.Logging;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CuRmlGUI.UiSkin
{
    /// <summary>
    /// HUD 常驻件（<c>MainView</c> 下、固定位置、非 WoundView）→ RmlUi 液态玻璃。
    ///
    /// <para>每个件严格只做三件事，且**都不越过原版**：</para>
    /// <list type="number">
    /// <item><b>cull 原版渲染</b>：把该元素子树里的**每一个** <c>CanvasRenderer.cull</c> 置真，
    ///   文本 / 底板 / 边框 / 图标一并消掉（上一版只 cull 了文本组件自己的那一个，所以边框和底板漏了出来）。</item>
    /// <item><b>画玻璃替代</b>：原版**没有**底板的地方（Status/手持/副文本）就**不画底板**，只画字；
    ///   原版**有**底板的地方（GunMenu）才画玻璃面板。</item>
    /// <item><b>同步</b>：文本值变化才 <c>SetElementText</c>；<c>activeSelf</c> 变化才改 <c>display</c>
    ///   （上一版不跟 activeSelf，于是原版隐藏的第二行状态在我们这边凭空冒出来）。</item>
    /// </list>
    ///
    /// <para>字号与对齐从原版 TMP 组件**实时读**（<c>fontSize</c> / <c>alignment</c>），不写死；
    /// 字体用原版 UI 字体 <b>UniFont</b>（<c>curmlgui-cjk.otf</c>），不是 Liberation Sans。</para>
    ///
    /// <para>暂不碰：GunMenu 内容（保留原版图标/文本，只换底板）、Crosshair（跟随鼠标）、
    /// DepthMeter（垂直拉伸标尺）、HoldingImageContainer（动态物品图标）、PinnedRecipe（动态内容）。</para>
    /// </summary>
    public sealed class HudSkin : MonoBehaviour
    {
        public ManualLogSource Log;

        private WebGuiView _view;
        private bool _loaded;
        private string _family = "Unifont";
        private int _w, _h;
        private Transform _mainView;

        private const int NText = 4;

        // 被替换的原版件：名字 / 我们自己的元素 id / 文本 id
        private static readonly string[] NativeNames =
            { "Status1", "Status2", "CurrentlyHolding", "CurrentlyHolding (1)" };
        private static readonly string[] ElemIds =
            { "status1", "status2", "holding", "holdingSub" };
        private static readonly string[] TextIds =
            { "status1t", "status2t", "holdingt", "holdingSubT" };

        private readonly GameObject[] _go = new GameObject[NText];

        // 每帧要隐藏的原版节点（根 + 整棵子树，一次收全，避免每帧再 Find/GetComponent）
        private readonly GameObject[][] _hideGroups = new GameObject[NText][];
        private readonly Component[] _textComp = new Component[NText];
        private readonly string[] _textCache = new string[NText];
        private readonly bool[] _shown = new bool[NText];

        private GameObject _craftGo;
        private GameObject[] _craftHide;
        private Button _craftButton;
        private bool _craftShown = true;

        private GameObject _gunMenuGo;
        private bool _gunShown = true;

        // 手持物品图标容器：根节点 sprite=uiBlockMini（黑底白框）→ 换成玻璃底
        private GameObject _holdingPlateGo;
        private bool _plateShown = true;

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
            Log?.LogInfo("[CuRmlGUI] HUD replaced (glass text, no phantom plates). family=" + _family
                + " fs=" + ReadFontSize(0) + "/" + ReadFontSize(1) + "/" + ReadFontSize(2) + "/" + ReadFontSize(3));
        }

        private void ResolveComponents()
        {
            for (int i = 0; i < NText; i++)
            {
                var t = Find(NativeNames[i]);
                _go[i] = t != null ? t.gameObject : null;
                _hideGroups[i] = _go[i] != null ? Subtree(_go[i]) : null;
                _textComp[i] = t != null
                    ? (Component)(t.GetComponent<TextMeshProUGUI>() ?? (Component)t.GetComponent<UnityEngine.UI.Text>())
                    : null;
                _shown[i] = true;
            }

            var craft = Find("CraftButton");
            _craftGo = craft != null ? craft.gameObject : null;
            _craftHide = _craftGo != null ? Subtree(_craftGo) : null;
            _craftButton = _craftGo != null ? _craftGo.GetComponent<Button>() : null;

            // GunMenu 底板：只隐藏底板节点自己（gunmenubackground 是 64x20 拉伸图），
            // 菜单内的图标/文本保持原版渲染。
            var gun = Find("GunMenu");
            _gunMenuGo = gun != null ? gun.gameObject : null;

            // 手持物品图标容器：根节点就是那块「黑底白框」（sprite=uiBlockMini，100x100 左上角）
            var plate = Find("HoldingImageContainer");
            _holdingPlateGo = plate != null ? plate.gameObject : null;

            Log?.LogInfo("[CuRmlGUI] hud components: " + NameOf(_go[0]) + "/" + NameOf(_go[1]) + "/"
                + NameOf(_go[2]) + "/" + NameOf(_go[3])
                + " craft=" + (_craftButton != null) + " gunMenu=" + (_gunMenuGo != null)
                + " holdPlate=" + (_holdingPlateGo != null)
                + " hideCounts=" + HideCount(0) + "," + HideCount(1) + "," + HideCount(2) + "," + HideCount(3)
                + " craftHide=" + (_craftHide != null ? _craftHide.Length : -1));
        }

        private static string NameOf(GameObject go) { return go != null ? go.name : "-"; }

        private int HideCount(int i) { return _hideGroups[i] != null ? _hideGroups[i].Length : -1; }

        /// <summary>根 + 全部后代（每帧隐藏用，一次性收好，免得每帧 GetComponentInChildren）。</summary>
        private static GameObject[] Subtree(GameObject root)
        {
            var all = root.GetComponentsInChildren<Transform>(true);
            var list = new GameObject[all.Length];
            for (int i = 0; i < all.Length; i++) list[i] = all[i].gameObject;
            return list;
        }

        private Transform Find(string name)
        {
            try { return _mainView.Find(name); } catch { return null; }
        }

        // ------------------------------------------------------------------ 布局参数

        /// <summary>从原版 TMP 组件读字号（fallback 20px）。</summary>
        private float ReadFontSize(int i)
        {
            var c = _textComp[i];
            if (c is TextMeshProUGUI t) return Mathf.Max(6f, t.fontSize);
            if (c is UnityEngine.UI.Text u) return Mathf.Max(6f, u.fontSize);
            return 20f;
        }

        /// <summary>从原版 TMP 读对齐（fallback center）。</summary>
        private string ReadAlign(int i)
        {
            var c = _textComp[i];
            int a = 1;
            if (c is TextMeshProUGUI t) a = (int)t.alignment;
            else if (c is UnityEngine.UI.Text u) a = (int)u.alignment;
            switch (a)
            {
                case 0: return "left";
                case 1: return "center";
                case 2: return "right";
                case 3: return "justify";
                default: return "center";
            }
        }

        private void BuildDocument()
        {
            // Prefab 换算（参考分辨率 1920×1080，pivot 全 0.5）：
            //   Status1/2  anchor(0.5,1) ap(0,-12.94/-38.83) 272.82x25.89 → left 823.59, top 0 / 25.89
            //   Holding    anchor(0,1)   ap(299.5,-28.24)     376.2x56.48  → left 111.4,  top 0
            //   Sub        anchor(0,1)   ap(299.5,-66.41)     376.2x19.86  → left 111.4,  top 56.48
            var specs = new HudDocument.TextSpec[NText];
            float[][] box =
            {
                new[] { 823.59f, 0f,      272.82f, 25.89f },
                new[] { 823.59f, 25.89f,  272.82f, 25.89f },
                new[] { 111.4f,  0f,      376.2f,  56.48f },
                new[] { 111.4f,  56.48f,  376.2f,  19.86f },
            };
            for (int i = 0; i < NText; i++)
            {
                specs[i] = new HudDocument.TextSpec
                {
                    ElemId = ElemIds[i],
                    TextId = TextIds[i],
                    Left = box[i][0], Top = box[i][1], Width = box[i][2], Height = box[i][3],
                    FontSize = ReadFontSize(i),
                    Align = ReadAlign(i),
                };
            }

            string rml, css;
            HudDocument.Build(specs, "icon:itemcraft", _family, out rml, out css);
            bool ok = _view.LoadDocument(rml, css);
            Log?.LogInfo("[CuRmlGUI] hud doc loaded=" + ok + " family=" + _family
                + " specs=" + specs[0].FontSize + "/" + specs[2].FontSize + " align=" + specs[0].Align);
        }

        // ------------------------------------------------------------------ 每帧

        private void HideNative()
        {
            for (int i = 0; i < NText; i++) HideGroup(_hideGroups[i]);
            HideGroup(_craftHide);

            // GunMenu 底板：只关底板节点自己（gunmenubackground 是 64x20 拉伸图），
            // 菜单内的图标/文本保持原版渲染。
            HideRoot(_gunMenuGo);

            // 手持物品图标容器：根节点 sprite=uiBlockMini（黑底白框）→ 只关它自己，
            // 子节点 Holding（动态物品图标）保持原版渲染，由我们补一块玻璃底。
            HideRoot(_holdingPlateGo);
        }

        private static void HideGroup(GameObject[] gos)
        {
            if (gos == null) return;
            for (int i = 0; i < gos.Length; i++) HideRoot(gos[i]);
        }

        /// <summary>
        /// 关掉一个节点**自己**的渲染（不含子节点）。
        ///
        /// <b>为什么不能只靠 <c>CanvasRenderer.cull</c></b>：那是 Canvas 在 culling 阶段自己写的内部字段，
        /// 每帧被重置，单独设它等于没设（上一版就是这么失败的 —— 原版 HUD 一点没被隐藏）。
        /// 所以走<b>组件级隐藏</b>：把 <c>Image</c> / <c>Text</c> / <c>TextMeshPro</c> 的颜色透明掉，
        /// 再顺手把 cull 置真兜底。<c>GameObject</c> 保持 active，文本数据源照常能读。
        /// </summary>
        private static void HideRoot(GameObject go)
        {
            var rs = go.GetComponents<CanvasRenderer>();
            if (rs != null)
                for (int i = 0; i < rs.Length; i++)
                    if (rs[i] != null) rs[i].cull = true;

            var gs = go.GetComponents<Graphic>();
            if (gs != null)
                for (int i = 0; i < gs.Length; i++)
                    if (gs[i] != null) gs[i].color = Color.clear;

            if (go.GetComponent<TextMeshProUGUI>() is TextMeshProUGUI tmp)
                tmp.color = Color.clear;
            var u = go.GetComponent<UnityEngine.UI.Text>();
            if (u != null) u.color = Color.clear;
        }

        private void SyncTexts()
        {
            for (int i = 0; i < NText; i++)
            {
                string t = ReadText(_textComp[i]);
                if (_textCache[i] == t)
                {
                    SyncVisible(i, _go[i]);
                    continue;
                }
                _textCache[i] = t;
                _view.SetElementText(TextIds[i], t);
                SyncVisible(i, _go[i]);
            }

            // 合成按钮：原版不活动时我们也不画（否则凭空多出可点的玻璃按钮）
            SyncVisibleCraft();
            SyncVisible("gunmenu", _gunMenuGo, ref _gunShown);
            SyncVisible("holdplate", _holdingPlateGo, ref _plateShown);
        }

        private void SyncVisible(int i, GameObject go)
        {
            SyncVisible(ElemIds[i], go, ref _shown[i]);
        }

        private void SyncVisibleCraft()
        {
            SyncVisible("craft", _craftGo, ref _craftShown);
        }

        /// <summary>把原版 activeInHierarchy 同步成 display:none / 显示。避免凭空多出来的元素。</summary>
        private void SyncVisible(string id, GameObject go, ref bool shown)
        {
            bool active = go != null && go.activeInHierarchy;
            if (active == shown) return;
            shown = active;
            _view.SetElementProperty(id, "display", active ? "" : "none");
        }

        private static string ReadText(Component c)
        {
            if (c is TextMeshProUGUI t) return t.text;
            if (c is UnityEngine.UI.Text u) return u.text;
            return "";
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

        // ------------------------------------------------------------------ 字体

        private void LoadFonts()
        {
            string dir = Path.GetDirectoryName(typeof(HudSkin).Assembly.Location);

            // 原版 UI 字体是 UniFont（unifont-17.0.04）。curmlgui-cjk.otf 就是它的子集
            // （含 Latin + GB2312），family 名 Unifont。
            string uni = Path.Combine(dir, "assets", "fonts", "curmlgui-cjk.otf");
            if (File.Exists(uni) && _view.LoadFont(uni))
            {
                _family = "Unifont";
                return;
            }

            // 兜底
            string latin = Path.Combine(dir, "assets", "fonts", "curmlgui-latin.ttf");
            if (File.Exists(latin) && _view.LoadFont(latin)) _family = "Liberation Sans";
            else Log?.LogWarning("[CuRmlGUI] hud: no usable font found, text may be missing.");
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