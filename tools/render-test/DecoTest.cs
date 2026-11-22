using System;
using System.IO;
using SkiaSharp;

namespace CuRmlGUI.RenderTest
{
    /// <summary>验证多个 image decorator（不同元素、不同图片）是否都渲染。</summary>
    internal static class DecoTest
    {
        public static int Run(bool flip, string fontPath, string family)
        {
            int failures = 0;
            Console.WriteLine($"\n=== DecoTest (flip={flip}) ===");

            string dir = Path.Combine(@"C:\Program Files (x86)\Steam\steamapps\common\Casualties Unknown\BepInEx\plugins\CuRmlGUI\assets\icons").Replace("\\", "/");
            string css = CuRmlGUI.LiquidGlassTheme.Css + Css.Replace("__FAMILY__", family ?? "")
                .Replace("__P_R__", dir + "/icon_return.png")
                .Replace("__P_E__", dir + "/icon_exit.png")
                .Replace("__P_S__", dir + "/icon_settings.png");

            using (var bmp = ControlsTest.RenderCss(Rml, css, fontPath, 420, 140))
            {
                failures += CheckWhite(bmp, "return 图标", 20, 20, 120, 120);
                failures += CheckWhite(bmp, "exit 图标", 150, 20, 250, 120);
                failures += CheckWhite(bmp, "settings 图标", 280, 20, 380, 120);

                try
                {
                    string od = Path.Combine(Path.GetTempPath(), "opencode");
                    Directory.CreateDirectory(od);
                    string png = Path.Combine(od, "deco-test.png");
                    using (var img = SKImage.FromBitmap(bmp))
                    using (var data = img.Encode(SKEncodedImageFormat.Png, 100))
                        File.WriteAllBytes(png, data.ToArray());
                    Console.WriteLine("  PNG saved: " + png);
                }
                catch (Exception e) { Console.WriteLine("  PNG save failed: " + e.Message); }
            }
            Console.WriteLine(failures == 0 ? "  ALL DECO CHECKS PASSED" : $"  {failures} DECO CHECK(S) FAILED");
            return failures;
        }

        private static int CheckWhite(SKBitmap bmp, string name, int x0, int y0, int x1, int y1)
        {
            int hits = 0;
            for (int y = y0; y < y1; y++)
                for (int x = x0; x < x1; x++)
                {
                    var c = bmp.GetPixel(x, y);
                    if (c.Red > 200 && c.Green > 200 && c.Blue > 200) { hits++; break; }
                }
            bool pass = hits > 0;
            Console.WriteLine($"  [{(pass ? "PASS" : "FAIL")}] {name} 有白色像素 (hits={hits})");
            return pass ? 0 : 1;
        }

        private const string Rml = @"
<rml><head></head><body>
  <button id=""r"" class=""lg-button pb""></button>
  <button id=""e"" class=""lg-button pb""></button>
  <button id=""s"" class=""lg-button pb""></button>
</body></rml>";

        private const string Css = @"
body { width: 100%; height: 100%; background-color: #141824; font-family: __FAMILY__; }
.pb { position: absolute; width: 100px; height: 100px; border-radius: 50px; background-color: #2a3050; }
#r { left: 20px;  top: 20px; decorator: image(""__P_R__"" contain); }
#e { left: 150px; top: 20px; decorator: image(""__P_E__"" contain); }
#s { left: 280px; top: 20px; decorator: image(""__P_S__"" contain); }
";
    }
}
