using System;
using System.IO;
using SkiaSharp;

namespace CuRmlGUI.RenderTest
{
    /// <summary>
    /// 库级回归：**flipY 下 box-shadow 不能出现「偏移的副本」**。
    /// <para>
    /// 历史 bug：`SkiaCompositor` 在取阴影纹理区域时把源矩形和目标都翻转了一次（等于翻两次），
    /// 烘焙进纹理的元素背景位置错乱，采样后表现为「元素旁边多出一张偏移的卡片」。
    /// 这个用例把元素放在已知坐标，检查元素上方（阴影反方向）必须是纯背景。
    /// </para>
    /// </summary>
    internal static class ShadowFlipTest
    {
        private const int W = 420;
        private const int H = 420;

        // 圆形元素：左上 (130,130)，直径 160 → 中心 (210,210)
        private const int BoxX = 130, BoxY = 130, BoxD = 160;

        public static int Run(bool flip, string fontPath, string family)
        {
            int failures = 0;
            Console.WriteLine($"\n=== ShadowFlipTest (flip={flip}) ===");

            string css = Css.Replace("__FAMILY__", family ?? "");
            using (var bmp = ControlsTest.RenderCss(Rml, css, fontPath, W, H, flipY: flip))
            {
                var bg = bmp.GetPixel(20, 20);

                // 1) 元素上方 40px（阴影往下，所以这里必须是纯背景；有重影副本时会变亮）
                var above = bmp.GetPixel(BoxX + BoxD / 2, BoxY - 40);
                failures += Check("上方无重影", above, bg, 6);

                // 2) 元素下方 30px：外阴影应该把这里提亮
                var below = bmp.GetPixel(BoxX + BoxD / 2, BoxY + BoxD + 30);
                bool shadowOk = below.Red > bg.Red + 8 || below.Green > bg.Green + 8 || below.Blue > bg.Blue + 8;
                Console.WriteLine($"  [{(shadowOk ? "PASS" : "FAIL")}] 下方有外阴影 rgb=({below.Red},{below.Green},{below.Blue}) bg=({bg.Red},{bg.Green},{bg.Blue})");
                if (!shadowOk) failures++;

                // 3) 元素内部中心：是元素底色，不是背景
                var inside = bmp.GetPixel(BoxX + BoxD / 2, BoxY + BoxD / 2);
                bool insideOk = Math.Abs(inside.Red - bg.Red) + Math.Abs(inside.Green - bg.Green) + Math.Abs(inside.Blue - bg.Blue) > 30;
                Console.WriteLine($"  [{(insideOk ? "PASS" : "FAIL")}] 元素内部有底色 rgb=({inside.Red},{inside.Green},{inside.Blue})");
                if (!insideOk) failures++;

                try
                {
                    string od = Path.Combine(Path.GetTempPath(), "opencode");
                    Directory.CreateDirectory(od);
                    string png = Path.Combine(od, flip ? "shadowflip-flip.png" : "shadowflip-nofllip.png");
                    using (var img = SKImage.FromBitmap(bmp))
                    using (var data = img.Encode(SKEncodedImageFormat.Png, 100))
                        File.WriteAllBytes(png, data.ToArray());
                    Console.WriteLine("  PNG saved: " + png);
                }
                catch (Exception e) { Console.WriteLine("  PNG save failed: " + e.Message); }
            }

            Console.WriteLine(failures == 0 ? "  ALL SHADOWFLIP CHECKS PASSED" : $"  {failures} SHADOWFLIP CHECK(S) FAILED");
            return failures;
        }

        private static int Check(string name, SKColor a, SKColor b, int tol)
        {
            int d = Math.Abs(a.Red - b.Red) + Math.Abs(a.Green - b.Green) + Math.Abs(a.Blue - b.Blue);
            bool pass = d <= tol;
            Console.WriteLine($"  [{(pass ? "PASS" : "FAIL")}] {name} diff={d} tol={tol}");
            return pass ? 0 : 1;
        }

        private const string Rml = @"
<rml><head></head><body>
  <div id=""box""></div>
</body></rml>";

        private const string Css = @"
body { width: 100%; height: 100%; background-color: #101018; font-family: __FAMILY__; }
#box { position: absolute; left: 130px; top: 130px; width: 160px; height: 160px; border-radius: 80px;
  background-color: #50506a;
  box-shadow: inset 0 1px 2px rgba(255,255,255,0.6),
              0 24px 40px 8px rgba(255,255,255,0.55); }
";
    }
}
