using System;
using System.IO;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.UI;

using CuRmlGUI;
using CuRmlGUI.Render;

namespace CuUiSkin
{
    /// <summary>
    /// 暂停菜单替代（基线版）：只做「布局/图标/点击代理/tooltip/自爆着色」，
    /// 不做动画、不做磨砂、不做泛光图层 —— 先把位置与尺寸稳定住。
    /// <para>
    /// 位置取自 Prefab（`anchoredPosition`）；每个槽位是哪个功能由该按钮自己的
    /// `Button.onClick.GetPersistentMethodName(0)`（Settings / TryQuit / TryTogglePause）反推，
    /// 因此图标和点击不会做反。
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
        private bool _uiShown = true;
        private bool _wasPaused;
        private int _pausedFrames;
        private string _tipNameCache, _tipDescCache;
        private float _tipOpacity = -1f;

        private readonly Slot[] _slots = new Slot[3];       // 0=左 1=中 2=右
        private static readonly string[] SlotIds = { "left", "middle", "right" };

        private void Update()
        {
            var ph = global::PauseHandler.main;
            // 退场动画期间 isPaused 已经为 false，但 pauseProgress 还在下降 —— 仍要驱动呈现。
            bool animating = ph != null && ph.pauseProgress > 0f;
            if (ph == null || (!ph.isPaused && !animating))
            {
                if (_view != null) _view.MaxRenderFps = 20f;
                _wasPaused = false;
                _pausedFrames = 0;
                return;
            }

            if (!_loaded) Init();
            if (_view == null) return;

            // 每次重新进入暂停：世界可能已变，让磨砂重算一次（之后就不再重算）。
            if (ph.isPaused && !_wasPaused)
            {
                _wasPaused = true;
                _pausedFrames = 0;
                _loggedOnce = false;
                if (_view.GpuGlass != null) _view.GpuGlass.MarkSourceDirty();
            }

            // 画面没变化时库会直接跳过光栅/上传（记录遍比对），因此这里可以放心给高一点，
            // 让 tooltip/悬停跟手。
            _view.MaxRenderFps = 60f;

            int w = Mathf.Max(1, Screen.width), h = Mathf.Max(1, Screen.height);
            if (w != _w || h != _h) { _w = w; _h = h; _view.SetSize(w, h, UiScale()); }

            bool settings = ph.isPaused && IsSettingsOpen();
            if (ph.isPaused) HideNative(ph, settings);
            ShowUi(!settings);

            // 设置页打开时磨砂一起让位（网格是按暂停页元素算的，留着会浮在设置页上面）。
            var glass = _view.GpuGlass;
            if (glass != null) glass.Visible = !settings;

            if (!settings)
            {
                if (ph.isPaused)
                {
                    if (!_loggedOnce) { _loggedOnce = true; LogSlots(); LogGeometry(ph); }
                    else
                    {
                        ++_pausedFrames;
                        if (_pausedFrames == 20) LogGeometry(ph);
                        else if (_pausedFrames > 20 && _pausedFrames % 240 == 0)
                            Log?.LogInfo("[CuRmlGUI] render: " + _view.TakeRenderStats());
                    }
                    SyncQuitTint(ph);
                    SyncTooltips();
                    UpdateText(ph);
                }
                try
                {
                    _view.Update();
                    if (ph.isPaused) ForwardMouse();
                }
                catch (Exception e) { Log?.LogError("[CuRmlGUI] PauseMenuSkin: " + e); }
            }
            else
            {
                try { _view.Update(); } catch (Exception e) { Log?.LogError("[CuRmlGUI] PauseMenuSkin: " + e); }
            }
        }

        private void OnGUI()
        {
            if (_view == null) return;
            var ph = global::PauseHandler.main;
            if (ph == null) return;

            float p = Mathf.Clamp01(ph.pauseProgress);
            if (p <= 0f) return;

            bool settings = ph.isPaused && IsSettingsOpen();

            // 入场/退场动画完全在呈现层完成（整体缩放 + 淡出），**不触发任何文档重绘**。
            // 「砸入」：起始 1.55 倍，三次缓出 —— 前 1/3 时间就基本砸到 1 倍，干脆、不拖。
            float k = 1f - p;
            float scale = 1f + 0.55f * k * k * k;

            // 入场不做淡入（砸入就该是实心的）；只有退场（isPaused 已为 false）淡出，避免硬消失。
            float alpha = ph.isPaused ? 1f : Mathf.Clamp01(p * 3f);

            // 设置页打开时：暂停页（玻璃 / 面板 / 黑幕）全部让位，
            // 黑幕交还原版 PauseHandler.background（见 HideNative），不再由我们盖在设置页之上。
            Action interlude = settings ? null : (Action)(() => DrawDim(DimAlpha * global::Utils.InOutCubic(p)));

            _view.PresentOnGui(-1000, alpha, scale, interlude);

            // 鼠标镜面高光：走 GPU blit，不经过 RmlUi 文档（否则鼠标一动物理上就在全屏重绘）
            if (!settings && p > 0.995f)
            {
                EnsureSpecTexture();
                if (_specTex != null) DrawSpecular(_specTex);
            }
        }

        private const float DimAlpha = 0.45f;

        /// <summary>黑幕：一次全屏 GPU 四边形（不经过文档），alpha 随入场进度淡入。</summary>
        private void DrawDim(float alpha)
        {
            if (alpha <= 0.001f) return;
            var prev = GUI.color;
            try
            {
                GUI.color = new Color(0f, 0f, 0f, alpha);
                GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
            }
            finally { GUI.color = prev; }
        }

        private void EnsureSpecTexture()
        {
            if (_specTex != null) return;
            byte[] rgba = IconAssets.Load("spot");
            if (rgba == null) return;
            int size = IconAssets.SizeOf("spot");
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                name = "CuRmlGUI-Spec",
            };
            tex.LoadRawTextureData(rgba);
            tex.Apply(false, false);
            _specTex = tex;
        }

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
            BuildDocument();

            _loaded = true;
            Log?.LogInfo("[CuRmlGUI] Pause menu replaced (baseline: no blur / no animation).");
        }

        private void RegisterAllIcons()
        {
            for (int i = 0; i <= 4; i++) RegisterIcon("suicide" + i);
            RegisterIcon("return");
            RegisterIcon("settings");
            RegisterIcon("exit");
            RegisterIcon("suicide");
            RegisterIcon("spot");
        }

        private bool RegisterIcon(string name)
        {
            byte[] rgba = IconAssets.Load(name);
            int size = IconAssets.SizeOf(name);
            return rgba != null && _view.RegisterTexture("icon:" + name, size, size, rgba);
        }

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
                    Method = PersistentMethod(btn),
                };
                s.Icon = IconForMethod(s.Method);
                if (string.IsNullOrEmpty(s.Icon)) s.Icon = slot == 0 ? "settings" : (slot == 2 ? "return" : "suicide");
                _slots[slot] = s;
            }
        }

        private static int SlotFromX(float x)
        {
            if (x < -100f) return 0;
            if (x > 100f) return 2;
            return 1;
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

        private string IconForMethod(string method)
        {
            if (string.IsNullOrEmpty(method)) return "";
            if (method.IndexOf("Settings", StringComparison.Ordinal) >= 0) return "settings";
            if (method.IndexOf("TryQuit", StringComparison.Ordinal) >= 0) return IsTutorial() ? "exit" : "suicide";
            if (method.IndexOf("TogglePause", StringComparison.Ordinal) >= 0) return "return";
            return "";
        }

        private static bool IsTutorial()
        {
            var world = global::WorldGeneration.world;
            return world != null && world.biomeOverride == global::WorldGeneration.OverrideSceneType.Tutorial;
        }

        private string IconAt(int slot)
        {
            var s = _slots[slot];
            if (s == null) return "icon:return";

            if (slot == 1 && s.Method.IndexOf("TryQuit", StringComparison.Ordinal) >= 0)
                return IsTutorial() ? "icon:exit" : "icon:suicide" + Mathf.Clamp(_lastQuitPressed, 0, 4);

            return "icon:" + s.Icon;
        }

        private void BuildDocument()
        {
            string rml, css;
            PauseMenuDocument.Build(IconAt(0), IconAt(1), IconAt(2), _family, out rml, out css);
            bool ok = _view.LoadDocument(rml, css);
            Log?.LogInfo("[CuRmlGUI] pause doc loaded=" + ok + " family=" + _family);

            // 液态：面板 + 三个按钮各自一块**胶囊形折射网格**（蒙版），形状跟着元素盒走。
            // 折射源 = 当帧抓屏直通（见 GpuGlassLayer.Capture：液态不走模糊，Blit 到玻璃纹理）。
            // 圆角 = min(宽,高)/2 的胶囊形（显式开 CapsuleRadius；本库默认是圆角矩形面板，
            // 但 PauseMenuSkin 的 RML border-radius 就是 min/2 的胶囊，两者必须一致）。
            // 其余参数走本库默认（厚度 13.15px / 折射率 1.5 / 菲涅尔 0（关）/ 外阴影 0.35 /
            // 无透镜 + 按形状拉伸 0.15）。PauseMenuSkin 不设它们，故取库默认。
            var glass = _view.EnableGpuGlass(new[] { "panel", "left", "middle", "right" },
                GlassMode.Liquid);
            glass.CapsuleRadius = true;
            // 暂停期间世界完全静止：显式开启「静止源」优化，折射只抓一次屏（之后每帧复用）。
            glass.StaticSource = true;
            glass.MarkSourceDirty();

            _lastText = "";
            _tipNameCache = null;
            _tipDescCache = null;
            _tipOpacity = -1f;
            _uiShown = true;
        }

        private void SyncQuitTint(global::PauseHandler ph)
        {
            if (ph.timesQuitPressed == _lastQuitPressed) return;
            _lastQuitPressed = ph.timesQuitPressed;

            var s = _slots[1];
            if (s == null || s.Method.IndexOf("TryQuit", StringComparison.Ordinal) < 0) return;

            string icon = IsTutorial() ? "icon:exit" : "icon:suicide" + Mathf.Clamp(_lastQuitPressed, 0, 4);
            _view.SetElementProperty("middle", "decorator", "image(" + icon + " contain)");
        }

        private void ShowUi(bool show)
        {
            if (_uiShown == show) return;
            _uiShown = show;
            string v = show ? "" : "none";
            string[] ids = { "panel", "ptext", "left", "middle", "right", "tip" };
            for (int i = 0; i < ids.Length; i++) _view.SetElementProperty(ids[i], "display", v);
        }

        // ------------------------------------------------------------------ tooltip / 文本 / 点击

        private void ResolveTooltips(global::PauseHandler ph)
        {
            if (ph == null || ph.pauseContainer == null) return;

            global::UITooltip[] all = null;
            try { all = ph.pauseContainer.GetComponentsInChildren<global::UITooltip>(true); }
            catch { }
            if (all == null || all.Length == 0) return;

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
                var tip = s.Rect != null ? s.Rect.GetComponent<global::UITooltip>() : null;
                if (tip != null) { s.TipName = tip.tipName; s.TipDesc = tip.tipDesc; }
            }

            int hover = -1;
            var mp = Input.mousePosition;
            float mx = mp.x, my = Screen.height - mp.y;
            float dpi = _view.DpiScale;
            for (int i = 0; i < 3; i++)
            {
                if (!_view.GetElementRect(SlotIds[i], out var r)) continue;
                if (mx >= r.x * dpi && mx <= (r.x + r.width) * dpi &&
                    my >= r.y * dpi && my <= (r.y + r.height) * dpi) { hover = i; break; }
            }

            if (hover < 0) { SetTipOpacity(0f); return; }

            var slot = _slots[hover];
            SetTipText(slot != null ? slot.TipName : "", slot != null ? slot.TipDesc : "");

            const float tipW = 250f, tipH = 66f;
            float left = Mathf.Clamp(mx / dpi + 18f, 4f, Mathf.Max(4f, _w / dpi - tipW - 4f));
            float top = Mathf.Clamp(my / dpi + 18f, 4f, Mathf.Max(4f, _h / dpi - tipH - 4f));

            // 只在真的移动了才写属性：每次 SetElementProperty 都会让文档变脏（哪怕最终像素一样）。
            if (Mathf.Abs(left - _tipLeft) > 0.5f || Mathf.Abs(top - _tipTop) > 0.5f)
            {
                _tipLeft = left;
                _tipTop = top;
                _view.SetElementProperty("tip", "left", F(left) + "px");
                _view.SetElementProperty("tip", "top", F(top) + "px");
            }
            SetTipOpacity(1f);
        }

        private float _tipLeft = float.NaN, _tipTop = float.NaN;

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

        /// <summary>一次性把「元素盒(dp) / dpi / 磨砂网格(px)」写日志，用来定位错位到底出在哪一层。</summary>
        private void LogGeometry(global::PauseHandler ph)
        {
            var sb = new System.Text.StringBuilder("[CuRmlGUI] geometry:");
            sb.Append(" screen=" + Screen.width + "x" + Screen.height);
            sb.Append(" dpi=" + _view.DpiScale.ToString("0.###"));

            string[] ids = { "panel", "left", "middle", "right" };
            for (int i = 0; i < ids.Length; i++)
            {
                if (!_view.GetElementRect(ids[i], out var r)) continue;
                sb.Append(" " + ids[i] + "dp=(" + r.x.ToString("0.0") + "," + r.y.ToString("0.0")
                          + "," + r.width.ToString("0.0") + "x" + r.height.ToString("0.0") + ")");
            }
            Log?.LogInfo(sb.ToString());

            var glass = _view.GpuGlass;
            if (glass != null) Log?.LogInfo("[CuRmlGUI] glass px: " + glass.DescribeRects());
        }

        private void LogSlots()        {
            var sb = new System.Text.StringBuilder("[CuRmlGUI] slots:");
            for (int i = 0; i < 3; i++)
            {
                var s = _slots[i];
                sb.Append(" " + SlotIds[i] + "=");
                if (s == null) { sb.Append("(none)"); continue; }
                sb.Append(s.Method.Length > 0 ? s.Method : "?");
                sb.Append("/" + s.Icon + "#" + s.ListIndex);
                sb.Append("@(" + s.Rect.anchoredPosition.x + "," + s.Rect.anchoredPosition.y + ")");
            }
            Log?.LogInfo(sb.ToString());
        }

        private static void HideNative(global::PauseHandler ph, bool settings)
        {
            var root = ph.pauseContainer;
            if (root == null) return;

            var bg = ph.background != null ? ph.background.transform : null;
            global::SettingsMenu sm = null;
            try { sm = global::SettingsMenu.instance; } catch { }
            var smRoot = sm != null ? sm.transform : null;

            var crs = root.GetComponentsInChildren<CanvasRenderer>(true);
            for (int i = 0; i < crs.Length; i++)
            {
                // 设置页打开时，黑幕交还原版：PauseHandler.Update 会按 pauseProgress 自己控制
                // background.color。它是 UGUI（在设置页之下），因此不会再压暗设置页。
                if (settings && bg != null && IsUnder(crs[i].transform, bg)) { crs[i].cull = false; continue; }
                crs[i].cull = true;
            }

            var group = root.GetComponent<CanvasGroup>();
            if (group == null) group = root.gameObject.AddComponent<CanvasGroup>();
            // 设置页若挂在暂停容器下，整组的射线就不能挡（否则设置页点不动）。
            bool settingsInside = settings && smRoot != null && IsUnder(smRoot, root.transform);
            group.blocksRaycasts = settingsInside;
            group.interactable = settingsInside;
        }

        /// <summary><paramref name="t"/> 是否就是 <paramref name="root"/> 或其后代。</summary>
        private static bool IsUnder(Transform t, Transform root)
        {
            if (t == null || root == null) return false;
            for (var cur = t; cur != null; cur = cur.parent)
                if (cur == root) return true;
            return false;
        }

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
            // 字体由提供者 CuRmlGUI 随插件发行（plugins/CuRmlGUI/assets/fonts），用 WebGuiFonts 指向它。
            string latin = WebGuiFonts.LatinPath;
            string cjk = WebGuiFonts.CjkPath;
            if (File.Exists(latin) && _view.LoadFont(latin)) _family = "Liberation Sans";
            if (File.Exists(cjk)) _view.LoadFont(cjk);
        }

        /// <summary>
        /// 跟随鼠标的镜面高光：**不再经过 RML**。
        /// RML 每一次属性变更都会让整篇文档变脏 → 全屏 CPU 光栅化 + 8MB 纹理上传，
        /// 只要鼠标在动就会一直重绘（这就是移动时掉帧的原因）。
        /// 现在改成在 OnGUI 里直接 GUI.DrawTexture 画一张径向贴图（GPU blit，文档保持不脏）。
        /// </summary>
        private void DrawSpecular(Texture2D tex)
        {
            var mp = Input.mousePosition;
            _specTarget = new Vector2(mp.x, mp.y);
            if (!_specInit) { _specInit = true; _specPos = _specTarget; }

            float k = 1f - Mathf.Exp(-Time.unscaledDeltaTime * 14f);
            _specPos = Vector2.Lerp(_specPos, _specTarget, k);

            const float size = 620f;
            var rect = new Rect(_specPos.x - size * 0.5f, Screen.height - _specPos.y - size * 0.5f, size, size);

            var prev = GUI.color;
            try
            {
                GUI.color = new Color(1f, 1f, 1f, 0.10f);
                GUI.DrawTexture(rect, tex, ScaleMode.StretchToFill, true);
            }
            finally { GUI.color = prev; }
        }

        private Vector2 _specTarget, _specPos;
        private bool _specInit;
        private Texture2D _specTex;

        private static string F(float v) => v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
    }
}
