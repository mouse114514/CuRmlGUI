using System;
using System.IO;
using SkiaSharp;

namespace CuRmlGUI.RenderTest
{
    /// <summary>
    /// 测 CuRmlGUI(RmlUi) 对「泛光(outer glow)」与「边缘描边(inset ring)」的支持程度。
    /// 三个圆：glow=仅外泛光；rim=仅内描边；both=外泛光+内描边。
    /// </summary>
    internal static class GlowTest
    {
        public static int Run(bool flip, string fontPath, string family)
        {
            int failures = 0;
            Console.WriteLine($"\n=== GlowTest (flip={flip}) ===");

            string css = Css.Replace("__FAMILY__", family ?? "");
            using (var bmp = ControlsTest.RenderCss(Rml, css, fontPath, 420, 300))
            {
                // glow 圆 (20,100)-(120,200)，外泛光应在其左侧外沿产生蓝白亮像素
                failures += Check(bmp, "泛光·外侧有蓝白光", 4, 130, 20, 170,
                    c => c.Blue > 70 && c.Blue > c.Red + 8);
                // glow 圆内部中心应基本保持底色（泛光不糊满内部）
                failures += Check(bmp, "泛光·中心未过曝", 66, 146, 74, 154,
                    c => c.Blue < 160);

                // rim 圆 (160,100)-(260,200)，内描边处应白亮
                failures += Check(bmp, "边缘描边·内侧白亮", 160, 148, 168, 152,
                    c => c.Red > 180 && c.Green > 180 && c.Blue > 180);

                // both 圆 (300,100)-(400,200)：外侧泛光 + 内侧白边
                failures += Check(bmp, "泛光+描边·外侧亮", 284, 130, 300, 170,
                    c => c.Blue > 70 && c.Blue > c.Red + 8);
                failures += Check(bmp, "泛光+描边·内侧白边", 300, 148, 308, 152,
                    c => c.Red > 180 && c.Green > 180 && c.Blue > 180);

                try
                {
                    string outDir = Path.Combine(Path.GetTempPath(), "opencode");
                    Directory.CreateDirectory(outDir);
                    string png = Path.Combine(outDir, "glow-test.png");
                    using (var img = SKImage.FromBitmap(bmp))
                    using (var data = img.Encode(SKEncodedImageFormat.Png, 100))
                        File.WriteAllBytes(png, data.ToArray());
                    Console.WriteLine("  PNG saved: " + png);
                }
                catch (Exception e) { Console.WriteLine("  PNG save failed: " + e.Message); }
            }

            Console.WriteLine(failures == 0 ? "  ALL GLOW CHECKS PASSED" : $"  {failures} GLOW CHECK(S) FAILED");
            return failures;
        }

        private static int Check(SKBitmap bmp, string name, int x0, int y0, int x1, int y1, Func<SKColor, bool> ok)
        {
            int hits = 0;
            for (int y = y0; y < y1; y++)
                for (int x = x0; x < x1; x++)
                    if (ok(bmp.GetPixel(x, y))) { hits++; break; }
            bool pass = hits > 0;
            Console.WriteLine($"  [{(pass ? "PASS" : "FAIL")}] {name} (hits={hits})");
            return pass ? 0 : 1;
        }

        private const string Rml = @"
<rml>
<head></head>
<body>
  <div id=""glow""></div>
  <div id=""rim""></div>
  <div id=""both""></div>
</body>
</rml>";

        private const string Css = @"
body { width: 100%; height: 100%; background-color: #141824; font-family: __FAMILY__; }
#glow { position: absolute; left: 20px; top: 100px; width: 100px; height: 100px; border-radius: 50px; background-color: #2a3050;
  box-shadow: 0 0 40px 12px rgba(150,190,255,0.9); }
#rim  { position: absolute; left: 160px; top: 100px; width: 100px; height: 100px; border-radius: 50px; background-color: #2a3050;
  box-shadow: inset 0 0 0 3px rgba(255,255,255,0.85); }
#both { position: absolute; left: 300px; top: 100px; width: 100px; height: 100px; border-radius: 50px; background-color: #2a3050;
  box-shadow: inset 0 0 0 2px rgba(255,255,255,0.75), 0 0 36px 12px rgba(150,190,255,0.9); }
";
    }
}
