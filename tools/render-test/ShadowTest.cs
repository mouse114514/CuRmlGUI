using System;
using System.IO;
using SkiaSharp;

namespace CuRmlGUI.RenderTest
{
    /// <summary>
    /// 隔离定位「按钮外泛光渲染成方块楔形」的问题：同一套 box-shadow 分层，
    /// 从单个大 blur、单个小 blur、两层叠加、到 .pb 全套，逐个看是哪种组合出问题。
    /// </summary>
    internal static class ShadowTest
    {
        private const int W = 1300;
        private const int H = 700;

        public static int Run(bool flip, string fontPath, string family)
        {
            Console.WriteLine($"\n=== ShadowTest (flip={flip}) ===");
            string iconDir = @"D:\BepInEx\CuRmlGUI\tools\render-test\icons".Replace("\\", "/");
            string css = Css.Replace("__FAMILY__", family ?? "").Replace("__ICON__", iconDir + "/icon_return.png");
            using (var bmp = ControlsTest.RenderCss(Rml, css, fontPath, W, H))
            {
                string od = Path.Combine(Path.GetTempPath(), "opencode");
                Directory.CreateDirectory(od);
                string png = Path.Combine(od, "shadow-test.png");
                using (var img = SKImage.FromBitmap(bmp))
                using (var data = img.Encode(SKEncodedImageFormat.Png, 100))
                    File.WriteAllBytes(png, data.ToArray());
                Console.WriteLine("  PNG saved: " + png);
            }
            return 0;
        }

        private const string Rml = @"
<rml><head></head><body>
  <div id=""a""></div>
  <div id=""b""></div>
  <div id=""c""></div>
  <div id=""d""></div>
  <div id=""e""></div>
  <div id=""f""></div>
  <button id=""g"" class=""lg-button pb""></button>
  <button id=""h"" class=""lg-button pb""></button>
</body></rml>";

        private const string Css = @"
body { width: 100%; height: 100%; background-color: #0c0c10; font-family: __FAMILY__; }
div { position: absolute; top: 150px; width: 120px; height: 120px; border-radius: 60px; background-color: rgba(255,255,255,0.20); }
#a { left: 60px;  box-shadow: 0 0 50px 12px rgba(150,190,255,0.65); }
#b { left: 300px; box-shadow: 0 0 20px 6px rgba(150,190,255,0.65); }
#c { left: 540px; box-shadow: 0 0 20px 6px rgba(150,190,255,0.65), 0 0 50px 12px rgba(120,160,255,0.35); }
#d { left: 780px; box-shadow: inset 0 0 0 1px rgba(255,255,255,0.50), inset 0 1px 1px rgba(255,255,255,0.55),
      0 0 20px 6px rgba(150,190,255,0.65), 0 0 50px 12px rgba(120,160,255,0.35), 0 6px 22px rgba(0,0,0,0.60); }
#e { left: 1020px; box-shadow: 0 0 50px 14px rgba(150,190,255,0.55), 0 0 110px 22px rgba(120,160,255,0.30); }
#f { left: 60px;  top: 430px; decorator: image(""__ICON__"" contain);
     box-shadow: 0 0 20px 6px rgba(150,190,255,0.65), 0 0 50px 12px rgba(120,160,255,0.35); }
#g { left: 300px; top: 430px; width: 120px; height: 120px; border-radius: 60px; decorator: image(""__ICON__"" contain); }
.pb { position: absolute; width: 120px; height: 120px; border-radius: 60px;
  box-shadow: inset 0 0 0 1px rgba(255,255,255,0.50), inset 0 1px 1px rgba(255,255,255,0.55),
              0 0 20px 6px rgba(150,190,255,0.65), 0 0 50px 12px rgba(120,160,255,0.35), 0 6px 22px rgba(0,0,0,0.60); }
#h { left: 540px; top: 430px; }
";
    }
}
