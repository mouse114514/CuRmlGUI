using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using BepInEx.Logging;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CuRmlGUI.UiSkin
{
    /// <summary>
    /// HUD 常驻件（<c>MainView</c> 下）→ RmlUi 液态玻璃。
    ///
    /// <para><b>正工程，不是反工程。</b>这个类里**没有一个手写像素**。布局的唯一数据源是
    /// <see cref="HudDocument.Specs"/>（一条 = 要镜像哪个原版件、按什么角色处理）；
    /// 每个元素的几何全部在运行时从原版 <see cref="RectTransform"/> 的<b>世界角点</b>读出来
    /// （<c>GetWorldCorners</c> → <c>WorldToScreenPoint</c> → ÷<c>uiScale</c> 回参考分辨率），
    /// 所以窗口缩放、分辨率变化、运行时改位置都自动跟随。要加一个 HUD 件 = 往 Specs 加一行。</para>
    ///
    /// <para>每个镜像元素严格只做三件事，且<b>都不越过原版</b>：</para>
    /// <list type="number">
    /// <item><b>隐藏原版</b>：按角色关掉原版的底板 / 整棵子树。</item>
    /// <item><b>画玻璃替代</b>：原版没有底板的地方就<b>不画底板</b>，只画字；
    ///   原版有底板的地方才画玻璃，并且**保留原版内容渲染**。</item>
    /// <item><b>同步</b>：文本值 / 几何 / <c>activeInHierarchy</c> 变了才写 DOM。</item>
    /// </list>
    ///
    /// <para>为什么原版要用<b>组件级隐藏</b>而不是 <c>CanvasRenderer.cull</c>：
    /// 那是 Canvas 在 culling 阶段自己写的内部字段，每帧被重置，单独设它等于没设
    /// （实测上一版原版 HUD 一个像素都没被遮住）；而且 <c>CanvasRenderer</c> 不是
    /// <c>Renderer</c> 子类，根本没有 <c>enabled</c>。</para>
    ///
    /// <para>字号 / 对齐从原版 TMP 组件<b>实时读</b>（<c>fontSize</c> / <c>alignment</c>）；
    /// 字体用原版 UI 字体 <b>UniFont</b>（<c>curmlgui-cjk.otf</c>）。</para>
    /// </summary>
    public sealed class HudSkin : MonoBehaviour
    {
        public ManualLogSource Log;

        private WebGuiView _view;
        private bool _loaded;
        private string _family = "Unifont";
        private int _w, _h;
        private Transform _canvas;

        /// <summary>
        /// 一个镜像元素的运行时状态。
        /// <see cref="Hide"/> 是要关掉的**原版节点集合**（根，或根 + 整棵子树，由角色的
        /// <see cref="HudSpec.HideSubtree"/> 决定）；<see cref="Text"/> 是文本数据源。
        /// </summary>
        private sealed class Mirror
        {
            public string Id;            // 我们镜像元素的 id
            public string TextId;        // 文本子元素 id（TextOnly 用）
            public Transform Native;
            public GameObject[] Hide;
            public Component Text;
            public string TextCache;
            public string Rect;         // 上次写入的几何，避免每帧重写 DOM
            public bool Shown = true;
        }

        private readonly Dictionary<string, Mirror> _mirrors =
            new Dictionary<string, Mirror>();
        private readonly Dictionary<string, Mirror> _moodles =
            new Dictionary<string, Mirror>();

        private Button _craftButton;

        private Transform _moodlesRoot;   // 状态图标行的原版容器（运行时动态生成子节点）

        private void Update()
        {
            if (!EnsureCanvas()) return;

            if (!_loaded) Init();
            if (_view == null) return;

            int w = Mathf.Max(1, Screen.width), h = Mathf.Max(1, Screen.height);
            if (w != _w || h != _h) { _w = w; _h = h; _view.SetSize(w, h, UiScale()); }

            SyncMirror();
            SyncMoodles();

            try { _view.Update(); ForwardMouse(); }
            catch (Exception e) { Log?.LogError("[CuRmlGUI] HudSkin: " + e); }
        }

        private void OnGUI()
        {
            if (_view == null) return;
            _view.PresentOnGui(-1000, 1f, 1f, null);
        }

        // ------------------------------------------------------------------ 初始化

        private bool EnsureCanvas()
        {
            if (_canvas != null) return true;
            try
            {
                var pc = global::PlayerCamera.main;
                if (pc == null || pc.mainCanvas == null) return false;
                // 查找根是 **Canvas**，不是 MainView：CraftPanel 在 MainView 下，
                // 但 Moodles 是 MainView 的**兄弟**（Canvas >> Moodles），只有从 Canvas 找才都拿得到。
                _canvas = pc.mainCanvas.transform;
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

            ResolveSpecs();
            RegisterIcon("itemcraft");

            string rml, css;
            HudDocument.Build(_family, out rml, out css);
            bool ok = _view.LoadDocument(rml, css);

            _loaded = true;
            Log?.LogInfo("[CuRmlGUI] HUD mirror loaded ok=" + ok + " family=" + _family
                + " specs=" + _mirrors.Count + "/" + HudDocument.Specs.Length);
        }

        /// <summary>按 Specs 表解析原版节点，建立每件的镜像状态。一次性做完，之后每帧只读缓存。</summary>
        private void ResolveSpecs()
        {
            foreach (var s in HudDocument.Specs)
            {
                Transform t = FindPath(_canvas, s.NativeName);
                if (t == null)
                {
                    Log?.LogWarning("[CuRmlGUI] hud spec not found: " + s.NativeName);
                    continue;
                }

                var m = new Mirror
                {
                    Id = s.Id,
                    Native = t,
                    Hide = s.HideSubtree ? Subtree(t.gameObject) : new[] { t.gameObject },
                    Text = TextOf(t.gameObject),
                    TextId = s.TextId,
                };
                _mirrors[s.Id] = m;
            }

            if (_mirrors.TryGetValue("craft", out var c))
                _craftButton = c.Native != null ? c.Native.GetComponent<Button>() : null;

            // 状态图标行（moodles）：Canvas 下、MainView 的**兄弟**节点，运行时动态生成子节点。
            _moodlesRoot = FindPath(_canvas, "Moodles");
            if (_moodlesRoot == null)
                Log?.LogWarning("[CuRmlGUI] hud: Moodles root not found -> buff/状态图标不会被镜像");
        }

        /// <summary>读一个节点上的文本组件（TMP 优先，UGUI Text 兜底）。</summary>
        private static Component TextOf(GameObject go)
        {
            var tmp = go.GetComponent<TextMeshProUGUI>();
            if (tmp != null) return tmp;
            var u = go.GetComponent<UnityEngine.UI.Text>();
            return u != null ? (Component)u : null;
        }

        /// <summary>根 + 全部后代（每帧隐藏用，一次性收好，免得每帧 GetComponentInChildren）。</summary>
        private static GameObject[] Subtree(GameObject root)
        {
            var all = root.GetComponentsInChildren<Transform>(true);
            var list = new GameObject[all.Length];
            for (int i = 0; i < all.Length; i++) list[i] = all[i].gameObject;
            return list;
        }

        /// <summary>在 <paramref name="root"/> 及其后代里按名字深度优先查找（作用域限在该子树内）。</summary>
        private static Transform FindDeep(Transform root, string name)
        {
            if (root == null) return null;
            if (root.name == name) return root;
            for (int i = 0; i < root.childCount; i++)
            {
                var r = FindDeep(root.GetChild(i), name);
                if (r != null) return r;
            }
            return null;
        }

        /// <summary>
        /// 按**精确路径**定位：每段在上一段的作用域内深度优先查找。
        /// 用作用域而不是「全树扁平搜」，是为了避免同名节点（比如多个面板里都有
        /// <c>Icon</c> / <c>Back1</c>）被找错 —— 路径本身就声明了它在哪一层。
        /// </summary>
        private static Transform FindPath(Transform root, string path)
        {
            if (root == null || string.IsNullOrEmpty(path)) return null;
            string[] segs = path.Split('/');
            Transform cur = root;
            for (int i = 0; i < segs.Length && cur != null; i++)
                cur = FindDeep(cur, segs[i]);
            return cur;
        }

        // ------------------------------------------------------------------ 每帧同步

        /// <summary>
        /// 遍历 Specs 表，把每条规则同步成：隐藏原版 → 保证元素存在 → 摆几何 → 同步文本/显隐。
        /// 这是 HUD 镜像的<b>唯一</b>入口；加一件只改 Specs，不改这里。
        /// </summary>
        private void SyncMirror()
        {
            foreach (var s in HudDocument.Specs)
            {
                if (!_mirrors.TryGetValue(s.Id, out Mirror m)) continue;

                HideNative(m);
                EnsureElement(s, m);
                Place(m);
                SyncText(s, m);
                SyncVisible(s.Id, m.Native, ref m.Shown);
            }
        }

        /// <summary>
        /// 按角色建出镜像元素（幂等）。
        /// TextOnly 建 <c>&lt;div class="hud"&gt;</c> + 文本子元素；
        /// GlassPlate 建 <c>&lt;div class="hud glass"&gt;</c>；
        /// GlassButton 建 <c>&lt;button class="hud glassBtn"&gt;</c> + 图标子元素。
        /// </summary>
        private void EnsureElement(HudSpec s, Mirror m)
        {
            if (_view.HasElement(s.Id)) return;

            if (s.Role == HudRole.GlassButton)
            {
                if (_view.CreateElement(null, "button", s.Id, "hud " + s.Css))
                    _view.CreateElement(s.Id, "div", s.Id + "ico", "ico");
            }
            else
            {
                string cls = s.Role == HudRole.GlassPlate ? "hud " + s.Css : "hud";
                if (!_view.CreateElement(null, "div", s.Id, cls)) return;

                if (s.Role == HudRole.TextOnly && !string.IsNullOrEmpty(s.TextId))
                {
                    // 文本子元素：字号 / 对齐从原版 TMP 实时读，不写死
                    if (_view.CreateElement(s.Id, "div", s.TextId, "line"))
                    {
                        _view.SetElementProperty(s.TextId, "font-size", Fmt(FontSize(m.Text)) + "px");
                        _view.SetElementProperty(s.TextId, "text-align", AlignOf(m.Text));
                    }
                }
            }
        }

        /// <summary>
        /// 从原版 RectTransform 的世界角点算出几何并写进 DOM。
        /// <para>
        /// 坐标统一走一条路：<b>世界角点 → 屏幕像素 → ÷uiScale 回参考分辨率</b>。
        /// 文本元素同时把 <c>line-height</c> 设成盒子高度 —— 原版 TMP 在盒子里垂直居中，
        /// 不这么做我们的文字会压在盒子顶部（这就是之前 Status 文本「错位」的原因）。
        /// </para>
        /// </summary>
        private void Place(Mirror m)
        {
            string id = m.Id;
            string key = RectKey(m.Native);
            if (m.Rect == key) return;
            m.Rect = key;

            var corners = new Vector3[4];
            (m.Native as RectTransform).GetWorldCorners(corners);
            Vector2 tl = RectTransformUtility.WorldToScreenPoint(null, corners[1]);
            Vector2 br = RectTransformUtility.WorldToScreenPoint(null, corners[3]);
            float scale = Mathf.Max(0.01f, UiScale());
            float left = tl.x / scale;
            float top = (Screen.height - tl.y) / scale;
            float w = (br.x - tl.x) / scale;
            float h = (br.y - tl.y) / scale;

            _view.SetElementProperty(id, "left", Fmt(left) + "px");
            _view.SetElementProperty(id, "top", Fmt(top) + "px");
            _view.SetElementProperty(id, "width", Fmt(w) + "px");
            _view.SetElementProperty(id, "height", Fmt(h) + "px");

            // 文本垂直居中：line-height = 盒高（引擎把线盒撑到该高度，文字落在中线）
            string tid = m.TextId;
            if (!string.IsNullOrEmpty(tid))
                _view.SetElementProperty(tid, "line-height", Fmt(h) + "px");
        }

        /// <summary>原版 RectTransform 的世界角点 → 一个可比较的几何键（没变就别重写 DOM）。</summary>
        private string RectKey(Transform t)
        {
            if (t is RectTransform rt)
            {
                var c = new Vector3[4];
                rt.GetWorldCorners(c);
                Vector2 tl = RectTransformUtility.WorldToScreenPoint(null, c[1]);
                Vector2 br = RectTransformUtility.WorldToScreenPoint(null, c[3]);
                return tl.x + "," + tl.y + "," + br.x + "," + br.y + "," + _h;
            }
            return "-1";
        }

        /// <summary>隐藏原版渲染：关掉 <see cref="Mirror.Hide"/> 里每个节点自己的渲染（不含其子节点）。</summary>
        private static void HideNative(Mirror m)
        {
            if (m.Hide == null) return;
            for (int i = 0; i < m.Hide.Length; i++) HideRoot(m.Hide[i]);
        }

        /// <summary>
        /// 关掉一个节点<b>自己</b>的渲染。
        /// 走组件级隐藏：把 <c>Graphic</c> / <c>Text</c> / <c>TextMeshPro</c> 的颜色透明掉，
        /// 再顺手置 <c>cull</c> 兜底。<c>GameObject</c> 保持 active，文本数据源照常能读。
        /// </summary>
        private static void HideRoot(GameObject go)
        {
            if (go == null) return;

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

        /// <summary>文本值变了才写 DOM；空文本不显（避免凭空多出一行）。</summary>
        private void SyncText(HudSpec s, Mirror m)
        {
            if (s.Role != HudRole.TextOnly || string.IsNullOrEmpty(s.TextId)) return;
            string t = ReadText(m.Text);
            if (m.TextCache == t) return;
            m.TextCache = t;
            _view.SetElementText(s.TextId, t);
        }

        /// <summary>把原版 activeInHierarchy 同步成 display:none / 显示。避免凭空多出来的元素。</summary>
        private void SyncVisible(string id, Transform t, ref bool shown)
        {
            bool active = t != null && t.gameObject.activeInHierarchy;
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

        // ------------------------------------------------------------------ 状态图标行（moodles）

        /// <summary>
        /// 为每个原版 moodle 补一块玻璃底，并把原版「黑底白框」底板改成透明（保留内层图标 + tooltip）。
        ///
        /// <para>moodles 是运行时动态生成的（<c>MoodleManager.AddMoodle</c>，每 ~0.5s 清空重建），
        /// 所以这里用<b>结构动态 DOM</b>（<see cref="WebGuiView.CreateElement"/>）按 moodle 的
        /// <c>type</c> 建一一对应的玻璃块，跨重建不闪烁；位置与 HUD 同一条路（世界角点 ÷uiScale），
        /// 兼容任意运行时布局（横排 / 侧边栏）。</para>
        /// </summary>
        private void SyncMoodles()
        {
            var root = _moodlesRoot;
            if (root == null)
            {
                root = _moodlesRoot = FindPath(_canvas, "Moodles");
                if (root == null) return;
            }

            var seen = new HashSet<string>();
            for (int i = 0; i < root.childCount; i++)
            {
                Transform child = root.GetChild(i);
                var moodle = child.GetComponent<Moodle>();
                if (moodle == null) continue;              // 跳过 bonus "+N" 等非 moodle 节点
                if (string.IsNullOrEmpty(moodle.type)) continue;

                var bg = child.GetComponent<Image>();
                if (bg != null) bg.color = Color.clear;    // 原版「黑底白框」→ 透明，只留内层图标

                string id = "mood_" + moodle.type;
                seen.Add(id);
                if (!_moodles.TryGetValue(id, out Mirror m))
                {
                    m = new Mirror { Id = id, Native = child };
                    _moodles[id] = m;
                }
                else
                {
                    m.Native = child;                    // 重建后是别的 GameObject
                }

                if (!_view.HasElement(id)) _view.CreateElement(null, "div", id, "moodTile");

                m.Rect = null;                            // 强制重算几何（重建后位置可能变）
                Place(m);

                // 原版在 woundView 打开且 showSideMoodles 为假时会 disable 底板 → 同步隐藏
                SyncVisible(id, child, ref m.Shown);
                _view.SetElementProperty(id, "display", bg != null && bg.enabled ? "" : "none");
            }

            // 删除已经消失的 moodle 的玻璃块
            if (_moodles.Count == seen.Count) return;
            foreach (var kv in _moodles)
            {
                if (!seen.Contains(kv.Key))
                {
                    _view.RemoveElement(kv.Key);
                    _moodles.Remove(kv.Key);
                }
            }
        }

        // ------------------------------------------------------------------ 布局参数读取

        /// <summary>从原版 TMP 组件读字号（fallback 20px）。</summary>
        private static float FontSize(Component c)
        {
            if (c is TextMeshProUGUI t) return Mathf.Max(6f, t.fontSize);
            if (c is UnityEngine.UI.Text u) return Mathf.Max(6f, u.fontSize);
            return 20f;
        }

        /// <summary>从原版 TMP 读对齐（fallback center）。</summary>
        private static string AlignOf(Component c)
        {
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

        // ------------------------------------------------------------------ 输入

        private void OnElement(string type, string id)
        {
            // 点击代理：玻璃按钮是我们的元素，点它要转发给原版 Button
            if (type != "click" || id != "craft" || _craftButton == null) return;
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

        private static string Fmt(float v)
        {
            return ((float)Math.Round(v * 100f) / 100f).ToString("0.##", CultureInfo.InvariantCulture);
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