using System;
using System.Globalization;
using System.IO;
using BepInEx.Logging;
using UnityEngine;

using CuRmlGUI;
using CuRmlGUI.Render;

namespace CuGlassProbe
{
    /// <summary>
    /// 三块常驻面板：纯样式 / 磨砂玻璃 / 液态玻璃，各一个独立 <see cref="WebGuiView"/>。
    ///
    /// <para>判定逻辑：</para>
    /// <list type="bullet">
    /// <item>三块都在 → 液态玻璃本身没问题，CuUiSkin 的「看不到」另有原因（元素 id / 抓屏时机 / 隐藏逻辑）。</item>
    /// <item>只有 PLAIN / PLAIN+FROSTED 在 → 液态档把呈现链路搞坏了（这就是根因）。</item>
    /// <item>一块都不在 → IMGUI 呈现整体失效，与玻璃档位无关。</item>
    /// </list>
    ///
    /// <para>同时每秒把「渲染位图里有多少不透明像素」打进日志，这样即使不看屏幕也能判断
    /// 每块面板到底有没有被画出来（位图有内容 + 屏幕没有 = 呈现层问题）。</para>
    /// </summary>
    internal sealed class ProbePanels : MonoBehaviour
    {
        public ManualLogSource Log;

        private enum Kind { Plain, Frosted, Convex, Concave }

        private sealed class Panel
        {
            public Kind Kind;
            public string Title;
            public float Left;
            public WebGuiView View;
            public int W, H;
            public int Frames, Rendered;
            public bool Failed;
        }

        private readonly Panel[] _panels =
        {
            new Panel { Kind = Kind.Plain,   Title = "1 PLAIN",   Left = 100f },
            new Panel { Kind = Kind.Frosted, Title = "2 FROSTED", Left = 720f },
            new Panel { Kind = Kind.Convex,  Title = "3 CONVEX",  Left = 300f },
            new Panel { Kind = Kind.Concave, Title = "4 CONCAVE", Left = 800f },
        };

        private const float Top = 260f;
        private const float CardW = 480f;
        private const float CardH = 420f;

        // 只看液态：跳过 PLAIN / FROSTED，只留凸透镜 + 凹透镜两块对照（用户要求两套模式）。
        private const bool OnlyLiquid = true;

        private string _family = "Liberation Sans";
        private bool _ready;
        private float _nextLog;
        private int _logs;

        // ------------------------------------------------------------------ 每帧

        private void Update()
        {
            try
            {
                if (!_ready) Init();

                for (int i = 0; i < _panels.Length; i++) Tick(_panels[i]);

                if (Time.unscaledTime >= _nextLog && _logs < 4)
                {
                    _nextLog = Time.unscaledTime + 2f;
                    _logs++;
                    LogState();
                }
            }
            catch (Exception e)
            {
                Log?.LogError("[Probe] update failed: " + e);
            }
        }

        private void Tick(Panel p)
        {
            if (p.Failed || p.View == null) return;

            int w = Mathf.Max(1, Screen.width), h = Mathf.Max(1, Screen.height);
            if (w != p.W || h != p.H)
            {
                p.W = w;
                p.H = h;
                p.View.SetSize(w, h, 1f);
            }

            p.Frames++;
            if (p.View.Update()) p.Rendered++;
        }

        private void OnGUI()
        {
            for (int i = 0; i < _panels.Length; i++)
            {
                Panel p = _panels[i];
                if (p.View == null) continue;
                try { p.View.PresentOnGui(-1000, 1f, 1f, null); }
                catch (Exception e) { Log?.LogError("[Probe] present " + p.Title + ": " + e); }
            }
        }

        // ------------------------------------------------------------------ 初始化

        private void Init()
        {
            int w = Mathf.Max(1, Screen.width), h = Mathf.Max(1, Screen.height);

            for (int i = 0; i < _panels.Length; i++)
            {
                Panel p = _panels[i];
                bool liquid = p.Kind == Kind.Convex || p.Kind == Kind.Concave;
                if (OnlyLiquid && !liquid) continue;   // 只看液态：跳过纯样式 / 磨砂，留凸+凹两块
                try
                {
                    var view = new WebGuiView(w, h, 1f);
                    LoadFonts(view);

                    BuildDoc(p, out string rml, out string css);
                    bool ok = view.LoadDocument(rml, css);

                    if (p.Kind != Kind.Plain)
                    {
                        var glass = view.EnableGpuGlass(
                            new[] { "card" },
                            liquid ? GlassMode.Liquid : GlassMode.Frosted);
                        // 液态用胶囊形（圆角 = 短边一半，库默认 CapsuleRadius=true）：
                        // ReGlass 的面板是胶囊形，折射沿胶囊法线旋转，端部圆润凸起 = 「凸起的圆」。
                        // 矩形面板（CornerRadius=18）的中段法线纯垂直，地平线笔直下压、两端急折 = 梯形
                        // （用户抱怨的形状）——形状选错，折射物理上必然是梯形，与参数无关。
                        glass.CapsuleRadius = true;
                        glass.CornerRadius = (int)(CardH / 2f);   // 胶囊：圆角 = 短边一半（210），与 CSS 圆角一致
                        glass.StaticSource = false;   // 每帧抓屏：面板背后是动态游戏画面
                        if (liquid)
                        {
                            // 用户要求：液态去掉白色 tint 与反光（菲涅尔高光边），只看纯折射。
                            glass.RimIntensity = 0f;
                            // 两套透镜模式：凸透镜（中心放大）/ 凹透镜（中心缩小），
                            // 边缘无缝。k=0.25：凸 ≈ 中心放大 1.33 倍，凹 ≈ 中心缩小 0.8 倍。
                            // 凸透镜参数此前 0.12 太小，用户要求调大。
                            glass.LensStrength = p.Kind == Kind.Convex
                                ? GlassRefraction.DefaultConvexK
                                : GlassRefraction.DefaultConcaveK;
                            glass.LensMode = p.Kind == Kind.Convex
                                ? GlassRefraction.GlassLensMode.Convex
                                : GlassRefraction.GlassLensMode.Concave;
                        }
                    }

                    p.View = view;
                    p.W = w;
                    p.H = h;

                    Log?.LogInfo("[Probe] " + p.Title + " loaded ok=" + ok
                        + " glass=" + (p.Kind == Kind.Plain ? "none" : p.Kind.ToString())
                        + " family=" + _family);
                }
                catch (Exception e)
                {
                    p.Failed = true;
                    Log?.LogError("[Probe] " + p.Title + " init failed: " + e);
                }
            }

            _ready = true;
            _nextLog = Time.unscaledTime + 2f;
        }

        private void BuildDoc(Panel p, out string rml, out string css)
        {
            rml = "<rml><head></head><body>"
                + "<div id=\"card\" class=\"card\">"
                + "<div class=\"title\">" + p.Title + "</div>"
                + "<div class=\"line\">CuRmlGUI downstream probe</div>"
                + "<div class=\"line\">always visible, no toggle</div>"
                + "<div class=\"line\">mode: " + p.Kind + "</div>"
                + "<div class=\"line\">if you read this, text renders</div>"
                + "</div></body></rml>";

            // PLAIN 用不透明底色（不接 GPU 玻璃）；FROSTED 留半透明白让磨砂透出来；
            // CONVEX/CONCAVE 完全透明（无白色 tint），只看折射弯折。
            bool liquid = p.Kind == Kind.Convex || p.Kind == Kind.Concave;
            string bg = p.Kind == Kind.Plain
                ? "background-color: rgba(38,46,66,0.92);"
                : liquid ? "" : "background-color: rgba(255,255,255,0.10);";

            // 液态去掉 1px 白边框（那是反光/高光边的一部分）。
            string border = liquid
                ? "" : " border-width: 1px; border-color: rgba(255,255,255,0.28);";

            // 液态卡片用胶囊形：圆角 = 短边一半（CardH/2 = 210px），与 GpuGlass 的
            // CapsuleRadius=true 一致，折射才能呈现「凸起的圆」（矩形=梯形）。
            string radius = liquid
                ? Fmt(CardH / 2f) : "18px";

            css = "body { width: 100%; height: 100%; font-family: " + _family + "; color: #ffffff; }"
                + ".card { position: absolute;"
                + " left: " + Fmt(p.Left) + "px; top: " + Fmt(Top) + "px;"
                + " width: " + Fmt(CardW) + "px; height: " + Fmt(CardH) + "px;"
                + " border-radius: " + radius + ";" + border + " padding: 26px; "
                + bg + " }"
                + ".card .title { font-size: 30px; line-height: 46px; }"
                + ".card .line { font-size: 20px; line-height: 36px; }";
        }

        private void LoadFonts(WebGuiView view)
        {
            string uni = WebGuiFonts.CjkPath;
            if (File.Exists(uni) && view.LoadFont(uni))
            {
                _family = "Unifont";
                return;
            }
            string latin = WebGuiFonts.LatinPath;
            if (File.Exists(latin) && view.LoadFont(latin)) _family = "Liberation Sans";
            else Log?.LogWarning("[Probe] no usable font found, text may be missing.");
        }

        // ------------------------------------------------------------------ 自检日志

        private void LogState()
        {
            for (int i = 0; i < _panels.Length; i++)
            {
                Panel p = _panels[i];
                Texture2D tex = p.View != null ? p.View.Texture : null;
                if (tex == null)
                {
                    Log?.LogInfo("[Probe] " + p.Title + " tex=NULL frames=" + p.Frames
                        + " rendered=" + p.Rendered + (p.Failed ? " FAILED" : ""));
                    continue;
                }

                Color32[] px = tex.GetPixels32();
                int opaque = 0, minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1;
                for (int y = 0; y < tex.height; y++)
                {
                    int row = y * tex.width;
                    for (int x = 0; x < tex.width; x++)
                    {
                        if (px[row + x].a < 96) continue;
                        opaque++;
                        if (x < minX) minX = x;
                        if (x > maxX) maxX = x;
                        if (y < minY) minY = y;
                        if (y > maxY) maxY = y;
                    }
                }

                Log?.LogInfo("[Probe] " + p.Title + " tex=" + tex.width + "x" + tex.height
                    + " opaque=" + opaque
                    + (maxX >= 0 ? " bbox=(" + minX + "," + minY + ")-(" + maxX + "," + maxY + ")" : " bbox=none")
                    + " frames=" + p.Frames + " rendered=" + p.Rendered);
            }
        }

        private static string Fmt(float v)
        {
            return ((float)Math.Round(v * 100f) / 100f).ToString("0.##", CultureInfo.InvariantCulture);
        }
    }
}
