using System;
using System.IO;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.UI;

namespace CuRmlGUI.UiSkin
{
    /// <summary>
    /// 暂停菜单替代（规范 CuRmlGUI API + 纯 RML/CSS）：
    ///   view.LoadDocument(rml, css) / EnableGpuGlass / Update / PresentOnGui / ElementEvent
    /// <para>
    /// **位置**取自 Prefab 的 RectTransform（anchoredPosition），**不做**固定写死：
    /// 左/中/右三个槽位由 x 坐标判定；每个槽位是哪个功能由该按钮自己的
    /// <c>Button.onClick.GetPersistentMethodName(0)</c>（Settings / TryQuit / TryTogglePause）反推。
    /// （Prefab 里子物体叫 Return/Suicide/Settings，但名字和实际贴图/位置并不对应，按名字会做反。）
    /// </para>
    /// <para>
    /// **入场动效**逐帧按 <c>PauseHandler.pauseProgress</c> 复现原版：按钮 InOutQuint 缩放 + 位移，
    /// 面板 OutCubic 缩放，黑幕 InOutCubic 淡入。用改宽度/圆角/外边距（而不是 transform）实现，
    /// 让 GPU 磨砂网格（读元素盒）跟着一起缩放。
    /// </para>
    /// </summary>
    public sealed class PauseMenuSkin : MonoBehaviour
    {
        public ManualLogSource Log;

        private sealed class Slot
        {
            public RectTransform Rect;
            public Button Button;
            public int ListIndex;
            public float BaseX;          // Prefab anchoredPosition.x（相对中心，右为正）
            public float BaseY;          // Prefab anchoredPosition.y（上为正）→ CSS 用 -BaseY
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
        private float _appliedProgress = -1f;
        private bool _loggedOnce;
        private readonly Slot[] _slots = new Slot[3];       // 0=左 1=中 2=右

        private static readonly string[] SlotIds = { "left", "middle", "right" };

        private void Update()
        {
            var ph = global::PauseHandler.main;
            if (ph == null || !ph.isPaused)
            {
                _pausedNow = false;
                if (_backdropCanvas != null && _backdropCanvas.gameObject.activeSelf)
                    _backdropCanvas.gameObject.SetActive(false);
                _appliedProgress = -1f;
                return;
            }

            if (!_pausedNow) { _pausedSince = Time.unscaledTime; _worldCaptured = false; }

            if (!_loaded) Init();
            if (_view == null) return;

            _pausedNow = true;

            int w = Mathf.Max(1, Screen.width), h = Mathf.Max(1, Screen.height);
            if (w != _w || h != _h)
            {
                _w = w; _h = h;
                _view.SetSize(w, h, UiScale());
                ResizeWorldTarget(w, h);
            }

            HideNative(ph);

            bool settings = IsSettingsOpen();
            ShowUi(!settings);

            // 兜底：若相机回调一直没来（拿不到世界画面），退回抓屏（会连 UI 一起糊，
            // 但至少不是一块黑）。
            if (!_worldCaptured && Time.unscaledTime - _pausedSince > 0.6f && _view.GpuGlass != null
                && _view.GpuGlass.SourceTexture != null)
            {
                _view.GpuGlass.SourceTexture = null;
                Log?.LogInfo("[CuRmlGUI] world capture unavailable -> fallback to screen capture");
            }

            if (!settings)
            {
                if (!_loggedOnce) { _loggedOnce = true; LogSlots(); }
                SyncQuitTint(ph);
                SyncTooltips();
                UpdateText(ph);
                ApplyProgress(ph.pauseProgress);
                UpdateSpot(ph.pauseProgress);
                try { _view.Update(); ForwardMouse(); } catch (Exception e) { Log?.LogError("[CuRmlGUI] PauseMenuSkin: " + e); }
            }
            else
            {
                // 设置页在上：暂停面板隐藏，但背景磨砂/黑幕继续（否则世界会突然变清晰）。
                try { _view.Update(); } catch (Exception e) { Log?.LogError("[CuRmlGUI] PauseMenuSkin: " + e); }
            }
        }

        private void OnGUI()
        {
            if (_view == null) return;
            var ph = global::PauseHandler.main;
            if (ph == null || !ph.isPaused || ph.pauseProgress <= 0.001f) return;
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
            RegisterAllIcons();

            SetupBackdrop();

            _appliedProgress = -1f;
            BuildDocument();
            _loaded = true;
            Log?.LogInfo("[CuRmlGUI] Pause menu replaced (LoadDocument + EnableGpuGlass).");
        }

        // ------------------------------------------------------------------ 背景（只模糊世界）

        private RenderTexture _worldRT;
        private Canvas _backdropCanvas;
        private RawImage _backdropImage;
        private Camera _worldCam;
        private bool _pausedNow;
        private bool _worldCaptured;
        private float _pausedSince;

        /// <summary>
        /// 磨砂源改成「单独渲染的世界画面」+ 低 sortingOrder 的 UGUI 画布：
        /// 这样只有世界被模糊，游戏自身 UI 和其它模组的 UI 保持清晰（原版暂停也是只压暗世界）。
        /// </summary>
        private void SetupBackdrop()
        {
            if (_backdropCanvas != null) return;

            int w = Mathf.Max(1, Screen.width), h = Mathf.Max(1, Screen.height);
            _worldRT = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32) { name = "CuRmlGUI-World" };
            _worldRT.Create();

            var root = new GameObject("CuRmlGUI-Backdrop");
            UnityEngine.Object.DontDestroyOnLoad(root);
            root.SetActive(false);

            _backdropCanvas = root.AddComponent<Canvas>();
            _backdropCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _backdropCanvas.sortingOrder = -30000;   // 在所有游戏 UI 之下

            var imgGo = new GameObject("blur");
            imgGo.transform.SetParent(root.transform, false);
            _backdropImage = imgGo.AddComponent<RawImage>();
            _backdropImage.raycastTarget = false;
            var rt = _backdropImage.rectTransform;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;

            _worldCam = Camera.main;
            if (_worldCam == null)
            {
                var cams = UnityEngine.Object.FindObjectsOfType<Camera>();
                if (cams != null && cams.Length > 0) _worldCam = cams[0];
            }
        }

        private void ResizeWorldTarget(int w, int h)
        {
            if (_worldRT == null || (_worldRT.width == w && _worldRT.height == h)) return;
            _worldRT.Release();
            _worldRT.width = w;
            _worldRT.height = h;
            _worldRT.Create();
        }

        private void OnEnable() { }

        private void Start()
        {
            UnityEngine.Rendering.RenderPipelineManager.endCameraRendering += OnEndCameraRendering;
        }

        private void OnDisable()
        {
            UnityEngine.Rendering.RenderPipelineManager.endCameraRendering -= OnEndCameraRendering;
        }

        /// <summary>
        /// 某个相机渲染结束时，把它的画面拷进 _worldRT。
        /// Overlay 的 UGUI 不在相机渲染里，所以「只模糊世界」自然成立。
        /// </summary>
        private void OnEndCameraRendering(UnityEngine.Rendering.ScriptableRenderContext context, Camera cam)
        {
            if (!_pausedNow || _worldRT == null) return;
            if (_worldCam != null && cam != _worldCam) return;
            if (_backdropCanvas != null && !_backdropCanvas.gameObject.activeSelf) return;

            var prev = RenderTexture.active;
            try { Graphics.Blit(null, _worldRT); _worldCaptured = true; }
            catch (Exception e) { Log?.LogError("[CuRmlGUI] world capture failed: " + e); }
            finally { RenderTexture.active = prev; }
        }

        /// <summary>设置页打开时只隐藏「我们的」面板，背景磨砂/黑幕继续。</summary>
        private bool _uiShown = true;
        private void ShowUi(bool show)
        {
            if (_uiShown == show) return;
            _uiShown = show;
            _view.SetElementProperty("ui", "display", show ? "" : "none");
        }

        private void RegisterAllIcons()
        {
            // 自爆 5 段着色（等价原版给 Image 换 color），别的都是单张。
            for (int i = 0; i <= 4; i++) RegisterIcon("suicide" + i);
            RegisterIcon("return");
            RegisterIcon("settings");
            RegisterIcon("exit");
            RegisterIcon("suicide");
            RegisterIcon("spot");   // 跟随鼠标的光斑
        }

        private bool RegisterIcon(string name)
        {
            byte[] rgba = IconAssets.Load(name);
            int size = IconAssets.SizeOf(name);
            return rgba != null && _view.RegisterTexture("icon:" + name, size, size, rgba);
        }

        /// <summary>把 Prefab 的三个按钮按 x 归到左/中/右槽位，并读各自的 onClick 方法名确认功能。</summary>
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
                var s = new Slot
                {
                    Rect = rt,
                    Button = btn,
                    ListIndex = i,
                    BaseX = rt.anchoredPosition.x,
                    BaseY = rt.anchoredPosition.y,
                    Method = PersistentMethod(btn),
                };
                s.Icon = IconForMethod(s.Method);
                if (string.IsNullOrEmpty(s.Icon)) s.Icon = slot == 0 ? "settings" : (slot == 2 ? "return" : "suicide");
                _slots[slot] = s;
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

        /// <summary>中间按钮当前该显示哪张图（含自爆的 5 段着色）。</summary>
        private string MiddleIcon()
        {
            var s = _slots[1];
            if (s == null) return "icon:suicide";
            if (s.Method.IndexOf("TryQuit", StringComparison.Ordinal) >= 0)
            {
                if (IsTutorial()) return "icon:exit";
                return "icon:suicide" + Mathf.Clamp(_lastQuitPressed, 0, 4);
            }
            return "icon:" + s.Icon;
        }

        private string IconAt(int slot)
        {
            if (slot == 1) return MiddleIcon();
            var s = _slots[slot];
            return s == null ? "icon:return" : "icon:" + s.Icon;
        }

        private void BuildDocument()
        {
            string rml, css;
            PauseMenuDocument.Build(IconAt(0), IconAt(1), IconAt(2), _family, out rml, out css);
            _view.LoadDocument(rml, css);

            // 磨砂只挂在整屏 #bg 上：前景面板/按钮是普通半透明玻璃（不磨砂），
            // 这样只有一个磨砂网格，不会出现「多个圆错位 / 磨砂偶尔掉」的问题。
            var glass = _view.EnableGpuGlass(new[] { "bg" });
            glass.CornerRadius = 0;
            glass.RefractionPixels = 0f;
            glass.BlurStepPixels = 1f;

            // 只模糊「世界」：磨砂源是单独渲染的相机画面，结果画在低层 UGUI 画布上，
            // 游戏 UI / 其它模组 UI 都不会被糊掉。
            glass.SourceTexture = _worldRT;
            glass.BackdropImage = _backdropImage;
            if (_backdropCanvas != null) _backdropCanvas.gameObject.SetActive(true);

            // 重建后文本/几何都要重新灌一遍。
            _lastText = "";
            _tipNameCache = null;
            _tipDescCache = null;
            _tipOpacity = -1f;
            _appliedProgress = -1f;
        }

        /// <summary>自爆按钮的 5 段着色：原版给 Image 换 color，这里换对应的着色贴图。</summary>
        private void SyncQuitTint(global::PauseHandler ph)
        {
            if (ph.timesQuitPressed == _lastQuitPressed) return;
            _lastQuitPressed = ph.timesQuitPressed;

            var s = _slots[1];
            if (s == null) return;
            if (s.Method.IndexOf("TryQuit", StringComparison.Ordinal) < 0) return;

            // 只改 decorator，不重建文档（重建会重新挂磨砂层，可能闪一下甚至掉）。
            string icon = IsTutorial() ? "icon:exit" : "icon:suicide" + Mathf.Clamp(_lastQuitPressed, 0, 4);
            _view.SetElementProperty("middle", "decorator", "image(" + icon + " contain)");
        }

        // ------------------------------------------------------------------ 入场动效

        private static float InCubic(float t) { t = Mathf.Clamp01(t); return t * t * t; }
        private static float InQuint(float t) { t = Mathf.Clamp01(t); float t2 = t * t; return t2 * t2 * t; }
        private static float OutCubic(float t) => 1f - InCubic(1f - Mathf.Clamp01(t));
        private static float InOutCubic(float t)
            => t < 0.5f ? InCubic(t * 2f) * 0.5f : 1f - InCubic((1f - t) * 2f) * 0.5f;
        private static float InOutQuint(float t)
            => t < 0.5f ? InQuint(t * 2f) * 0.5f : 1f - InQuint((1f - t) * 2f) * 0.5f;

        /// <summary>
        /// 完全复刻 PauseHandler.Update 的入场动效：
        ///   background.alpha = InOutCubic(p)
        ///   center.scale     = OutCubic(p)
        ///   button[i].scale  = InOutQuint(clamp01(p + i*0.1))
        ///   button[i].pos    = base * (0.5 + ease*0.5)   （x 用 OutCubic，y 用 InOutCubic）
        /// </summary>
        private void ApplyProgress(float p)
        {
            p = Mathf.Clamp01(p);
            if (Mathf.Abs(p - _appliedProgress) < 0.001f) return;
            _appliedProgress = p;

            bool animating = p < 0.999f;

            // 动画期间磨砂降档（降采样 + 隔帧重烘）；渲染帧率给足，动画才不会「卡」。
            var glass = _view.GpuGlass;
            if (glass != null)
            {
                glass.FastMode = animating;
                // 逐渐变模糊：模糊半径随进度增长
                glass.BlurStepPixels = Mathf.Lerp(0.18f, 1f, InOutCubic(p));
            }
            float fps = animating ? 60f : 20f;
            if (!Mathf.Approximately(_view.MaxRenderFps, fps)) _view.MaxRenderFps = fps;

            // 逐渐变黑
            _view.SetElementProperty("bg", "background-color",
                "rgba(0,0,0," + F(InOutCubic(p) * 0.35f) + ")");

            float panelScale = Mathf.Max(0.001f, OutCubic(p));
            SetTransform("panel", panelScale, 0f, 0f);
            SetTransform("ptext", panelScale, 0f, 0f);

            for (int slot = 0; slot < 3; slot++)
            {
                var s = _slots[slot];
                if (s == null) continue;

                // 原版按 buttons 列表顺序递增 0.1 的延迟。
                float q = Mathf.Clamp01(p + s.ListIndex * 0.1f);
                float scale = Mathf.Max(0.001f, InOutQuint(q));
                float fx = 0.5f + OutCubic(q) * 0.5f;
                float fy = 0.5f + InOutCubic(q) * 0.5f;

                SetTransform(SlotIds[slot], scale, s.BaseX * (fx - 1f), -s.BaseY * (fy - 1f));
            }
        }

        /// <summary>CSS transform（位置/缩放都走矩阵，不触发布局、不重算阴影）。</summary>
        private void SetTransform(string id, float scale, float dx, float dy)
        {
            _view.SetElementProperty(id, "transform",
                "translate(" + F(dx) + "px," + F(dy) + "px) scale(" + F(scale) + ")");
        }

        /// <summary>跟随鼠标的光斑（背景的「动效补偿」）：平滑追踪 + 随展开淡入。</summary>
        private void UpdateSpot(float p)
        {
            float dpi = _view.DpiScale;
            var mp = Input.mousePosition;

            var target = new Vector2(mp.x / dpi, (Screen.height - mp.y) / dpi);
            if (!_spotInit) { _spot = target; _spotInit = true; }

            float k = 1f - Mathf.Exp(-Time.unscaledDeltaTime * 12f);
            _spot = Vector2.Lerp(_spot, target, k);

            const float half = 450f;
            _view.SetElementProperty("spot", "left", F(_spot.x - half) + "px");
            _view.SetElementProperty("spot", "top", F(_spot.y - half) + "px");
            _view.SetElementProperty("spot", "opacity", F(0.16f * Mathf.Clamp01(p)));
        }

        private Vector2 _spot;
        private bool _spotInit;

        private static string F(float v) => v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

        // ------------------------------------------------------------------ tooltip / 文本 / 点击

        private void ResolveTooltips(global::PauseHandler ph)
        {
            if (ph == null || ph.pauseContainer == null) return;

            global::UITooltip[] all = null;
            try { all = ph.pauseContainer.GetComponentsInChildren<global::UITooltip>(true); }
            catch { }

            if (all == null || all.Length == 0) return;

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

                var own = s.Rect.GetComponent<global::UITooltip>();
                if (own != null) { s.TipName = own.tipName; s.TipDesc = own.tipDesc; continue; }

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

        private void SyncTooltips()
        {
            for (int i = 0; i < 3; i++)
            {
                var s = _slots[i];
                if (s == null) continue;

                // 每帧重新读：TryQuit/ResetQuitPressed 会改写这两个字段。
                var tip = s.Rect != null ? s.Rect.GetComponent<global::UITooltip>() : null;
                if (tip != null) { s.TipName = tip.tipName; s.TipDesc = tip.tipDesc; }
            }

            // 命中测试：鼠标在哪个按钮矩形内（元素盒是 dp，鼠标是像素）
            int hover = -1;
            var mp = Input.mousePosition;
            float mx = mp.x;
            float my = Screen.height - mp.y;
            float dpi = _view.DpiScale;
            for (int i = 0; i < 3; i++)
            {
                if (!_view.GetElementRect(SlotIds[i], out var r)) continue;
                if (mx >= r.x * dpi && mx <= (r.x + r.width) * dpi &&
                    my >= r.y * dpi && my <= (r.y + r.height) * dpi) { hover = i; break; }
            }

            if (hover < 0)
            {
                SetTipOpacity(0f);
                return;
            }

            var slot = _slots[hover];
            SetTipText(slot != null ? slot.TipName : "", slot != null ? slot.TipDesc : "");

            // 跟随鼠标，右下偏移，钳制在窗口内（否则会跑出屏幕被裁掉）
            const float tipW = 250f, tipH = 66f;
            float left = Mathf.Clamp(mx / dpi + 18f, 4f, Mathf.Max(4f, _w / dpi - tipW - 4f));
            float top = Mathf.Clamp(my / dpi + 18f, 4f, Mathf.Max(4f, _h / dpi - tipH - 4f));
            _view.SetElementProperty("tip", "left", F(left) + "px");
            _view.SetElementProperty("tip", "top", F(top) + "px");
            SetTipOpacity(1f);
        }

        private float _tipOpacity = -1f;
        private string _tipNameCache, _tipDescCache;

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
            if (_tipNameCache != name)
            {
                _tipNameCache = name;
                _view.SetElementText("tipName", name);
            }
            if (_tipDescCache != desc)
            {
                _tipDescCache = desc;
                _view.SetElementText("tipDesc", desc);
            }
        }

        private void LogSlots()
        {
            var sb = new System.Text.StringBuilder("[CuRmlGUI] slots:");
            for (int i = 0; i < 3; i++)
            {
                var s = _slots[i];
                sb.Append(" " + SlotIds[i] + "=");
                if (s == null) { sb.Append("(none)"); continue; }
                sb.Append(s.Method.Length > 0 ? s.Method : "?");
                sb.Append("/" + s.Icon + "#" + s.ListIndex);
                sb.Append("@(" + s.BaseX + "," + s.BaseY + ")");
                sb.Append(" tip='" + (s.TipName ?? "") + "'");
            }
            Log?.LogInfo(sb.ToString());
        }

        /// <summary>
        /// 只隐藏原生暂停菜单的绘制，并让它**不再接收点击**。
        /// 否则点击会同时触发原版按钮和我们代理的 onClick（自爆会一次点两下）。
        /// </summary>
        private static void HideNative(global::PauseHandler ph)
        {
            var root = ph.pauseContainer;
            if (root == null) return;

            var crs = root.GetComponentsInChildren<CanvasRenderer>(true);
            for (int i = 0; i < crs.Length; i++) crs[i].cull = true;

            var group = root.GetComponent<CanvasGroup>();
            if (group == null) group = root.gameObject.AddComponent<CanvasGroup>();
            group.blocksRaycasts = false;
            group.interactable = false;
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
