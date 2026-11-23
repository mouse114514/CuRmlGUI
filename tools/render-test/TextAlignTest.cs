using System;
using CuRmlGUI.Native;
using CuRmlGUI.Render;
using SkiaSharp;

namespace CuRmlGUI.RenderTest
{
    /// <summary>
    /// 库级回归：**垂直居中**是真实契约，不是「引擎没实现所以只能靠猜」。
    ///
    /// <para>背景：HUD 镜像的文本元素用 <c>line-height = 盒子高度</c> 让文字落在盒子中线
    /// （原版 TMP 在盒子里垂直居中）。曾经有过一次误判 —— 以为 <c>line-height</c> 没实现，
    /// 于是文本压在盒子顶部（游戏里表现为 HUD 文本「错位」）。这条测试把两件事钉死：</para>
    /// <list type="bullet">
    /// <item><c>line-height</c> 真的参与排版：自动高度块的高度会跟着它走（24px → 40px），
    ///   证明它不是被静默忽略的属性。</item>
    /// <item><c>line-height = 盒高</c> 能把文字推到盒子中线；不写则文字压在顶部。
    ///   两个方向都断言，且断言与 flip 无关（居中仍居中、偏顶变偏底但偏移量不变）。</item>
    /// </list>
    /// </summary>
    internal static class TextAlignTest
    {
        private const int W = 480;
        private const int H = 140;

        private const string Rml = @"
<rml>
<head></head>
<body>
  <div id=""boxMid"">
    <div id=""mid"" class=""txt midline"">STATUS</div>
  </div>
  <div id=""boxTop"">
    <div id=""top"" class=""txt"">STATUS</div>
  </div>
  <div id=""autoDef"" class=""aut"">STATUS</div>
  <div id=""autoLh"" class=""aut"">STATUS</div>
</body>
</rml>";

        private const string Css = @"
body { width: 100%; height: 100%; background-color: #14141c; font-family: __FAMILY__; color: #ffffff; }
#boxMid { position: absolute; left: 10px; top: 10px; width: 200px; height: 40px; background-color: #232334; }
#boxTop { position: absolute; left: 230px; top: 10px; width: 200px; height: 40px; background-color: #232334; }
.txt { display: block; width: 100%; height: 100%; font-size: 20px; }
.aut { display: block; width: 200px; font-size: 20px; }
.midline { line-height: 40px; }
#autoDef { position: absolute; left: 10px; top: 70px; width: 200px; }
#autoLh { position: absolute; left: 230px; top: 70px; width: 200px; line-height: 40px; }
";

        public static int Run(bool flip, string fontPath, string family)
        {
            int failures = 0;
            Console.WriteLine($"\n=== TextAlignTest / 垂直居中 (flip={flip}) ===");

            var comp = new SkiaCompositor(W, H, flipY: flip);
            IntPtr ctx = IntPtr.Zero;
            try
            {
                ctx = PartialUpdateTest.CreateContext(comp, fontPath, family, flip, W, H);
                if (NativeMethods.wg_load_document(
                        ctx, Utf8.ToNullTerminated(Rml),
                        Utf8.ToNullTerminated(Css.Replace("__FAMILY__", family ?? ""))) == 0)
                    throw new InvalidOperationException("load_document failed");

                for (int i = 0; i < 3; i++) NativeMethods.wg_update(ctx);

                // —— 0) 量具自检：固定高度的盒子必须量得准（否则后面关于高度的断言都不可信）——
                if (!Box(ctx, "boxMid", out _, out _, out float mw, out float mh))
                {
                    failures++;
                    Console.WriteLine("  [FAIL] 量不到 boxMid");
                }
                else
                {
                    bool gauge = Math.Abs(mh - 40f) <= 1f && Math.Abs(mw - 200f) <= 1f;
                    Log(gauge, $"量具自检：固定高度盒子量得准（{mw:0}x{mh:0}，期望 200x40）");
                    if (!gauge) failures++;
                }

                // —— 1) line-height 真的参与排版：自动高度块的高度跟着它走 ——
                if (!Box(ctx, "autoDef", out _, out _, out _, out float hDef) ||
                    !Box(ctx, "autoLh", out _, out _, out _, out float hLh))
                {
                    failures++;
                    Console.WriteLine("  [FAIL] 量不到自动高度块");
                }
                else
                {
                    // font-size 20px，默认 line-height 1.2 → 24px
                    bool defOk = Math.Abs(hDef - 24f) <= 2f;
                    Log(defOk, $"默认 line-height 决定自动高度（{hDef:0.##}px，期望 24）");
                    if (!defOk) failures++;

                    // 显式 line-height 40px → 自动高度 40px（证明该属性生效，不是被忽略）
                    bool lhOk = Math.Abs(hLh - 40f) <= 2f;
                    Log(lhOk, $"line-height:40px 真的改变了高度（{hLh:0.##}px，期望 40）");
                    if (!lhOk) failures++;
                }

                // —— 2) 逐像素：line-height = 盒高 → 文字落在盒子中线；不写 → 压在顶部 ——
                PartialUpdateTest.Step(comp, ctx, out _);

                if (!Box(ctx, "boxMid", out float ax, out float ay, out float aw, out float ah) ||
                    !Box(ctx, "boxTop", out float bx, out float by, out float bw, out float bh))
                {
                    failures++;
                    Console.WriteLine("  [FAIL] 量不到测试盒子");
                }
                else
                {
                    float midCenter = InkCenter(comp, ax, ay, aw, ah);
                    float topCenter = InkCenter(comp, bx, by, bw, bh);

                    float cMid = midCenter - (ay + ah / 2f);
                    float cTop = topCenter - (by + bh / 2f);

                    bool centered = Math.Abs(cMid) <= 5f;
                    Log(centered, $"line-height=盒高 时文字垂直居中（偏离中线 {cMid:0.##}px，容差 5）");
                    if (!centered) failures++;

                    bool flushTop = Math.Abs(cTop) > 6f;
                    Log(flushTop, $"不设 line-height 时文字压在顶部（偏离中线 {cTop:0.##}px，应 > 6）");
                    if (!flushTop) failures++;
                }

                PartialUpdateTest.SavePng(comp.Bitmap, flip ? "text-align-flip.png" : "text-align.png");
            }
            catch (Exception e)
            {
                failures++;
                Console.WriteLine("  EXCEPTION: " + e);
            }
            finally
            {
                if (ctx != IntPtr.Zero) NativeMethods.wg_context_destroy(ctx);
                comp.Dispose();
            }

            Console.WriteLine(failures == 0 ? "  ALL TEXT-ALIGN CHECKS PASSED" : $"  {failures} TEXT-ALIGN CHECK(S) FAILED");
            return failures;
        }

        private static bool Box(IntPtr ctx, string id, out float x, out float y, out float w, out float h)
        {
            return NativeMethods.wg_get_element_box(ctx, Utf8.ToNullTerminated(id), out x, out y, out w, out h) != 0;
        }

        /// <summary>
        /// 扫描一个盒子区域内的前景像素（白字 / 深色底），返回其纵向中点。
        /// 找不到前景像素时返回盒子中线，避免误报。
        /// </summary>
        private static float InkCenter(SkiaCompositor comp, float x, float y, float w, float h)
        {
            int x0 = (int)Math.Max(2, x + 4), x1 = (int)Math.Min(W - 3, x + w - 4);
            int y0 = (int)Math.Max(1, y), y1 = (int)Math.Min(H - 2, y + h);

            float min = float.MaxValue, max = float.MinValue;
            for (int py = y0; py < y1; py++)
            {
                bool row = false;
                for (int px = x0; px < x1; px++)
                {
                    var c = comp.Bitmap.GetPixel(px, py);
                    if (c.Red > 150 && c.Green > 150 && c.Blue > 150) { row = true; break; }
                }
                if (row)
                {
                    if (py < min) min = py;
                    if (py > max) max = py;
                }
            }
            return min <= max ? (min + max) / 2f : y + h / 2f;
        }

        private static void Log(bool ok, string what)
        {
            Console.WriteLine($"  [{(ok ? "PASS" : "FAIL")}] {what}");
        }
    }
}