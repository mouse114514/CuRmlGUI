using System;
using System.IO;
using CuGlassDemo;
using CuRmlGUI;
using CuRmlGUI.Native;
using SkiaSharp;

namespace CuRmlGUI.RenderTest
{
    /// <summary>
    /// 演示模组 <c>samples/CuGlassDemo</c> 的离线回归：把<b>游戏里那份文档</b>
    /// （<see cref="GlassDemoDocument"/>，同一份字符串，不是副本）真渲染一遍。
    ///
    /// <para>演示插件只在游戏里能跑，但它的排版错误（id 写错、`bottom` 不支持、文字压在
    /// 面板外、两套主题加载失败）在离线就能抓住。断言三件事：</para>
    /// <list type="bullet">
    /// <item>标题与底部状态栏都<b>真的画出了字形</b>（不是空面板）；</item>
    /// <item>两套主题都能载入，且面板亮度不同（磨砂 tint 0.12 &gt; 液态 0.06）；</item>
    /// <item>两张图差异明显 —— 证明「换材质」换的是真的材质，不是同一张图。</item>
    /// </list>
    /// </summary>
    internal static class GlassDemoTest
    {
        private const int W = 1280;
        private const int H = 720;

        // 与文档 CSS 一致：left 12%、top 14%、width 76%、height 62%。
        private const int PanelLeft = (int)(W * 0.12);
        private const int PanelTop = (int)(H * 0.14);
        private const int PanelW = (int)(W * 0.76);
        private const int PanelH = (int)(H * 0.62);

        public static int Run(bool flip, string fontPath, string family)
        {
            int failures = 0;
            Console.WriteLine($"\n=== GlassDemoTest / 演示插件文档 (flip={flip}) ===");

            // —— 1) 文档契约（改坏 id 就会在这里红）——
            failures += Check(GlassDemoDocument.Rml.IndexOf("id=\"card\"", StringComparison.Ordinal) >= 0,
                "文档：面板 id=card");
            for (int i = 1; i <= 5; i++)
                failures += Check(GlassDemoDocument.Rml.IndexOf("id=\"s" + i + "\"", StringComparison.Ordinal) >= 0,
                    "文档：状态行 s" + i);
            failures += Check(GlassDemoDocument.Rml.IndexOf("F9", StringComparison.Ordinal) >= 0,
                "文档：标注了 F9 切换材质");
            failures += Check(GlassDemoDocument.Css.IndexOf("left: 12%", StringComparison.Ordinal) >= 0
                           && GlassDemoDocument.Css.IndexOf("width: 76%", StringComparison.Ordinal) >= 0,
                "样式：面板用百分比定位（不硬编码像素）");
            failures += Check(GlassDemoDocument.Css.IndexOf("backdrop-filter", StringComparison.Ordinal) < 0,
                "样式：不靠 CSS 模糊（材质由 GPU 玻璃层负责）");

            // —— 2) 两套主题真渲染 ——
            int layoutFailures = 0;
            SKBitmap frosted = Render(FrostedGlassTheme.Css, family, fontPath, "demo-frosted.png",
                ctx => layoutFailures = CheckLayout(ctx));
            SKBitmap liquid = Render(LiquidGlassTheme.Css, family, fontPath, "demo-liquid.png");
            failures += layoutFailures;

            if (frosted == null || liquid == null)
            {
                failures += 1;
                Console.WriteLine("  [FAIL] 渲染失败");
                Console.WriteLine($"  {failures} GLASS DEMO CHECK(S) FAILED");
                return failures;
            }

            try
            {
                // 标题：字形而非纯色块。
                int titleBright = BrightCount(frosted, PanelLeft + 34, PanelTop + 30, 360, 28, 170);
                failures += Check(titleBright > 60, $"标题画出了字形（亮像素 {titleBright}）");

                // 底部状态栏：靠 `bottom` 定位，若引擎不认会整块跑到面板顶部 → 这里就空了。
                int stateBright = BrightCount(frosted, PanelLeft + 34, PanelTop + PanelH - 140, 400, 110, 170);
                failures += Check(stateBright > 100, $"底部状态栏画出了字形（亮像素 {stateBright}）");

                // 面板 tint：磨砂 0.12 vs 液态 0.06，同一块暗背景上亮度必须不同。
                float frostedMean = MeanLuma(frosted, PanelLeft + PanelW - 90, PanelTop + 80, 60, 120);
                float liquidMean = MeanLuma(liquid, PanelLeft + PanelW - 90, PanelTop + 80, 60, 120);
                failures += Check(frostedMean > liquidMean + 4f,
                    $"磨砂面板比液态面板更「霜」（磨砂 {frostedMean:0.0} > 液态 {liquidMean:0.0}）");

                // 两者必须真的不同（否则「切换材质」是假的）。
                int diff = DiffCount(frosted, liquid);
                failures += Check(diff > 2000, $"两套材质画面差异明显（{diff} 个像素不同）");
            }
            finally
            {
                frosted.Dispose();
                liquid.Dispose();
            }

            Console.WriteLine(failures == 0 ? "  ALL GLASS DEMO CHECKS PASSED" : $"  {failures} GLASS DEMO CHECK(S) FAILED");
            return failures;
        }

        private static SKBitmap Render(string themeCss, string family, string fontPath, string fileName, Action<IntPtr> afterRender = null)
        {
            try
            {
                // 最后一行为测试覆盖字体族：文档里写的是 Liberation Sans，离线只有 segoeui.ttf。
                string css = themeCss + GlassDemoDocument.Css
                    + "\nbody { background-color: #14141c; font-family: " + (family ?? "") + "; }\n";

                SKBitmap bmp = ControlsTest.RenderCss(GlassDemoDocument.Rml, css, fontPath, W, H, afterRender: afterRender);

                string outDir = Path.Combine(Path.GetTempPath(), "opencode");
                Directory.CreateDirectory(outDir);
                string pngPath = Path.Combine(outDir, fileName);
                using (var img = SKImage.FromBitmap(bmp))
                using (var data = img.Encode(SKEncodedImageFormat.Png, 100))
                    File.WriteAllBytes(pngPath, data.ToArray());
                Console.WriteLine($"  PNG saved: {pngPath}");
                return bmp;
            }
            catch (Exception e)
            {
                Console.WriteLine("  render failed: " + e.Message);
                return null;
            }
        }

        private static int BrightCount(SKBitmap bmp, int x0, int y0, int w, int h, int threshold)
        {
            int n = 0;
            for (int y = Math.Max(0, y0); y < Math.Min(H, y0 + h); y++)
                for (int x = Math.Max(0, x0); x < Math.Min(W, x0 + w); x++)
                {
                    var c = bmp.GetPixel(x, y);
                    if (Luma(c) >= threshold) n++;
                }
            return n;
        }

        private static float MeanLuma(SKBitmap bmp, int x0, int y0, int w, int h)
        {
            float sum = 0f;
            int n = 0;
            for (int y = Math.Max(0, y0); y < Math.Min(H, y0 + h); y++)
                for (int x = Math.Max(0, x0); x < Math.Min(W, x0 + w); x++)
                {
                    sum += Luma(bmp.GetPixel(x, y));
                    n++;
                }
            return n == 0 ? 0f : sum / n;
        }

        private static int DiffCount(SKBitmap a, SKBitmap b)
        {
            int n = 0;
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    var ca = a.GetPixel(x, y);
                    var cb = b.GetPixel(x, y);
                    if (Math.Abs(ca.Red - cb.Red) + Math.Abs(ca.Green - cb.Green) + Math.Abs(ca.Blue - cb.Blue) > 6)
                        n++;
                }
            return n;
        }

        private static float Luma(SKColor c) => 0.2126f * c.Red + 0.7152f * c.Green + 0.0722f * c.Blue;

        private static int Check(bool ok, string name)
        {
            Console.WriteLine($"  [{(ok ? "PASS" : "FAIL")}] {name}");
            return ok ? 0 : 1;
        }

        /// <summary>
        /// 布局断言：三块文字（标题 / 按键 / 状态）都要<b>在面板内部</b>，状态栏贴底
        /// （`bottom` 锚定），按键块与状态栏不重叠。
        /// </summary>
        private static int CheckLayout(IntPtr ctx)
        {
            int failures = 0;

            Get(ctx, "card", out float cx, out float cy, out float cw, out float ch);
            Get(ctx, "title", out float tx, out float ty, out _, out _);
            Get(ctx, "keys", out _, out float ky, out _, out float kh);
            Get(ctx, "state", out _, out float sy, out _, out float sh);

            float panelBottom = cy + ch;
            float stateBottom = sy + sh;
            float keysBottom = ky + kh;

            failures += Check(ty > cy, $"标题在面板内（title.y {ty:0.0} > panel.y {cy:0.0}）");
            failures += Check(stateBottom <= panelBottom - 20f,
                $"状态栏贴底（stateBottom {stateBottom:0.0} <= panelBottom-20 {panelBottom - 20f:0.0}）");
            failures += Check(keysBottom < sy,
                $"按键块与状态栏不重叠（keysBottom {keysBottom:0.0} < state.y {sy:0.0}）");

            return failures;
        }

        private static void Get(IntPtr ctx, string id, out float x, out float y, out float w, out float h)
        {
            NativeMethods.wg_get_element_box(ctx, Utf8.ToNullTerminated(id), out x, out y, out w, out h);
        }

        private static int Check(bool ok, string name)
        {
            Console.WriteLine($"  [{(ok ? "PASS" : "FAIL")}] {name}");
            return ok ? 0 : 1;
        }
    }
}
