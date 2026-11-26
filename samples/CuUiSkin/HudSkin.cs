using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using BepInEx.Logging;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

using CuRmlGUI;
using CuRmlGUI.Render;

namespace CuUiSkin
{
    /// <summary>
    /// HUD 常驻件（<c>MainView</c> 下）→ RmlUi 玻璃（磨砂）。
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
            public bool Active;         // 原版节点当前 activeInHierarchy（诊断用）
        }

        private readonly Dictionary<string, Mirror> _mirrors =
            new Dictionary<string, Mirror>();
        private readonly Dictionary<string, Mirror> _moodles =
            new Dictionary<string, Mirror>();

        private Button _craftButton;

        private Transform _moodlesRoot;   // 状态图标行的原版容器（运行时动态生成子节点）

        /// <summary>诊断日志开关：定位镜像几何画到哪去了。定位完改回 false。</summary>
        private static readonly bool Diagnose = true;

        /// <summary>诊断快照上限：只打前几次（避免刷屏），定位完把 Diagnose 改回 false。</summary>
        private const int DiagnoseMaxLogs = 300;
        private int _diagLogs;

        /// <summary>诊断节流：DocRect 拒绝巨盒/非有限矩形时的最近一次日志时间（秒）。</summary>
        private float _lastRejectLog = -10f;

        /// <summary>诊断开关：镜像整体开/关。用来判断「画面上剩下的东西是不是我画的」。验证完改回 true。</summary>
        private static readonly bool MirrorEnabled = true;

        /// <summary>
        /// HUD 里接<b>真液态折射层</b>的镜像元素 id（GlassPlate / GlassButton）。
        /// 这是固定集合：<c>GpuGlassLayer.Attach</c> 一次性登记，几何每帧由
        /// <c>UpdateGpuGlass → TryGetElementRect</c> 同步。moodles 动态块（运行时重建、
        /// id 不固定）不在其列，保留 CSS 假玻璃。
        /// </summary>
        private static readonly string[] HudGlassIds =
        {
            "holdplate", "gunmenu", "craft", "craftback1", "craftback2", "craftback3",
        };

        private float _diag = 1f;

        // F9 连拍诊断：相机移动 / 元素盒变化时逐帧导出 view+glass，捕获「铺满 / 一列」真实故障帧。
        // 静止按 F10 只能拍到正常帧，bug 随相机运动，所以必须连拍。定位完删除整套 F9 逻辑。
        private bool _burst;          // F9 开关
        private int _burstFrame;      // 已连拍帧计数
        private string _burstDir;
        private const int BurstKeep = 40;   // 只保留最近 N 帧（每帧 3 张 PNG，防磁盘爆掉）
        private const int BurstScreenEvery = 5; // 每 5 帧抓一张真实屏幕（CaptureScreenshot 代价高）

        private void Update()
        {
            if (!EnsureCanvas()) return;

            // 诊断开关：关掉镜像整体跑一次，用来判断画面上剩下的东西「是不是我画的」。
            // 用 static readonly（非 const）避免关掉时产生 CS0162「不可达代码」警告。
            if (!MirrorEnabled) return;

            if (!_loaded) Init();
            if (_view == null) return;

            int w = Mathf.Max(1, Screen.width), h = Mathf.Max(1, Screen.height);
            if (w != _w || h != _h) { _w = w; _h = h; _view.SetSize(w, h, UiScale()); }

            // 同步可能因原版节点被销毁 / 集合变动等抛异常；**绝不能让异常阻断 _view.Update()**，
            // 否则视图当帧不重绘 → 画面永远是空白（这就是「无 UI」的直接机制）。
            // 每个同步各自兜住异常，最后无条件执行 _view.Update()。
            try { SyncMirror(); }
            catch (Exception e) { Log?.LogError("[CuRmlGUI] HudSkin SyncMirror: " + e); }

            try { SyncMoodles(); }
            catch (Exception e) { Log?.LogError("[CuRmlGUI] HudSkin SyncMoodles: " + e); }

            try { _view.Update(); ForwardMouse(); }
            catch (Exception e) { Log?.LogError("[CuRmlGUI] HudSkin: " + e); }

            // 诊断：F9 开关连拍，F10 单帧导出。定位「几何正常但真机铺满 / 一列」。
            if (Input.GetKeyDown(KeyCode.F9)) ToggleBurst();
            if (Input.GetKeyDown(KeyCode.F10)) DumpSingle();

            // 连拍进行中：每帧导出当前视图 + 玻璃层，并记录元素盒，捕获运动中的故障帧。
            if (_burst) BurstStep();
        }

        /// <summary>F10：把当前视图纹理 + 玻璃层导出成 PNG（单帧），并抓一张真实屏幕。</summary>
        private void DumpSingle()
        {
            try
            {
                string dir = System.IO.Path.Combine(
                    System.Environment.GetFolderPath(System.Environment.SpecialFolder.Desktop), "CuUiSkin_dump");
                string rects = _view.DumpDiagnostics(dir);
                // 实际屏幕（游戏 + 我们 UI）：帧末异步保存，最直观还原用户所见。
                try { ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(dir, "screen.png")); }
                catch (Exception e2) { Log?.LogWarning("[CuRmlGUI] F10 screen: " + e2.Message); }
                Log?.LogInfo("[CuRmlGUI] F10 dump → " + dir + " rects=[" + rects + "]");
            }
            catch (Exception e) { Log?.LogError("[CuRmlGUI] F10 dump: " + e); }
        }

        /// <summary>F9：开关连拍。开时清空 burst 目录并重置帧计数。</summary>
        private void ToggleBurst()
        {
            if (!_burst)
            {
                _burst = true;
                _burstFrame = 0;
                _burstDir = System.IO.Path.Combine(
                    System.Environment.GetFolderPath(System.Environment.SpecialFolder.Desktop),
                    "CuUiSkin_dump", "burst");
                try
                {
                    if (System.IO.Directory.Exists(_burstDir)) System.IO.Directory.Delete(_burstDir, true);
                    System.IO.Directory.CreateDirectory(_burstDir);
                }
                catch (Exception e) { Log?.LogWarning("[CuRmlGUI] F9 burst reset: " + e.Message); }
                Log?.LogInfo("[CuRmlGUI] F9 burst ON → " + _burstDir);
            }
            else
            {
                _burst = false;
                Log?.LogInfo("[CuRmlGUI] F9 burst OFF frames=" + _burstFrame);
            }
        }

        /// <summary>连拍一帧：导出 view+glass PNG，记录元素盒，清理超龄帧。</summary>
        private void BurstStep()
        {
            if (_view == null || _burstDir == null) return;
            int k = _burstFrame;
            string prefix = "frame_" + k + "_";
            try
            {
                string rects = _view.DumpDiagnostics(_burstDir, prefix);
                if (k % BurstScreenEvery == 0)
                    ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(_burstDir, prefix + "screen.png"));
                Log?.LogInfo("[CuRmlGUI] burst #" + k + " " + BuildDiagnosticsLine() + " glass=[" + rects + "]");
                CleanupBurst(k);
                _burstFrame++;
            }
            catch (Exception e) { Log?.LogError("[CuRmlGUI] F9 burst: " + e); }
        }

        /// <summary>删除超过 BurstKeep 帧的旧连拍 PNG，只留最近一段（防磁盘被连拍塞爆）。</summary>
        private void CleanupBurst(int current)
        {
            if (_burstDir == null) return;
            int removeUpTo = current - BurstKeep;
            if (removeUpTo < 0) return;
            foreach (var f in System.IO.Directory.GetFiles(_burstDir, "frame_*"))
            {
                string name = System.IO.Path.GetFileNameWithoutExtension(f); // frame_12_view → 取 12
                string[] parts = name.Split('_');
                if (parts.Length < 2) continue;
                if (int.TryParse(parts[1], out int j) && j < removeUpTo)
                {
                    try { System.IO.File.Delete(f); } catch { }
                }
            }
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

            // 画布类型诊断：判断镜像投影是否正确。Overlay 的世界坐标=屏幕像素，不应再过
            // 相机投影（否则双投影 → 巨盒）；Camera/World 才需要 worldCamera 投影。
            try
            {
                var gcanvas = global::PlayerCamera.main != null ? global::PlayerCamera.main.mainCanvas : null;
                Log?.LogInfo("[CuRmlGUI] canvas renderMode=" + (gcanvas != null ? gcanvas.renderMode.ToString() : "null")
                    + " worldCamera=" + (gcanvas != null && gcanvas.worldCamera != null ? gcanvas.worldCamera.name : "null")
                    + " uiScale=" + Fmt(UiScale()) + " screen=" + Screen.width + "x" + Screen.height
                    + " ortho=" + (Camera.main != null ? Camera.main.orthographic.ToString() : "n/a")
                    + " orthoSize=" + (Camera.main != null ? Fmt(Camera.main.orthographicSize) : "n/a"));
            }
            catch (Exception ex) { Log?.LogInfo("[CuRmlGUI] canvas diag failed: " + ex.Message); }

            string rml, css;
            HudDocument.Build(_family, out rml, out css);
            bool ok = _view.LoadDocument(rml, css);

            // HUD 玻璃板（GlassPlate / GlassButton）接**真液态折射层**：当帧抓屏直通、不走模糊。
            // 固定 id 一次性登记，几何每帧由 UpdateGpuGlass→TryGetElementRect 同步，窗口缩放 /
            // 运行时移动都自动跟随。圆角贴合 HUD CSS 主圆角（.glass 14px；craft 的 .glassBtn 是
            // 16px，差 2px 可接受）。moodles 动态块不在此列，保留 CSS 假玻璃。
            var hudGlass = _view.EnableGpuGlass(HudGlassIds, GlassMode.Liquid);
            hudGlass.CapsuleRadius = false;
            hudGlass.CornerRadius = 14;
            // HUD 常驻、背景在动：每帧抓屏做折射（用户已确认接受此成本）。
            hudGlass.StaticSource = false;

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

        /// <summary>全部后代（诊断用，带节点预算，避免大 Canvas 上无谓遍历）。</summary>
        private static IEnumerable<Transform> AllDescendants(Transform root)
        {
            if (root == null) yield break;
            for (int i = 0; i < root.childCount; i++)
            {
                Transform c = root.GetChild(i);
                yield return c;
                foreach (Transform d in AllDescendants(c)) yield return d;
            }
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
                m.Active = m.Native != null && m.Native.gameObject.activeInHierarchy;
            }

            // 诊断开关：定位「镜像元素画到哪去了」。定位完把 Diagnose 改回 false 即可。
            _diag -= Time.unscaledDeltaTime;
            if (Diagnose && _diag <= 0f && _diagLogs < DiagnoseMaxLogs)
            {
                _diag = 1f;
                _diagLogs++;
                LogDiagnostics();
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

        // ------------------------------------------------------------------ 诊断

        /// <summary>
        /// 每秒一行，把「引擎实际算出的几何」打出来：原版是否 active、我们算出的 rect、
        /// 我们是否真的拥有该 DOM 元素。这是定位「镜像画到哪去了」的唯一可靠依据 ——
        /// 不看日志猜坐标没有意义。诊断完把 <see cref="Diagnose"/> 改回 false。
        /// </summary>
        private void LogDiagnostics()
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("[CuRmlGUI] diag uiScale=").Append(Fmt(UiScale()))
              .Append(" screen=").Append(_w).Append("x").Append(_h);

            foreach (var s in HudDocument.Specs)
            {
                if (!_mirrors.TryGetValue(s.Id, out Mirror m))
                {
                    sb.Append(" | ").Append(s.Id).Append("=未解析");
                    continue;
                }
                if (!DocRect(m.Native, out float l, out float t, out float w, out float h, out _))
                {
                    sb.Append(" | ").Append(s.Id).Append("=非RT");
                    continue;
                }
                sb.Append(" | ").Append(s.Id)
                  .Append("(").Append(s.NativeName).Append(")")
                  .Append(m.Active ? " act" : " off")
                  .Append(_view.HasElement(s.Id) ? "" : " !!noelem")
                  .Append(" [").Append(Fmt(l)).Append(",").Append(Fmt(t))
                  .Append(",").Append(Fmt(w)).Append(",").Append(Fmt(h)).Append("]");

                // 回读引擎实际排版出的盒子：「我想画在哪」vs「引擎真的画在哪」
                if (_view.GetElementRect(s.Id, out Rect dr))
                    sb.Append(" →(").Append(Fmt(dr.x)).Append(",").Append(Fmt(dr.y))
                      .Append(",").Append(Fmt(dr.width)).Append(",").Append(Fmt(dr.height)).Append(")");
                else
                    sb.Append(" →无盒子");
            }

            sb.Append(" | moodles=").Append(_moodlesRoot != null ? _moodlesRoot.childCount : -1);
            if (_moodlesRoot != null)
            {
                int n = 0;
                for (int i = 0; i < _moodlesRoot.childCount && n < 4; i++)
                {
                    Transform c = _moodlesRoot.GetChild(i);
                    var md = c.GetComponent<Moodle>();
                    if (md == null) continue;
                    if (DocRect(c, out float l, out float t, out float w, out float h, out _))
                        sb.Append(" [").Append(md.type).Append(":")
                          .Append(Fmt(l)).Append(",").Append(Fmt(t))
                          .Append(",").Append(Fmt(w)).Append(",").Append(Fmt(h)).Append("]");
                    n++;
                }
            }
            Log?.LogInfo(sb.ToString());

            // 左侧列（x<240）上比它大的原生节点：用来给「不是我镜像出来的东西」定名
            int printed = 0, budget = 4000;
            foreach (Transform d in AllDescendants(_canvas))
            {
                if (printed >= 12 || --budget <= 0) break;
                if (d == null || d is not RectTransform rt) continue;
                if (!rt.gameObject.activeInHierarchy) continue;
                var c = new Vector3[4];
                rt.GetWorldCorners(c);
                float x0 = c[0].x, x1 = c[0].x, y0 = c[0].y, y1 = c[0].y;
                for (int i = 1; i < 4; i++)
                {
                    if (c[i].x < x0) x0 = c[i].x;
                    if (c[i].x > x1) x1 = c[i].x;
                    if (c[i].y < y0) y0 = c[i].y;
                    if (c[i].y > y1) y1 = c[i].y;
                }
                float px0 = RectTransformUtility.WorldToScreenPoint(null, new Vector3(x0, y1, 0f)).x;
                float pw = (x1 - x0);
                float ph = (y1 - y0);
                if (px0 > 240f || pw < 40f || ph < 40f) continue;
                Log?.LogInfo("[CuRmlGUI] diag leftcol: " + d.name + " screen=("
                    + Fmt(px0) + "," + Fmt(Screen.height - RectTransformUtility.WorldToScreenPoint(null, new Vector3(x0, y1, 0f)).y)
                    + ") size=" + Fmt(pw) + "x" + Fmt(ph));
                printed++;
            }
        }

        /// <summary>
        /// 连拍专用：一行紧凑诊断（元素盒 + moodles + 左侧列原生大件），供 F9 逐帧记录。
        /// 与 <see cref="LogDiagnostics"/> 逻辑一致，但全部拼进一个字符串，避免逐帧刷屏多行。
        /// </summary>
        private string BuildDiagnosticsLine()
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("uiScale=").Append(Fmt(UiScale()))
              .Append(" screen=").Append(_w).Append("x").Append(_h);

            foreach (var s in HudDocument.Specs)
            {
                if (!_mirrors.TryGetValue(s.Id, out Mirror m))
                {
                    sb.Append(" | ").Append(s.Id).Append("=未解析");
                    continue;
                }
                if (!DocRect(m.Native, out float l, out float t, out float w, out float h, out _))
                {
                    sb.Append(" | ").Append(s.Id).Append("=非RT");
                    continue;
                }
                sb.Append(" | ").Append(s.Id)
                  .Append(m.Active ? " act" : " off")
                  .Append(_view.HasElement(s.Id) ? "" : " !!noelem")
                  .Append(" [").Append(Fmt(l)).Append(",").Append(Fmt(t))
                  .Append(",").Append(Fmt(w)).Append(",").Append(Fmt(h)).Append("]");
                if (_view.GetElementRect(s.Id, out Rect dr))
                    sb.Append("→(").Append(Fmt(dr.x)).Append(",").Append(Fmt(dr.y))
                      .Append(",").Append(Fmt(dr.width)).Append(",").Append(Fmt(dr.height)).Append(")");
                else
                    sb.Append("→无盒");
            }

            sb.Append(" | moodles=").Append(_moodlesRoot != null ? _moodlesRoot.childCount : -1);
            if (_moodlesRoot != null)
            {
                int n = 0;
                for (int i = 0; i < _moodlesRoot.childCount && n < 4; i++)
                {
                    Transform c = _moodlesRoot.GetChild(i);
                    var md = c.GetComponent<Moodle>();
                    if (md == null) continue;
                    if (DocRect(c, out float l, out float t, out float w, out float h, out _))
                        sb.Append(" [").Append(md.type).Append(":")
                          .Append(Fmt(l)).Append(",").Append(Fmt(t))
                          .Append(",").Append(Fmt(w)).Append(",").Append(Fmt(h)).Append("]");
                    n++;
                }
            }

            // 左侧列（x<240）上的原生大件：给「不是我镜像出来的东西」定名
            sb.Append(" | leftcol:");
            int printed = 0, budget = 4000;
            foreach (Transform d in AllDescendants(_canvas))
            {
                if (printed >= 12 || --budget <= 0) break;
                if (d == null || d is not RectTransform rt) continue;
                if (!rt.gameObject.activeInHierarchy) continue;
                var c = new Vector3[4];
                rt.GetWorldCorners(c);
                float x0 = c[0].x, x1 = c[0].x, y0 = c[0].y, y1 = c[0].y;
                for (int i = 1; i < 4; i++)
                {
                    if (c[i].x < x0) x0 = c[i].x;
                    if (c[i].x > x1) x1 = c[i].x;
                    if (c[i].y < y0) y0 = c[i].y;
                    if (c[i].y > y1) y1 = c[i].y;
                }
                float px0 = RectTransformUtility.WorldToScreenPoint(null, new Vector3(x0, y1, 0f)).x;
                float pw = (x1 - x0);
                float ph = (y1 - y0);
                if (px0 > 240f || pw < 40f || ph < 40f) continue;
                sb.Append(" ").Append(d.name).Append("(").Append(Fmt(px0)).Append(",")
                  .Append(Fmt(Screen.height - RectTransformUtility.WorldToScreenPoint(null, new Vector3(x0, y1, 0f)).y))
                  .Append(",").Append(Fmt(pw)).Append("x").Append(Fmt(ph)).Append(")");
                printed++;
            }
            return sb.ToString();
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
            if (!DocRect(m.Native, out float l, out float tp, out float w, out float h, out string key)) return;
            if (m.Rect == key) return;
            m.Rect = key;
            WriteRect(m, l, tp, w, h);
        }

        /// <summary>把算好的参考分辨率几何写进 DOM（含文本的 line-height 垂直居中）。</summary>
        private void WriteRect(Mirror m, float l, float tp, float w, float h)
        {
            _view.SetElementProperty(m.Id, "left", Fmt(l) + "px");
            _view.SetElementProperty(m.Id, "top", Fmt(tp) + "px");
            _view.SetElementProperty(m.Id, "width", Fmt(w) + "px");
            _view.SetElementProperty(m.Id, "height", Fmt(h) + "px");

            // 文本垂直居中：line-height = 盒高（引擎把线盒撑到该高度，文字落在中线）
            if (!string.IsNullOrEmpty(m.TextId))
                _view.SetElementProperty(m.TextId, "line-height", Fmt(h) + "px");
        }

        /// <summary>
        /// 世界角点 → 参考分辨率（屏幕 px ÷ uiScale）的 left/top/width/height，附带一个可比较的几何键。
        /// 不是 RectTransform 时返回 false。
        /// <para>
        /// <b>对四个角点取 min/max，不依赖角点顺序。</b>Unity 的 <c>GetWorldCorners</c> 返回顺序
        /// 是 <c>[1]</c>=左上、<c>[3]</c>=<b>右下</b>（不是右上），按「[1] 是左上、[3] 是右上」算高度
        /// 会得到<b>恒负</b>的高度 —— 实测所有镜像元素都写成 <c>height: -25.89px</c>，
        /// 合成按钮因此被严重变形。取 min/max 后与顺序无关，也天然兼容负缩放。
        /// </para>
        /// </summary>
        private bool DocRect(Transform t, out float l, out float tp, out float w, out float h, out string key)
        {
            l = tp = w = h = 0f;
            key = null;
            // 注意：t 可能是「已销毁」的 Transform（世界重载 / HUD 重建后，缓存的原版节点被销毁）。
            // 此时 Unity 的 == 对销毁对象返回 true（fake null），而 `is not RectTransform` 仍为 false
            // （托管包装还在），会继续走到 GetWorldCorners → 原生访问 NRE。所以先判 t == null。
            if (t == null) return false;
            if (t is not RectTransform rt) return false;

            var c = new Vector3[4];
            rt.GetWorldCorners(c);

            // 把全部 4 个角点都投影到屏幕空间，取屏幕 AABB。
            // 旧实现只投影左上角得 l/tp，宽高却用「世界空间 AABB 尺寸」——两者不一致：
            // 位置随相机投影变化、尺寸却固定在世界空间；相机移动 / 透视 / 点落在相机后方时，
            // 投影退化 → 宽高错位、形变，甚至把元素盒拉成一条 / 铺满整屏（玻璃折射网格 +
            // CSS 背景/box-shadow 一起铺满）。统一用投影后的屏幕 AABB，位置与尺寸同源、相机一致。
            float minX = float.MaxValue, maxX = float.MinValue, minY = float.MaxValue, maxY = float.MinValue;
            for (int i = 0; i < 4; i++)
            {
                Vector2 sp = RectTransformUtility.WorldToScreenPoint(null, c[i]);
                // 投影退化 / 相机后方 / 非有限值：直接拒绝，保留上一次正确盒子，不写巨盒。
                if (float.IsNaN(sp.x) || float.IsInfinity(sp.x) ||
                    float.IsNaN(sp.y) || float.IsInfinity(sp.y))
                {
                    LogReject(t, sp.x, sp.y, 0f, 0f);
                    return false;
                }
                if (sp.x < minX) minX = sp.x;
                if (sp.x > maxX) maxX = sp.x;
                if (sp.y < minY) minY = sp.y;
                if (sp.y > maxY) maxY = sp.y;
            }

            float sw = maxX - minX, sh = maxY - minY;

            // 投影结果异常大（相机贴近 / 后方 / 布局动画中间态 / 锚点拉伸）→ 拒绝，保留上一次
            // 正确盒子（Place 不写 → 元素盒不变），玻璃折射网格 + CSS 背景/box-shadow 不铺满整屏。
            if (sw > Screen.width + 0.5f || sh > Screen.height + 0.5f)
            {
                LogReject(t, sw, sh, minX, maxX);
                return false;
            }

            // 屏幕 y 向下增长：屏幕最小 y 对应屏幕最上沿（WorldToScreenPoint 的 y 从下往上）。
            float s = Mathf.Max(0.01f, UiScale());
            l = minX / s;
            tp = (Screen.height - maxY) / s;
            w = sw / s;
            h = sh / s;
            key = minX + "," + minY + "," + maxX + "," + maxY + "," + _h + "," + s;
            return true;
        }

        /// <summary>
        /// 诊断：DocRect 拒绝投影退化 / 巨盒矩形时打印一次（节流 1 次/秒），
        /// 便于在游戏里确认「相机移动触发投影退化 → 被拒绝 → 保留上一次盒子」确实发生。
        /// </summary>
        private void LogReject(Transform t, float a, float b, float c, float d)
        {
            if (Log == null) return;
            float now = Time.unscaledTime;
            if (now - _lastRejectLog < 1f) return;
            _lastRejectLog = now;
            Log.LogInfo("[CuRmlGUI] DocRect 拒绝投影退化/巨盒 rect: " + (t ? t.name : "?")
                + " 值=(" + Fmt(a) + "," + Fmt(b) + "," + Fmt(c) + "," + Fmt(d) + ")"
                + " screen=" + Screen.width + "x" + Screen.height + " uiScale=" + Fmt(UiScale()));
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
            if (c == null) return "";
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
                    m.Rect = null;                       // 重建后位置可能变 → 强制重算一次几何
                }

                if (!_view.HasElement(id)) _view.CreateElement(null, "div", id, "moodTile");

                Place(m);

                // 原版在 woundView 打开且 showSideMoodles 为假时会 disable 底板 → 同步隐藏。
                // 单一判据：bg.enabled（原版就是靠它显隐）。display 只在目标值变化时写，
                // 用 m.Shown 做缓存 —— 每帧不再重复样式重算 + RequestRender。
                bool show = bg != null && bg.enabled;
                if (show != m.Shown)
                {
                    m.Shown = show;
                    _view.SetElementProperty(id, "display", show ? "" : "none");
                }
            }

            // 删除已经消失的 moodle 的玻璃块。
            // 注意：不能在 foreach (_moodles) 里直接 Remove —— 那会抛
            // InvalidOperationException（Collection was modified），并把异常抛出 Update，
            // 导致 _view.Update() 当帧不执行。先收集过期 key，循环结束再删。
            if (_moodles.Count == seen.Count) return;
            List<string> stale = null;
            foreach (var kv in _moodles)
            {
                if (seen.Contains(kv.Key)) continue;
                _view.RemoveElement(kv.Key);
                (stale ?? (stale = new List<string>())).Add(kv.Key);
            }
            if (stale != null)
                for (int i = 0; i < stale.Count; i++) _moodles.Remove(stale[i]);
        }

        // ------------------------------------------------------------------ 布局参数读取

        /// <summary>从原版 TMP 组件读字号（fallback 20px）。</summary>
        private static float FontSize(Component c)
        {
            if (c == null) return 20f;
            if (c is TextMeshProUGUI t) return Mathf.Max(6f, t.fontSize);
            if (c is UnityEngine.UI.Text u) return Mathf.Max(6f, u.fontSize);
            return 20f;
        }

        /// <summary>从原版 TMP 读对齐（fallback center）。</summary>
        private static string AlignOf(Component c)
        {
            if (c == null) return "center";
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
            // 字体由提供者 CuRmlGUI 随插件发行（plugins/CuRmlGUI/assets/fonts），
            // 用 WebGuiFonts 指向它，避免消费端重复拷贝 815KB 的 CJK 子集。
            // 原版 UI 字体是 UniFont（unifont-17.0.04）。curmlgui-cjk.otf 就是它的子集
            // （含 Latin + GB2312），family 名 Unifont。
            string uni = WebGuiFonts.CjkPath;
            if (File.Exists(uni) && _view.LoadFont(uni))
            {
                _family = "Unifont";
                return;
            }

            // 兜底
            string latin = WebGuiFonts.LatinPath;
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