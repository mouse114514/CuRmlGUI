using System;
using System.IO;
using SkiaSharp;

namespace CuRmlGUI.RenderTest
{
    /// <summary>
    /// 库级回归：**非方形元素的外阴影不能被压扁/偏移**。
    ///
    /// 历史 bug：`SkiaCompositor.SaveLayerAsTexture` 把纹理补成正方形（side = max(w,h)），
    /// 而 RmlUi 记录的 texture dimensions 是 w×h，UV 按 w×h 归一化 →
    /// 采样时 v 被放大到 side/h 倍，阴影纹理纵向压缩。方形卡片看不出来，
    /// 非方形卡片（日历/电量/控制中心）的光影就会明显变形错位。
    ///
    /// 断言：等距的「上」和「左」两侧，外阴影亮度增量应当接近（高斯是各向同性的）。
    /// </summary>
    internal static class BoxShadowShapeTest
    {
        private const int W = 560;
        private const int H = 360;

        // 元素：400×120 @ (80,120)
        private const int Ex = 80, Ey = 120, Ew = 400, Eh = 120;

        public static int Run(bool flip, string fontPath, string family)
        {
            int failures = 0;
            Console.WriteLine($"\n=== BoxShadowShapeTest (flip={flip}) ===");

            string css = Css.Replace("__FAMILY__", family ?? "");
            using (var bmp = ControlsTest.RenderCss(Rml, css, fontPath, W, H, flipY: flip))
            {
                var bg = bmp.GetPixel(20, 20);

                // 离元素边缘 14px 的「正上方」与「左侧」各取一点：各向同性 → 亮度增量接近。
                var up = bmp.GetPixel(Ex + Ew / 2, Ey - 14);
                var left = bmp.GetPixel(Ex - 14, Ey + Eh / 2);

                int du = up.Red - bg.Red;
                int dl = left.Red - bg.Red;
                bool bothVisible = du > 3 && dl > 3;
                Console.WriteLine($"  [{(bothVisible ? "PASS" : "FAIL")}] 两侧都有阴影 up={du} left={dl}");
                if (!bothVisible) failures++;

                int delta = Math.Abs(du - dl);
                int tol = Math.Max(6, Math.Max(du, dl) / 3);
                bool symmetric = delta <= tol;
                Console.WriteLine($"  [{(symmetric ? "PASS" : "FAIL")}] 阴影各向同性 |up-left|={delta} tol={tol} " +
                                  $"(up=({up.Red},{up.Green},{up.Blue}) left=({left.Red},{left.Green},{left.Blue}) bg={bg.Red})");
                if (!symmetric) failures++;

                // 元素正下方 10px 必须有阴影（外阴影往下，flipY 也不能跑到上面去）
                var below = bmp.GetPixel(Ex + Ew / 2, Ey + Eh + 10);
                bool belowOk = below.Red > bg.Red + 3;
                Console.WriteLine($"  [{(belowOk ? "PASS" : "FAIL")}] 下方有阴影 rgb={below.Red} bg={bg.Red}");
                if (!belowOk) failures++;

                try
                {
                    string od = Path.Combine(Path.GetTempPath(), "opencode");
                    Directory.CreateDirectory(od);
                    string p = Path.Combine(od, flip ? "boxshadow-shape-flip.png" : "boxshadow-shape.png");
                    using (var img = SKImage.FromBitmap(bmp))
                    using (var data = img.Encode(SKEncodedImageFormat.Png, 100))
                        File.WriteAllBytes(p, data.ToArray());
                    Console.WriteLine("  PNG saved: " + p);
                }
                catch (Exception e) { Console.WriteLine("  PNG save failed: " + e.Message); }
            }

            Console.WriteLine(failures == 0 ? "  ALL BOXSHADOW-SHAPE CHECKS PASSED" : $"  {failures} BOXSHADOW-SHAPE CHECK(S) FAILED");
            return failures;
        }

        private const string Rml = @"
<rml><head></head><body>
  <div id=""wide""></div>
</body></rml>";

        private const string Css = @"
body { width: 100%; height: 100%; background-color: #101018; font-family: __FAMILY__; }
/* 非方形元素 + 各向同性外阴影（无偏移，用 spread 保证可见） */
#wide { position: absolute; left: 80px; top: 120px; width: 400px; height: 120px;
        border-radius: 18px; background-color: #50506a;
        box-shadow: 0 0 26px 6px rgba(255,255,255,0.85); }
";
    }
}
