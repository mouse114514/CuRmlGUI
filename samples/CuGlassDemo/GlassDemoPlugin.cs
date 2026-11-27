using System;
using BepInEx;
using BepInEx.Logging;
using CuRmlGUI;
using CuRmlGUI.Render;
using UnityEngine;

namespace CuGlassDemo
{
    /// <summary>
    /// <b>玻璃材质演示模组</b>：在游戏画面上盖一块玻璃面板，用<b>同一块面板、同一片背景</b>
    /// 交替展示两种材质，用来肉眼判断「磨砂」和「液态」到底差在哪。
    ///
    /// <para>它只调用 CuRmlGUI 的公开 API（<see cref="LiquidGlassTheme.Apply"/> /
    /// <see cref="FrostedGlassTheme.Apply"/> 一步接入，以及
    /// <see cref="FrostedGlassTheme"/> / <see cref="LiquidGlassTheme"/> 主题 CSS），不依赖 CCL。</para>
    ///
    /// <para>按键（默认避让 F1/F2，免得和别的调试模组冲突）：</para>
    /// <list type="bullet">
    /// <item><b>F8</b> 显示 / 隐藏面板</item>
    /// <item><b>F9</b> 切换材质：磨砂（模糊） ⇄ 液态（折射，不模糊）</item>
    /// <item><b>F10</b> 折射带厚度（0 = ReGlass 默认 13.15px）</item>
    /// <item><b>F11</b> 折射位移强度（× 屏幕高度，ReGlass 默认 0.08）</item>
    /// <item><b>F12</b> 菲涅尔高光边强度（方向无关）</item>
    /// <item><b>F7</b> 折射率（1.00 = 完全不折射，用来证明画面弯折来自折射而不是别的；1.40 = ReGlass 默认）</item>
    /// </list>
    ///
    /// <para>看什么：磨砂档背景被糊成雾、只剩大色块；液态档背景细节全在，但边缘被压缩、
    /// 放大、弯折（找一条笔直的边——比如墙、地板缝——让它穿过面板边界，两种材质的差别
    /// 一眼就能看出来）。</para>
    /// </summary>
    [BepInPlugin(Guid, "CuGlassDemo", "1.0.0")]
    public sealed class GlassDemoPlugin : BaseUnityPlugin
    {
        public const string Guid = "com.cu.glassdemo";

        private GlassDemoOverlay _overlay;

        private void Awake()
        {
            // 不进场景的新 GameObject 会被首个场景加载销毁：挂在插件自己的对象上。
            _overlay = gameObject.AddComponent<GlassDemoOverlay>();
            _overlay.Init(Logger);

            // 着色器加载验证探针：始终在屏幕中央画彩虹三角形（bundle 里的自定义 shader），
            // 左上角显示加载状态，用 BepInEx Logger 落日志。不绑触发键，验证完删除。
            gameObject.AddComponent<RainbowProbe>().Init(Logger);

            Logger.LogInfo("CuGlassDemo ready: F8 toggles the panel, F9 switches material.");
        }
    }

    internal sealed class GlassDemoOverlay : MonoBehaviour
    {
        private const string PanelId = "card";

        // 圆角必须和主题 CSS 里的 .card 一致，否则玻璃网格的圆角会和 CSS 边框错开。
        private const int FrostedRadius = 28;
        private const int LiquidRadius = 30;

        /// <summary>折射带厚度（px）。0 = ReGlass 默认 13.15；再大就变成放大镜。</summary>
        private static readonly float[] ThicknessPresets = { 13.15f, 30f, 60f, 120f, 200f };

        /// <summary>位移强度（× 屏幕高度）。ReGlass 默认 0.08。</summary>
        private static readonly float[] StrengthPresets = { 0.02f, 0.04f, 0.08f, 0.12f, 0.20f };

        /// <summary>折射率。1.0 表示不折射（对照组）；1.40 是 ReGlass 默认 defaultRefFactor。</summary>
        private static readonly float[] IndexPresets = { 1.00f, 1.20f, 1.40f, 1.50f, 2.00f };

        /// <summary>菲涅尔高光边强度。ReGlass 默认 0.20（再高就成「白描边」而不是反光）。</summary>
        private static readonly float[] RimPresets = { 0f, 0.10f, 0.20f, 0.35f, 0.55f };

        /// <summary>按形状的拉伸（长透镜 → 长反射）。默认 0.15。</summary>
        private static readonly float[] StretchPresets = { 0f, 0.06f, 0.15f, 0.30f };

        private ManualLogSource _log;
        private WebGuiView _view;
        private bool _visible;
        private bool _failed;
        private int _w, _h;

        private bool _liquid = true;
        private int _thickIdx = 1;      // 30px（比 13.15 更明显的一圈边缘弯曲）
        private int _strengthIdx = 3;   // 0.12（比 ReGlass 0.08 强，边缘更明显）
        private int _iorIdx = 2;        // 1.40（ReGlass 默认）
        private int _rimIdx = 1;        // 0.10（高光只留左上角一点；0.20 就又开始喧宾夺主）
        private int _stretchIdx = 2;    // 0.15（按形状拉伸）

        public void Init(ManualLogSource log) => _log = log;

        private void Update()
        {
            if (_failed) return;

            if (Input.GetKeyDown(KeyCode.F8)) SetVisible(!_visible);
            if (!_visible || _view == null) return;

            bool changed = false;

            if (Input.GetKeyDown(KeyCode.F9))
            {
                _liquid = !_liquid;
                // 两套主题的类名契约相同，换材质只需换一行 CSS + 换 GlassMode。
                ReloadTheme();
                changed = true;
            }
            if (Input.GetKeyDown(KeyCode.F10)) { _thickIdx = Next(_thickIdx, ThicknessPresets.Length); changed = true; }
            if (Input.GetKeyDown(KeyCode.F11)) { _strengthIdx = Next(_strengthIdx, StrengthPresets.Length); changed = true; }
            if (Input.GetKeyDown(KeyCode.F12)) { _rimIdx = Next(_rimIdx, RimPresets.Length); changed = true; }
            if (Input.GetKeyDown(KeyCode.F7)) { _iorIdx = Next(_iorIdx, IndexPresets.Length); changed = true; }
            if (Input.GetKeyDown(KeyCode.F6)) { _stretchIdx = Next(_stretchIdx, StretchPresets.Length); changed = true; }

            if (changed) ApplyParams();

            int w = Mathf.Max(1, Screen.width), h = Mathf.Max(1, Screen.height);
            if (w != _w || h != _h)
            {
                _w = w;
                _h = h;
                _view.SetSize(w, h, 1f);
                _view.GpuGlass?.MarkSourceDirty();
            }

            try { _view.Update(); }
            catch (Exception e)
            {
                _failed = true;
                _log?.LogError("update failed: " + e);
            }
        }

        private void OnGUI()
        {
            if (_failed || _view == null || !_visible) return;
            // 库的标准呈现：alpha=0 合帧 → 抓屏 → 画玻璃网格 → 画 UI。
            _view.PresentOnGui();
        }

        private static int Next(int index, int length) => (index + 1) % length;

        private void SetVisible(bool visible)
        {
            _visible = visible;

            if (visible)
            {
                try
                {
                    EnsureView();
                }
                catch (Exception e)
                {
                    _failed = true;
                    _log?.LogError("init failed: " + e);
                    return;
                }

                if (_view?.GpuGlass != null)
                {
                    _view.GpuGlass.Visible = true;
                    _view.GpuGlass.MarkSourceDirty();
                }
                _log?.LogInfo("[CuGlassDemo] shown");
            }
            else if (_view?.GpuGlass != null)
            {
                _view.GpuGlass.Visible = false;
                _log?.LogInfo("[CuGlassDemo] hidden");
            }
        }

        private void EnsureView()
        {
            if (_view != null) return;

            _w = Mathf.Max(1, Screen.width);
            _h = Mathf.Max(1, Screen.height);
            _view = new WebGuiView(_w, _h, 1f);

            // 复用 CuRmlGUI 发行包里的字体，本模组不带任何资源。
            WebGuiFonts.LoadDefault(_view);

            // 一步接入（主题 Apply）：载入「主题 CSS + 演示页 CSS」并启用 GPU 玻璃层，
            // 初始材质 = _liquid。后续 F9 只切 Mode + 重载 CSS（见 ReloadTheme）。
            var glass = _liquid
                ? LiquidGlassTheme.Apply(_view, GlassDemoDocument.Rml, GlassDemoDocument.Css, PanelId)
                : FrostedGlassTheme.Apply(_view, GlassDemoDocument.Rml, GlassDemoDocument.Css, PanelId);
            glass.Visible = true;
            ApplyParams();

            _log?.LogInfo("[CuGlassDemo] view ready " + _w + "x" + _h);
        }

        /// <summary>按当前材质重新载入「主题 CSS + 演示页 CSS」。玻璃层本身不重建。</summary>
        private bool ReloadTheme()
        {
            string theme = _liquid ? LiquidGlassTheme.Css : FrostedGlassTheme.Css;

            if (!_view.LoadDocument(GlassDemoDocument.Rml, theme + GlassDemoDocument.Css))
            {
                _log?.LogError("[CuGlassDemo] document failed to load");
                return false;
            }

            RefreshState();
            return true;
        }

        /// <summary>把当前参数写进玻璃层，并把数值回显到面板上。</summary>
        private void ApplyParams()
        {
            var g = _view?.GpuGlass;
            if (g != null)
            {
                g.Mode = _liquid ? GlassMode.Liquid : GlassMode.Frosted;
                g.CornerRadius = _liquid ? LiquidRadius : FrostedRadius;
                g.RefractionThickness = ThicknessPresets[_thickIdx];
                g.RefractionStrength = StrengthPresets[_strengthIdx];
                g.RefractionIndex = IndexPresets[_iorIdx];
                g.RimIntensity = RimPresets[_rimIdx];
                g.StretchStrength = StretchPresets[_stretchIdx];
                g.BlurStepPixels = 1f;      // 磨砂档：1/8 分辨率上间距 1px，核最密、无重影
                g.RefractionPixels = 8f;    // 磨砂档：边框 UV 外偏移的轻微折射
                g.MarkSourceDirty();
            }

            RefreshState();
            _log?.LogInfo("[CuGlassDemo] " + Describe());
        }

        private string Describe()
        {
            return "material=" + (_liquid ? "Liquid" : "Frosted")
                 + " thickness=" + ThicknessPresets[_thickIdx].ToString("0.##") + "px"
                 + " strength=" + StrengthPresets[_strengthIdx].ToString("0.00")
                 + " ior=" + IndexPresets[_iorIdx].ToString("0.00")
                 + " rim=" + RimPresets[_rimIdx].ToString("0.00");
        }

        private void RefreshState()
        {
            if (_view == null) return;

            _view.SetElementText("s1", "material  : " + (_liquid
                ? "LIQUID  - refraction, no blur"
                : "FROSTED - gaussian blur"));

            _view.SetElementText("s2", "thickness : " + ThicknessPresets[_thickIdx].ToString("0.##")
                + " px" + (_thickIdx == 0 ? "  (ReGlass default)" : ""));

            _view.SetElementText("s3", "strength  : " + StrengthPresets[_strengthIdx].ToString("0.00")
                + " x screen height");

            _view.SetElementText("s4", "IOR       : " + IndexPresets[_iorIdx].ToString("0.00")
                + (IndexPresets[_iorIdx] <= 1.0001f ? "  (no refraction)" : ""));

            _view.SetElementText("s5", "rim       : " + RimPresets[_rimIdx].ToString("0.00")
                + (RimPresets[_rimIdx] <= 0f ? "  (off)" : "")
                + "   stretch : " + StretchPresets[_stretchIdx].ToString("0.00"));
        }

        // ------------------------------------------------------------------ 文档

        // 文档与演示页样式在 GlassDemoDocument.cs —— 离线回归（tools/render-test）
        // 编译的是同一份字符串，不存在两份副本漂移。
    }
}
